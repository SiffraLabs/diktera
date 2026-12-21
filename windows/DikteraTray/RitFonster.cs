using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>
    /// Ett fönster som ritas helt av Diktera (inställningarna och välkomstfönstret). Windows ram tas bort men skuggan
    /// och de rundade hörnen behålls; fönstret flyttas genom att man drar i en tom yta.
    ///
    /// Allt ritas om ur läget i varje bildruta (Rita). Det man kan klicka på anmäls med Mal(ruta, id) medan det ritas;
    /// hover och tryck får då var sitt glidande värde per id (Hover(id), Tryck(id)) som ritningen läser. Måtten är
    /// logiska pixlar (som i skissen) och skalas med skärmens skalning.
    /// </summary>
    internal abstract class RitFonster : Form
    {
        private const int WM_NCCALCSIZE = 0x0083, WM_NCHITTEST = 0x0084, HTCLIENT = 1, HTCAPTION = 2;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;

        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [StructLayout(LayoutKind.Sequential)] private struct MARGINS { public int l, r, t, b; }
        [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS m);

        protected readonly float B, Hh;            // logisk storlek
        protected readonly Lagen L = new Lagen();
        private readonly Takt _takt;
        private readonly List<(RectangleF Ruta, string Id, bool Hand)> _mal = new List<(RectangleF, string, bool)>();
        private readonly List<(RectangleF Ruta, string Id, bool Hand)> _malForra = new List<(RectangleF, string, bool)>();
        private PointF _mus = new PointF(-1, -1);
        private string? _over, _nere;

        /// <summary>I filmläget ritas fönstret i en bild utan att visas; textfälten ritas då som text.</summary>
        public bool Film;

        /// <summary>
        /// Sant medan ett fönster väljer knapp (Knappen-sidan eller välkomstens första steg har fokus). Läses på
        /// knappens tråd: då blir ett tryck på den valda knappen en nedtryckt tangent i fönstret, inte en inspelning.
        /// </summary>
        public static volatile bool FangarKnappar;

        protected virtual bool VillFanga => false;

        protected void UppdateraFangar() => FangarKnappar = Visible && ContainsFocus && VillFanga;

        protected int TangentNere = -1;

        /// <summary>Den valda knappen trycktes eller släpptes (Diktera fångar den innan fönstret ser den).</summary>
        public void TangentTryck(bool ned, TriggerMode knapp)
        {
            TangentNere = ned ? (int)knapp : -1;
            Ror();
        }

        protected RitFonster(float bredd, float hojd, string titel)
        {
            B = bredd; Hh = hojd;
            Text = titel;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.White;
            KeyPreview = true;
            try { Icon = Utseende.Ikon("diktera.ico", 32); }
            catch (Exception e) when (e is FileNotFoundException or ArgumentException) { Logg.Fel("Fönstrets ikon", e); }
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            _takt = new Takt(() => { Invalidate(); return L.Ror || RorSig(); });
            Activated += (_, _) => UppdateraFangar();
            Deactivate += (_, _) => UppdateraFangar();
            VisibleChanged += (_, _) => UppdateraFangar();
            FormClosed += (_, _) => FangarKnappar = false;
        }

        protected float S => DeviceDpi / 96f;

        /// <summary>Lägger fönstret mitt på skärmen där musen är, i rätt storlek för skärmens skalning.</summary>
        public void Placera()
        {
            var skarm = Screen.FromPoint(Cursor.Position);
            float s = Skarmar.Skala(skarm);
            var yta = skarm.WorkingArea;
            int w = (int)Math.Round(B * s), h = (int)Math.Round(Hh * s);
            Bounds = new Rectangle(yta.Left + (yta.Width - w) / 2, yta.Top + (yta.Height - h) / 2, w, h);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int hörn = DWMWCP_ROUND;
            var m = new MARGINS { l = 0, r = 0, t = 0, b = 1 };
            try
            {
                Svar.Hr(DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref hörn, 4), "DwmSetWindowAttribute (rundade hörn)");
                Svar.Hr(DwmExtendFrameIntoClientArea(Handle, ref m), "DwmExtendFrameIntoClientArea");
            }
            catch (Exception fel) when (fel is DllNotFoundException or EntryPointNotFoundException) { Logg.Fel("Fönstrets ram ritas av Windows", fel); }
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            Bounds = new Rectangle(e.SuggestedRectangle.Location, new Size((int)Math.Round(B * S), (int)Math.Round(Hh * S)));
            PlaceraFalt();
            Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
            {
                // Hela fönstret blir vår yta: ingen titelrad, men Windows skugga och rundade hörn finns kvar
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
            if (m.Msg == WM_NCHITTEST && (int)m.Result == HTCLIENT)
            {
                long lp = m.LParam.ToInt64();
                var p = PointToClient(new Point((short)(lp & 0xffff), (short)((lp >> 16) & 0xffff)));
                var lp2 = new PointF(p.X / S, p.Y / S);
                if (Traff(lp2) == null && ArDragyta(lp2)) m.Result = (IntPtr)HTCAPTION;
            }
        }

        /// <summary>Var man kan ta tag och flytta fönstret (när där inte finns något att klicka på).</summary>
        protected virtual bool ArDragyta(PointF p) => true;

        /// <summary>Rör sig något utöver hover och tryck (sidbyten, nivåmätare)?</summary>
        protected virtual bool RorSig() => false;

        protected abstract void Rita(Graphics g);
        protected abstract void Klick(string id);
        protected virtual void PlaceraFalt() { }

        /// <summary>Starta bildrutorna efter en ändring.</summary>
        protected void Ror()
        {
            if (Film) return;
            _takt.Starta();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.AssumeLinear;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.ScaleTransform(S, S);
            RitaAllt(g);
            // Hover följer det som ligger under musen också när innehållet rör sig
            SattOver(Traff(_mus));
        }

        /// <summary>Ritar hela fönstret i en bild (filmläget och skärmbilderna).</summary>
        public Bitmap RitaBild(float s)
        {
            var bmp = new Bitmap((int)Math.Round(B * s), (int)Math.Round(Hh * s), PixelFormat.Format32bppArgb);
            using var g = Utseende.Rityta(bmp);
            g.Clear(Color.White);
            g.ScaleTransform(s, s);
            RitaAllt(g);
            return bmp;
        }

        private void RitaAllt(Graphics g)
        {
            _malForra.Clear();
            _malForra.AddRange(_mal);
            _mal.Clear();
            Rita(g);
        }

        /// <summary>Anmäler en klickyta (logiska pixlar). Det som anmäls sist ligger överst.</summary>
        protected void Mal(RectangleF r, string id, bool hand = true) => _mal.Add((r, id, hand));

        protected float Hover(string id) => L.Av("h:" + id);
        protected float Tryck(string id) => L.Av("t:" + id);
        protected bool ArOver(string id) => _over == id;

        private string? Traff(PointF p)
        {
            var lista = _mal.Count > 0 ? _mal : _malForra;
            for (int i = lista.Count - 1; i >= 0; i--)
                if (lista[i].Ruta.Contains(p)) return lista[i].Id;
            return null;
        }

        private bool Hand(string? id)
        {
            if (id == null) return false;
            foreach (var m in _mal) if (m.Id == id) return m.Hand;
            return false;
        }

        private void SattOver(string? id)
        {
            if (id == _over) return;
            if (_over != null) L.Till("h:" + _over, 0, Rorelse.Normal);
            _over = id;
            if (_over != null) L.Till("h:" + _over, 1, Rorelse.Kvick);
            Cursor = Hand(id) ? Cursors.Hand : Cursors.Default;
            Ror();
        }

        /// <summary>Filmläget: musen flyttas och klickar utan att fönstret visas.</summary>
        public void FilmMus(PointF p) { _mus = p; SattOver(Traff(p)); }
        public void FilmKlick(PointF p)
        {
            _mus = p;
            var id = Traff(p);
            SattOver(id);
            if (id != null) Klick(id);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _mus = new PointF(e.X / S, e.Y / S);
            SattOver(Traff(_mus));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _mus = new PointF(-1, -1);
            SattOver(null);
            if (_nere != null) { L.Till("t:" + _nere, 0); _nere = null; }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _nere = Traff(new PointF(e.X / S, e.Y / S));
            if (_nere != null) { L.Till("t:" + _nere, 1, 0.06); Ror(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            var id = Traff(new PointF(e.X / S, e.Y / S));
            if (_nere != null) L.Till("t:" + _nere, 0, Rorelse.Normal);
            if (id != null && id == _nere) Klick(id);
            _nere = null;
            Ror();
        }

        // ---------- Gemensamma delar i skissens stil ----------

        protected static Font F(int vikt, float px) => Utseende.Typsnitt(vikt, px);

        protected static void Txt(Graphics g, string text, int vikt, float px, Color farg, float x, float baslinje, bool hoger = false)
        {
            using var f = F(vikt, px);
            Utseende.Text(g, text, f, farg, x, baslinje, hoger);
        }

        protected static float TxtB(Graphics g, string text, int vikt, float px)
        {
            using var f = F(vikt, px);
            return Utseende.Bredd(g, text, f);
        }

        protected static void Fyll(Graphics g, RectangleF r, float radie, Color farg)
        {
            if (farg.A == 0) return;
            using var v = Utseende.Rundad(r, radie);
            using var pe = new SolidBrush(farg);
            g.FillPath(pe, v);
        }

        /// <summary>En ram innanför kanten (som CSS box-shadow: 0 0 0 Npx).</summary>
        protected static void Ram(Graphics g, RectangleF r, float radie, float bredd, Color farg)
        {
            if (farg.A == 0 || bredd <= 0) return;
            using var v = Utseende.Rundad(new RectangleF(r.X + bredd / 2, r.Y + bredd / 2, r.Width - bredd, r.Height - bredd), Math.Max(0, radie - bredd / 2));
            using var p = new Pen(farg, bredd);
            g.DrawPath(p, v);
        }

        /// <summary>Knapp: fylld (marin) eller kontur. Hover byter färg, tryck gör den mörkare; inget lyft, ingen skala.</summary>
        protected RectangleF Knapp(Graphics g, string id, string text, float x, float y, bool fylld, bool hoger = false, float hojd = 32, bool av = false)
        {
            float b = TxtB(g, text, 600, 13) + 28;
            if (hoger) x -= b;
            var r = new RectangleF(x, y, b, hojd);
            float h = av ? 0 : Hover(id), t = av ? 0 : Tryck(id);
            if (fylld)
            {
                var farg = Rorelse.Blanda(Rorelse.Blanda(Utseende.Marin, Utseende.MarinHover, h), Utseende.MarinTryck, t);
                Fyll(g, r, 9, av ? Rorelse.Alfa(Utseende.Marin, 0.35) : farg);
                Txt(g, text, 600, 13, Color.White, x + 14, y + hojd / 2 + 4.6f);
            }
            else
            {
                Fyll(g, r, 9, Rorelse.Blanda(Rorelse.Alfa(Utseende.Korall50, h), Utseende.Korall100, t));
                Ram(g, r, 9, 1.5f, av ? Utseende.Svag : Utseende.Marin);
                Txt(g, text, 600, 13, av ? Utseende.Svag : Utseende.Marin, x + 14, y + hojd / 2 + 4.6f);
            }
            if (!av) Mal(r, id);
            return r;
        }

        /// <summary>Vippan: knoppen glider, spåret byter från ram till marin.</summary>
        protected void Vippa(Graphics g, string id, float hoger, float mittY, bool pa)
        {
            var v = L.Hamta("v:" + id, pa ? 1 : 0);
            v.Till(pa ? 1 : 0, Rorelse.Normal);
            double p = v.Nu;
            float h = Hover(id);
            var spar = new RectangleF(hoger - 40, mittY - 11, 40, 22);
            string etikett = pa ? "På" : "Av";
            float eb = TxtB(g, etikett, 400, 13);
            Txt(g, etikett, 400, 13, Utseende.Dampad, spar.X - 10 - eb, mittY + 4.5f);
            Fyll(g, spar, 11, Rorelse.Alfa(Utseende.Marin, p));
            Ram(g, spar, 11, 1.5f, Rorelse.Alfa(Rorelse.Blanda(Utseende.Svag, Utseende.Marin, h * 0.6), 1 - p));
            float d = Rorelse.Lerp(14, 16, p);
            float kx = Rorelse.Lerp(spar.X + 4, spar.Right - 3 - 16, p);
            float ky = mittY - d / 2;
            using (var pe = new SolidBrush(Rorelse.Blanda(Rorelse.Blanda(Utseende.Svag, Utseende.Marin, h * 0.6), Utseende.Korall, p)))
                g.FillEllipse(pe, kx, ky, d, d);
            Mal(new RectangleF(spar.X - 10 - eb - 6, spar.Y - 6, spar.Width + eb + 22, spar.Height + 12), id);
        }

        /// <summary>Radioknappen: ringen växer inåt när den väljs.</summary>
        protected void Radio(Graphics g, string id, float x, float mittY, bool vald)
        {
            var v = L.Hamta("r:" + id, vald ? 1 : 0);
            v.Till(vald ? 1 : 0, Rorelse.Normal);
            double p = v.Nu;
            float ring = Rorelse.Lerp(1.5f, 5f, p);
            var farg = Rorelse.Blanda(Rorelse.Blanda(Utseende.Svag, Utseende.Marin, Hover(id) * 0.7), Utseende.Marin, p);
            Ram(g, new RectangleF(x, mittY - 8, 16, 16), 8, ring, farg);
        }

        /// <summary>Nivåmätaren: n av antal staplar tända.</summary>
        protected static void Niva(Graphics g, float x, float mittY, double niva, int antal = 12, float h = 8)
        {
            for (int i = 0; i < antal; i++)
            {
                double tand = Math.Clamp(niva * antal - i, 0, 1);
                var farg = Rorelse.Blanda(Utseende.Linje, Utseende.Marin, tand);
                Fyll(g, new RectangleF(x + i * 7, mittY - h / 2, 5, h), 1, farg);
            }
        }

        /// <summary>Ett lager som tonas och glider in (sidbyten och steg): ritas i en egen bild och läggs på med alfa.</summary>
        protected void Lager(Graphics g, RectangleF yta, double alfa, float dx, float dy, Action<Graphics> rita)
        {
            if (alfa >= 0.999 && Math.Abs(dx) < 0.01 && Math.Abs(dy) < 0.01) { rita(g); return; }
            if (alfa <= 0.001) return;
            float s = g.Transform.Elements[0];
            int w = (int)Math.Ceiling(yta.Width * s), h = (int)Math.Ceiling(yta.Height * s);
            if (w <= 0 || h <= 0) return;
            using var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (var lg = Graphics.FromImage(bmp))
            {
                lg.SmoothingMode = SmoothingMode.AntiAlias;
                lg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                lg.CompositingQuality = CompositingQuality.AssumeLinear;
                lg.ScaleTransform(s, s);
                lg.TranslateTransform(-yta.X, -yta.Y);
                rita(lg);
            }
            using var ia = new ImageAttributes();
            ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)Math.Clamp(alfa, 0, 1) });
            var st = g.Save();
            var t = g.Transform;
            g.ResetTransform();
            float ox = t.OffsetX + (yta.X + dx) * s, oy = t.OffsetY + (yta.Y + dy) * s;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(bmp, new Rectangle((int)Math.Round(ox), (int)Math.Round(oy), w, h), 0, 0, w, h, GraphicsUnit.Pixel, ia);
            g.Restore(st);
        }

        /// <summary>Ett textfält i märkets typsnitt utan Windows ram; ramen ritas av fönstret.</summary>
        protected TextBox NyttFalt(string tomText)
        {
            var t = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Color.White,
                ForeColor = Utseende.Marin,
                PlaceholderText = tomText,
            };
            Controls.Add(t);
            return t;
        }

        protected void PlaceraFalt(TextBox t, RectangleF r, float px = 13.5f)
        {
            float s = S;
            var f = Utseende.Typsnitt(400, px * s);
            if (t.Font.Size != f.Size) t.Font = f;
            int h = t.PreferredHeight;
            // TextBoxens text ligger lågt i sin höjd: lyft 2 px så att den står mitt för knappen bredvid
            t.Bounds = new Rectangle((int)Math.Round(r.X * s), (int)Math.Round(r.Y * s + (r.Height * s - h) / 2 - 2 * s), (int)Math.Round(r.Width * s), h);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _takt.Dispose();
            base.Dispose(disposing);
        }
    }
}

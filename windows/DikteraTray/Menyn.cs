using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Windows.Forms;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>Det menyn visar.</summary>
    internal sealed record MenyData(string Lage, Color Prick, string Tangent, List<(int Id, string Namn)> Mikrofoner, int MikId,
        string? NyVersion, List<Diktering>? Senaste = null);

    /// <summary>
    /// Menyn vid högerklick på ikonen vid klockan, i appens stil i stället för Windows grå meny.
    /// Förebilderna (utkast/verktyg-diktera/meny/forebilder.md i siffralabs): läget överst som Superwhisper, raderna och
    /// gruppernas streck som Windows 11, bocken till vänster om det valda som Linear. Ett vitt kort med 12 px rundning,
    /// rader på 34 px, korallton under musen. Mikrofonerna står direkt i menyn med bock vid den valda, så att ett klick
    /// byter (skiss B). Under läget står de senaste dikteringarna, nyaste först med tiden dämpad
    /// till höger som i Windows Urklippshistorik (Win+V); ett klick skriver in den igen där markören står.
    /// Sök efter ny version står alltid längst ner, ovanför Avsluta, som Check for Updates i VS Code och Sparkle.
    /// Gruppen syns först när något dikterats. Öppnas vid musen ovanför Aktivitetsfältet, glider upp 6 px och tonas in
    /// på 0,2 s; stängs när man klickar utanför, väljer något eller trycker Esc.
    /// </summary>
    internal sealed class Menyn : LagerFonster
    {
        private const float B = 252, Radie = 12, Pad = 6, RadH = 34, Marg = 32, SkuggaY = 10, Glid = 6;
        private static readonly Color SkuggFarg = Color.FromArgb(46, 0x06, 0x1a, 0x46);

        public event Action<string>? Klickad;
        public DateTime StangdesSenast { get; private set; } = DateTime.MinValue;

        private MenyData _d;
        private readonly Varde _in = new Varde(0);
        private readonly Lagen _l = new Lagen();
        private readonly Takt _takt;
        private string? _over;
        private Point _vid;
        private Point _horn; // fönstrets övre vänstra hörn på skärmen
        private Screen? _skarm;
        private float _skala = 1f;
        private readonly List<(RectangleF R, string Id)> _mal = new List<(RectangleF, string)>();

        public Menyn(MenyData d) : base(klickaIgenom: false)
        {
            _d = d;
            Text = "Diktera-menyn";
            _takt = new Takt(Ruta);
            Deactivate += (_, _) => Stang();
            MouseMove += (_, e) => SattOver(Traff(e.Location));
            MouseLeave += (_, _) => SattOver(null);
            MouseDown += (_, e) => { string? id = Traff(e.Location); if (id != null) { _l.Till("t:" + id, 1, 0.06); _takt.Starta(); } };
            MouseUp += (_, e) =>
            {
                string? id = Traff(e.Location);
                foreach (var (_, m) in _mal) _l.Till("t:" + m, 0);
                _takt.Starta();
                if (e.Button != MouseButtons.Left || id == null || _in.Mal == 0) return;
                Stang();
                Klickad?.Invoke(id);
            };
            KeyPreview = true;
            KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Stang(); };
        }

        public bool Oppen => Visible && _in.Mal == 1;

        /// <summary>Öppnar menyn vid punkten (musen när man högerklickade), ovanför Aktivitetsfältet.</summary>
        public void Oppna(MenyData d, Point vid)
        {
            _d = d;
            _vid = vid;
            _skarm = Screen.FromPoint(vid);
            _skala = Skarmar.Skala(_skarm);
            _over = null;
            if (!Visible) _in.Satt(0);
            _in.Till(1, Rorelse.Normal);
            Placera();
            Activate();
            Skarmar.TillForgrunden(Handle);
            _takt.Starta();
        }

        public void Stang()
        {
            if (!Visible || _in.Mal == 0) return;
            _in.Till(0, Rorelse.Kvick);
            StangdesSenast = DateTime.UtcNow;
            _takt.Starta();
        }

        private void SattOver(string? id)
        {
            if (id == _over) return;
            if (_over != null) _l.Till("h:" + _over, 0, Rorelse.Normal);
            _over = id;
            if (id != null) _l.Till("h:" + id, 1, Rorelse.Kvick);
            Cursor = id != null ? Cursors.Hand : Cursors.Default;
            _takt.Starta();
        }

        private string? Traff(Point p)
        {
            for (int i = _mal.Count - 1; i >= 0; i--)
                if (_mal[i].R.Contains(p)) return _mal[i].Id;
            return null;
        }

        private bool Ruta()
        {
            if (_in.Mal == 0 && !_in.Ror) { Hide(); return false; }
            Placera();
            return _in.Ror || _l.Ror;
        }

        private void Placera()
        {
            var skarm = _skarm ?? Screen.FromPoint(Cursor.Position);
            using var bild = RitaBild(_skala, _l, _in.Nu);
            var yta = skarm.WorkingArea;
            // Kortets högra kant vid musen, men aldrig utanför skärmen; nederkanten 8 px över Aktivitetsfältet
            int hoger = Math.Min(_vid.X + (int)Math.Round(12 * _skala), yta.Right - (int)Math.Round(8 * _skala));
            int x = hoger - (int)Math.Round((Marg + B) * _skala);
            int y = yta.Bottom - (int)Math.Round((8 + Hojd() + Marg) * _skala);
            _horn = new Point(x, y);
            Visa(bild, new Point(x, y), (byte)Math.Round(255 * Math.Clamp(_in.Nu, 0, 1)));
        }

        // ---------- Uppställningen ----------

        private enum Typ { Huvud, Rad, Delare, Etikett }

        private sealed record Del(Typ Typ, float Y, float H, string Id = "", string Text = "", string? Ikon = null,
            bool Vald = false, bool Tonad = false, string? Hoger = null);

        private List<(int Id, string Namn)> Mikar()
        {
            var l = new List<(int, string)> { (Mikrofonen.StandardEnhet, "Standard i Windows") };
            l.AddRange(_d.Mikrofoner);
            return l.Count > 5 ? l.GetRange(0, 5) : l;
        }

        private List<Del> Delar()
        {
            var d = new List<Del>();
            float y = Pad;
            void Lagg(Typ t, float h, string id = "", string text = "", string? ikon = null, bool vald = false, bool tonad = false,
                string? hoger = null)
            {
                d.Add(new Del(t, y, h, id, text, ikon, vald, tonad, hoger));
                y += h;
            }
            Lagg(Typ.Huvud, 42);
            Lagg(Typ.Delare, 13);
            var senaste = _d.Senaste;
            if (senaste != null && senaste.Count > 0)
            {
                Lagg(Typ.Etikett, 26, text: "Senaste");
                for (int i = 0; i < senaste.Count && i < Senaste.Antal; i++)
                    Lagg(Typ.Rad, RadH, "sen:" + i, senaste[i].Rad, hoger: senaste[i].Nar.ToString("HH.mm", CultureInfo.InvariantCulture));
                Lagg(Typ.Delare, 13);
            }
            Lagg(Typ.Etikett, 26, text: "Mikrofon");
            foreach (var (id, namn) in Mikar()) Lagg(Typ.Rad, RadH, "mik:" + id, namn, vald: id == _d.MikId);
            Lagg(Typ.Delare, 13);
            Lagg(Typ.Rad, RadH, "inst", "Inställningar", "reglage");
            Lagg(Typ.Rad, RadH, "ord", "Ordlista", "bok");
            Lagg(Typ.Delare, 13);
            if (_d.NyVersion != null) Lagg(Typ.Rad, RadH, "upp", "Uppdatera till " + _d.NyVersion, "ner", tonad: true);
            Lagg(Typ.Rad, RadH, "sok", "Sök efter ny version", "sok");
            Lagg(Typ.Rad, RadH, "avsluta", "Avsluta Diktera", "av");
            y += Pad;
            d.Add(new Del(Typ.Delare, y, 0, "slut"));
            return d;
        }

        private float Hojd() { var d = Delar(); return d[d.Count - 1].Y; }

        // ---------- Ritningen ----------

        private static readonly Dictionary<string, Bitmap> _skuggor = new Dictionary<string, Bitmap>();

        private static Bitmap SkuggaFor(float w, float h, float s)
        {
            string nyckel = $"{w}x{h}@{s}";
            if (_skuggor.TryGetValue(nyckel, out var b)) return b;
            b = Skugga(new Size((int)Math.Ceiling((w + 2 * Marg) * s), (int)Math.Ceiling((h + 2 * Marg + SkuggaY) * s)),
                new RectangleF(Marg * s, (Marg + SkuggaY) * s, w * s, h * s), Radie * s, 28 * s, SkuggFarg);
            _skuggor[nyckel] = b;
            return b;
        }

        /// <summary>Menyn som bild (kortet och skuggan). Klickytorna hamnar i _mal.</summary>
        public Bitmap RitaBild(float s, Lagen hover, double inne)
        {
            var delar = Delar();
            float h = delar[delar.Count - 1].Y;
            const float kortX = Marg;
            int pw = (int)Math.Ceiling((kortX + B + Marg) * s), ph = (int)Math.Ceiling((h + 2 * Marg + SkuggaY + Glid) * s);
            // CA2000: bilden går till den som ritar, som släpper den med using (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
            var bmp = new Bitmap(pw, ph, PixelFormat.Format32bppArgb);
            using var g = Utseende.Rityta(bmp);
            float glid = (float)((1 - Math.Clamp(inne, 0, 1)) * Glid);
            _mal.Clear();

            var sk = SkuggaFor(B, h, s);
            g.DrawImageUnscaled(sk, (int)Math.Round((kortX - Marg) * s), (int)Math.Round(glid * s));
            var spara = g.Save();
            g.ScaleTransform(s, s);
            g.TranslateTransform(kortX, Marg + glid);
            var kort = new RectangleF(0, 0, B, h);
            using (var v = Utseende.Rundad(kort, Radie)) g.FillPath(Brushes.White, v);
            using (var v = Utseende.Rundad(new RectangleF(0.5f, 0.5f, B - 1, h - 1), Radie - 0.5f))
            using (var pe = new Pen(Utseende.Linje, 1)) g.DrawPath(pe, v);

            using var f135 = Utseende.Typsnitt(400, 13.5f);
            using var f135h = Utseende.Typsnitt(600, 13.5f);
            using var f125 = Utseende.Typsnitt(400, 12.5f);
            using var f115 = Utseende.Typsnitt(600, 11.5f);
            foreach (var del in delar)
            {
                switch (del.Typ)
                {
                    case Typ.Huvud:
                    {
                        using (var pe = new SolidBrush(_d.Prick)) g.FillEllipse(pe, Pad + 12, del.Y + 17, 8, 8);
                        Utseende.Text(g, _d.Lage, f135h, Utseende.Marin, Pad + 28, del.Y + 26);
                        float tb = Utseende.TangentBredd(g, _d.Tangent, false);
                        Utseende.Tangent(g, _d.Tangent, B - Pad - 8 - tb, del.Y + 8, false, 0);
                        Utseende.Text(g, "Håll in", f125, Utseende.Dampad, B - Pad - 8 - tb - 8, del.Y + 26, hoger: true);
                        break;
                    }
                    case Typ.Delare:
                        if (del.H > 0)
                            using (var pe = new Pen(Utseende.Linje, 1)) g.DrawLine(pe, Pad + 6, del.Y + 6.5f, B - Pad - 6, del.Y + 6.5f);
                        break;
                    case Typ.Etikett:
                        Utseende.Text(g, del.Text, f115, Utseende.Svag, Pad + 12, del.Y + 18);
                        break;
                    case Typ.Rad:
                        RitaRad(g, del, hover, f135, f135h);
                        _mal.Add((new RectangleF((kortX + Pad) * s, (Marg + glid + del.Y) * s, (B - 2 * Pad) * s, del.H * s), del.Id));
                        break;
                }
            }
            g.Restore(spara);
            return bmp;
        }

        private static void RitaRad(Graphics g, Del del, Lagen hover, Font f, Font fh)
        {
            var r = new RectangleF(Pad, del.Y, B - 2 * Pad, del.H);
            float hv = hover.Av("h:" + del.Id), tv = hover.Av("t:" + del.Id);
            var bak = Rorelse.Blanda(del.Tonad ? Utseende.Korall50 : Color.FromArgb(0, Utseende.Korall100), Utseende.Korall100, hv);
            bak = Rorelse.Blanda(bak, Utseende.Korall300, tv);
            if (bak.A > 0)
                using (var v = Utseende.Rundad(r, 8))
                using (var pe = new SolidBrush(bak)) g.FillPath(pe, v);
            float tx = r.X + 36;
            if (del.Ikon != null) Utseende.Ikon(g, del.Ikon, r.X + 10, r.Y + 9, 16, Utseende.Marin80, 2.3f);
            else if (del.Vald) Utseende.Ikon(g, "bock", r.X + 10, r.Y + 9, 16, Utseende.Marin, 2.8f);
            float textSlut = r.Right - 12;
            if (del.Hoger != null)
            {
                using var fs = Utseende.Typsnitt(400, 12.5f);
                Utseende.Text(g, del.Hoger, fs, Utseende.Dampad, r.Right - 10, r.Y + 22, hoger: true);
                textSlut -= Utseende.Bredd(g, del.Hoger, fs) + 10;
            }
            string text = del.Ikon == null ? Utseende.Kapa(g, del.Text, del.Vald ? fh : f, textSlut - tx) : del.Text;
            Utseende.Text(g, text, del.Vald ? fh : f, Utseende.Marin, tx, r.Y + 22);
        }

        /// <summary>Radens ruta på skärmen (för provläget), eller null om raden inte finns.</summary>
        public Rectangle? Ruta(string id)
        {
            foreach (var (r, m) in _mal)
                if (m == id) return new Rectangle(_horn.X + (int)r.X, _horn.Y + (int)r.Y, (int)r.Width, (int)r.Height);
            return null;
        }

        /// <summary>För bilderna (Diktera.exe --bild): menyn, med musen över en rad om over anges.</summary>
        public Bitmap Skiss(float s, string? over)
        {
            var l = new Lagen();
            if (over != null) l.Hamta("h:" + over).Satt(1);
            return RitaBild(s, l, 1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _takt.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

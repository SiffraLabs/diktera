using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace DikteraTray
{
    /// <summary>
    /// Rutan om en ny version: ett vitt kort nere till höger, en gång per version (riktning B). Glider upp 14 px och
    /// tonas in på 0,4 s; Senare för den samma väg ner. Tar aldrig fokus från det man skriver i.
    /// </summary>
    internal sealed class Notis : LagerFonster
    {
        private const float B = 290, H = 112, Marg = 30, Glid = 14;
        public event Action? Hamta, Senare;

        private string _version = "";
        private double? _framsteg;     // satt efter klick på Uppdatera: hämtningen 0–1, 1 = installerar
        private readonly Varde _in = new Varde(0);
        private readonly Lagen _l = new Lagen();
        private RectangleF _hamta, _senare;
        private string? _over;
        private float _skala = 1f;
        private Screen? _skarm;
        private readonly Takt _takt;
        private static readonly Dictionary<float, Bitmap> _skuggor = new Dictionary<float, Bitmap>();

        public Notis() : base(klickaIgenom: false)
        {
            Text = "Diktera-ny-version";
            _takt = new Takt(() => { Rita(); return _in.Ror || _l.Ror; });
            MouseMove += (_, e) => SattOver(_hamta.Contains(e.Location) ? "hamta" : _senare.Contains(e.Location) ? "senare" : null);
            MouseLeave += (_, _) => SattOver(null);
            MouseDown += (_, e) => { if (_over != null) { _l.Till("t:" + _over, 1, 0.06); _takt.Starta(); } };
            MouseUp += (_, e) =>
            {
                string? id = _over;
                if (id != null) _l.Till("t:" + id, 0);
                _takt.Starta();
                if (e.Button != MouseButtons.Left || id == null) return;
                if (_framsteg != null) return;
                if (id == "hamta") { Hamta?.Invoke(); return; }
                Stang();
                if (id == "senare") Senare?.Invoke();
            };
        }

        protected override bool AldrigFokus => true;

        private void SattOver(string? id)
        {
            if (id == _over) return;
            if (_over != null) _l.Till("h:" + _over, 0, Rorelse.Normal);
            _over = id;
            if (id != null) _l.Till("h:" + id, 1, Rorelse.Kvick);
            Cursor = id != null ? Cursors.Hand : Cursors.Default;
            _takt.Starta();
        }

        public void Visa(string version)
        {
            _version = version;
            _framsteg = null;
            _skarm = Screen.FromPoint(Cursor.Position);
            _skala = Skarmar.Skala(_skarm);
            _in.Satt(0);
            _in.Till(1, Rorelse.Lugn);
            _takt.Starta();
        }

        /// <summary>Uppdateringen pågår: knapparna byts mot hur långt hämtningen kommit.</summary>
        public void Framsteg(double p)
        {
            _framsteg = p;
            SattOver(null);
            if (!Visible) { _skarm = Screen.FromPoint(Cursor.Position); _skala = Skarmar.Skala(_skarm); _in.Satt(0); _in.Till(1, Rorelse.Lugn); }
            _takt.Starta();
        }

        public void Stang()
        {
            _in.Till(0, Rorelse.Normal);
            _takt.Starta();
        }

        private void Rita()
        {
            if (_in.Mal == 0 && !_in.Ror) { Hide(); return; }
            using var bild = RitaBild(_skala, out _hamta, out _senare);
            var yta = (_skarm ?? Screen.PrimaryScreen!).WorkingArea;
            int x = yta.Right - (int)Math.Round((12 + B + Marg) * _skala);
            int y = yta.Bottom - (int)Math.Round((12 + H + Marg - 8) * _skala);
            Visa(bild, new Point(x, y), (byte)Math.Round(255 * Math.Clamp(_in.Nu, 0, 1)));
        }

        public Bitmap RitaBild(float s, out RectangleF hamta, out RectangleF senare)
        {
            float glid = (float)((1 - Math.Clamp(_in.Nu, 0, 1)) * Glid);
            if (!_skuggor.TryGetValue(s, out var sk))
            {
                sk = Skugga(new Size((int)Math.Ceiling((B + 2 * Marg) * s), (int)Math.Ceiling((H + 2 * Marg) * s)),
                    new RectangleF(Marg * s, (Marg + 10) * s, B * s, H * s), 10 * s, 28 * s, Color.FromArgb(51, 0x06, 0x1a, 0x46));
                _skuggor[s] = sk;
            }
            var bmp = new Bitmap(sk.Width, sk.Height + (int)Math.Ceiling(Glid * s), PixelFormat.Format32bppArgb);
            using var g = Utseende.Rityta(bmp);
            g.DrawImageUnscaled(sk, 0, (int)Math.Round(glid * s));
            g.ScaleTransform(s, s);
            g.TranslateTransform(Marg, Marg + glid);
            var kort = new RectangleF(0, 0, B, H);
            using (var v = Utseende.Rundad(kort, 10)) g.FillPath(Brushes.White, v);
            using (var v = Utseende.Rundad(new RectangleF(0.5f, 0.5f, B - 1, H - 1), 9.5f))
            using (var p = new Pen(Color.FromArgb(31, 0x06, 0x1a, 0x46), 1)) g.DrawPath(p, v);
            using var f135 = Utseende.Typsnitt(600, 13.5f);
            using var f125 = Utseende.Typsnitt(400, 12.5f);
            using var f13 = Utseende.Typsnitt(600, 13);
            Utseende.Text(g, $"Diktera {_version} finns", f135, Utseende.Marin, 14, 26);
            Utseende.Text(g, "Ordlistan och inställningarna följer med.", f125, Utseende.Dampad, 14, 45);
            RectangleF Px(RectangleF r) => new RectangleF((r.X + Marg) * s, (r.Y + Marg + glid) * s, r.Width * s, r.Height * s);
            if (_framsteg is double fr)
            {
                // Hämtningen: en tunn stapel och procenten; sist "Installerar" medan Diktera stängs och startar om
                string t = fr >= 1 ? "Installerar, Diktera startar om" : $"Hämtar {(int)Math.Round(fr * 100)} %";
                Utseende.Text(g, t, f13, Utseende.Marin, 14, 84);
                using (var v = Utseende.Rundad(new RectangleF(14, 66, B - 28, 4), 2))
                using (var pe = new SolidBrush(Utseende.Korall100)) g.FillPath(pe, v);
                using (var v = Utseende.Rundad(new RectangleF(14, 66, Math.Max(4, (B - 28) * (float)fr), 4), 2))
                using (var pe = new SolidBrush(Utseende.Marin)) g.FillPath(pe, v);
                hamta = senare = RectangleF.Empty;
                return bmp;
            }
            float hb = Utseende.Bredd(g, "Uppdatera", f13) + 28, sb = Utseende.Bredd(g, "Senare", f13) + 28;
            var rh = new RectangleF(14, 64, hb, 32);
            var rs = new RectangleF(14 + hb + 8, 64, sb, 32);
            float hh = _l.Av("h:hamta"), th = _l.Av("t:hamta"), hs = _l.Av("h:senare"), ts = _l.Av("t:senare");
            using (var v = Utseende.Rundad(rh, 9))
            using (var pe = new SolidBrush(Rorelse.Blanda(Rorelse.Blanda(Utseende.Marin, Utseende.MarinHover, hh), Utseende.MarinTryck, th)))
                g.FillPath(pe, v);
            Utseende.Text(g, "Uppdatera", f13, Color.White, rh.X + 14, rh.Y + 20.6f);
            using (var v = Utseende.Rundad(rs, 9))
            using (var pe = new SolidBrush(Rorelse.Blanda(Rorelse.Alfa(Utseende.Korall50, hs), Utseende.Korall100, ts)))
                g.FillPath(pe, v);
            using (var v = Utseende.Rundad(new RectangleF(rs.X + 0.75f, rs.Y + 0.75f, rs.Width - 1.5f, rs.Height - 1.5f), 8.25f))
            using (var p = new Pen(Utseende.Marin, 1.5f)) g.DrawPath(p, v);
            Utseende.Text(g, "Senare", f13, Utseende.Marin, rs.X + 14, rs.Y + 20.6f);
            hamta = Px(rh);
            senare = Px(rs);
            return bmp;
        }
    }
}

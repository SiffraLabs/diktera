using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace DikteraTray
{
    /// <summary>Skisserna till menyn (SFLABS-P2-101): Sami väljer en, de andra tas bort.</summary>
    internal enum MenyStil { A, B, C }

    /// <summary>Det menyn visar.</summary>
    internal sealed record MenyData(string Lage, Color Prick, string Tangent, List<(int Id, string Namn)> Mikrofoner, int MikId,
        string MikNamn, string? NyVersion);

    /// <summary>
    /// Menyn vid högerklick på ikonen vid klockan, i appens stil i stället för Windows grå meny (SFLABS-P2-101).
    /// Förebilderna (utkast/verktyg-diktera/meny/forebilder.md i siffralabs): läget överst som Superwhisper, raderna och
    /// gruppernas streck som Windows 11, bocken till vänster om det valda som Linear. Ett vitt kort med 12 px rundning,
    /// rader på 34 px, korallton under musen. Öppnas vid musen ovanför Aktivitetsfältet, glider upp 6 px och tonas in
    /// på 0,2 s; stängs när man klickar utanför, väljer något eller trycker Esc.
    /// </summary>
    internal sealed class Menyn : LagerFonster
    {
        private const float B = 252, Radie = 12, Pad = 6, RadH = 34, Marg = 32, SkuggaY = 10, Glid = 6;
        private const float UnderB = 236, Glapp = 6;
        private static readonly Color SkuggFarg = Color.FromArgb(46, 0x06, 0x1a, 0x46);

        public MenyStil Stil = MenyStil.B;
        public event Action<string>? Klickad;
        public DateTime StangdesSenast { get; private set; } = DateTime.MinValue;

        private MenyData _d;
        private readonly Varde _in = new Varde(0), _under = new Varde(0);
        private readonly Lagen _l = new Lagen();
        private readonly Takt _takt;
        private string? _over;
        private Point _vid;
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
            MouseLeave += (_, _) => SattOver(null); // undermenyn står kvar tills musen går till en annan rad
            MouseDown += (_, e) => { string? id = Traff(e.Location); if (id != null) { _l.Till("t:" + id, 1, 0.06); _takt.Starta(); } };
            MouseUp += (_, e) =>
            {
                string? id = Traff(e.Location);
                foreach (var (_, m) in _mal) _l.Till("t:" + m, 0);
                _takt.Starta();
                if (e.Button != MouseButtons.Left || id == null || _in.Mal == 0) return;
                // I A öppnar Mikrofon undermenyn; ett klick på raden går direkt till mikrofonsidan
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
            _under.Satt(0);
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
            // Undermenyn (A) står öppen medan musen är på Mikrofon eller i den
            if (Stil == MenyStil.A)
            {
                bool under = id == "mik" || (id != null && id.StartsWith("mik:"));
                if (id != null) _under.Till(under ? 1 : 0, Rorelse.Kvick);
            }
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
            return _in.Ror || _under.Ror || _l.Ror;
        }

        private void Placera()
        {
            var skarm = _skarm ?? Screen.FromPoint(Cursor.Position);
            using var bild = RitaBild(_skala, _l, _under.Nu, _in.Nu);
            var yta = skarm.WorkingArea;
            float kortX = KortX();
            // Kortets högra kant vid musen, men aldrig utanför skärmen; nederkanten 8 px över Aktivitetsfältet
            int hoger = Math.Min(_vid.X + (int)Math.Round(12 * _skala), yta.Right - (int)Math.Round(8 * _skala));
            int x = hoger - (int)Math.Round((kortX + B) * _skala);
            int y = yta.Bottom - (int)Math.Round((8 + Hojd() + Marg) * _skala);
            Visa(bild, new Point(x, y), (byte)Math.Round(255 * Math.Clamp(_in.Nu, 0, 1)));
        }

        // ---------- Uppställningen ----------

        private enum Typ { Huvud, Band, Rad, Delare, Etikett }

        private sealed record Del(Typ Typ, float Y, float H, string Id = "", string Text = "", string? Ikon = null, string? Hoger = null,
            bool Vald = false, bool Pil = false, bool Tonad = false);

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
            void Lagg(Typ t, float h, string id = "", string text = "", string? ikon = null, string? hoger = null, bool vald = false, bool pil = false, bool tonad = false)
            {
                d.Add(new Del(t, y, h, id, text, ikon, hoger, vald, pil, tonad));
                y += h;
            }
            if (Stil == MenyStil.C) { y = 0; Lagg(Typ.Band, 66); y += Pad; }
            else { Lagg(Typ.Huvud, 42); Lagg(Typ.Delare, 13); }
            if (Stil == MenyStil.B)
            {
                Lagg(Typ.Etikett, 26, text: "Mikrofon");
                foreach (var (id, namn) in Mikar()) Lagg(Typ.Rad, RadH, "mik:" + id, namn, vald: id == _d.MikId);
                Lagg(Typ.Delare, 13);
                Lagg(Typ.Rad, RadH, "inst", "Inställningar", "reglage");
                Lagg(Typ.Rad, RadH, "ord", "Ordlista", "bok");
            }
            else
            {
                Lagg(Typ.Rad, RadH, "inst", "Inställningar", "reglage");
                Lagg(Typ.Rad, RadH, "mik", "Mikrofon", "mik", hoger: _d.MikNamn, pil: true);
                Lagg(Typ.Rad, RadH, "ord", "Ordlista", "bok");
            }
            Lagg(Typ.Delare, 13);
            if (_d.NyVersion != null) Lagg(Typ.Rad, RadH, "upp", "Uppdatera till " + _d.NyVersion, "ner", tonad: true);
            Lagg(Typ.Rad, RadH, "avsluta", "Avsluta Diktera", "av");
            y += Pad;
            d.Add(new Del(Typ.Delare, y, 0, "slut"));
            return d;
        }

        private float Hojd() { var d = Delar(); return d[d.Count - 1].Y; }

        private float KortX() => Marg + (Stil == MenyStil.A ? UnderB + Glapp : 0);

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

        /// <summary>Menyn som bild (kortet, skuggan och i A undermenyn till vänster). Klickytorna hamnar i _mal.</summary>
        public Bitmap RitaBild(float s, Lagen hover, double under, double inne)
        {
            var delar = Delar();
            float h = delar[delar.Count - 1].Y;
            float kortX = KortX();
            int pw = (int)Math.Ceiling((kortX + B + Marg) * s), ph = (int)Math.Ceiling((h + 2 * Marg + SkuggaY + Glid) * s);
            var bmp = new Bitmap(pw, ph, PixelFormat.Format32bppArgb);
            using var g = Utseende.Rityta(bmp);
            float glid = (float)((1 - Math.Clamp(inne, 0, 1)) * Glid);
            _mal.Clear();

            // Undermenyn bakom, så att dess skugga inte lägger sig över kortet
            Del? mikRad = delar.Find(x => x.Id == "mik");
            if (Stil == MenyStil.A && under > 0.01 && mikRad != null)
                RitaUnder(g, s, hover, under, kortX, mikRad.Y + glid);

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
                    case Typ.Band:
                    {
                        // Märket överst: marin yta, Dk i korall, läget under namnet
                        var band = new RectangleF(0, 0, B, del.H);
                        var klipp = g.Save();
                        using (var v = Utseende.Rundad(kort, Radie)) g.SetClip(v, CombineMode.Intersect);
                        using (var pe = new SolidBrush(Utseende.Marin)) g.FillRectangle(pe, band);
                        g.Restore(klipp);
                        using (var pe = new SolidBrush(Utseende.Korall)) g.FillEllipse(pe, 14, 15, 36, 36);
                        using var fd = Utseende.Typsnitt(700, 15);
                        float dB = Utseende.Bredd(g, "D", fd), kB = Utseende.Bredd(g, "k", fd);
                        float dx = 14 + (36 - (dB + kB - 0.5f)) / 2;
                        Utseende.Text(g, "D", fd, Utseende.Marin, dx, 38.5f);
                        Utseende.Text(g, "k", fd, Utseende.Marin, dx + dB - 0.5f, 38.5f);
                        Utseende.Text(g, "Diktera", f135h, Color.White, 62, 30);
                        using (var pe = new SolidBrush(_d.Prick)) g.FillEllipse(pe, 62, 40, 7, 7);
                        Utseende.Text(g, $"{_d.Lage} · håll in {_d.Tangent}", f125, Color.FromArgb(200, 255, 255, 255), 75, 48);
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
                        RitaRad(g, del, hover, f135, f135h, f125);
                        _mal.Add((new RectangleF((kortX + Pad) * s, (Marg + glid + del.Y) * s, (B - 2 * Pad) * s, del.H * s), del.Id));
                        break;
                }
            }
            g.Restore(spara);
            return bmp;
        }

        private void RitaRad(Graphics g, Del del, Lagen hover, Font f, Font fh, Font fl)
        {
            var r = new RectangleF(Pad, del.Y, B - 2 * Pad, del.H);
            float hv = hover.Av("h:" + del.Id), tv = hover.Av("t:" + del.Id);
            if (Stil == MenyStil.A && del.Id == "mik") hv = Math.Max(hv, (float)_under.Nu);
            var bak = Rorelse.Blanda(del.Tonad ? Utseende.Korall50 : Color.FromArgb(0, Utseende.Korall100), Utseende.Korall100, hv);
            bak = Rorelse.Blanda(bak, Utseende.Korall300, tv);
            if (bak.A > 0)
                using (var v = Utseende.Rundad(r, 8))
                using (var pe = new SolidBrush(bak)) g.FillPath(pe, v);
            float tx = r.X + 36;
            if (del.Ikon != null) Utseende.Ikon(g, del.Ikon, r.X + 10, r.Y + 9, 16, Utseende.Marin80, 2.3f);
            else if (del.Vald) Utseende.Ikon(g, "bock", r.X + 10, r.Y + 9, 16, Utseende.Marin, 2.8f);
            float hogerKant = r.Right - 12;
            if (del.Pil)
            {
                Utseende.Ikon(g, "hoger", r.Right - 24, r.Y + 10, 14, Utseende.Dampad, 2.6f);
                hogerKant = r.Right - 28;
            }
            float textB = Utseende.Bredd(g, del.Text, del.Vald ? fh : f);
            if (del.Hoger != null)
            {
                float plats = hogerKant - (tx + textB + 14);
                string kort = Utseende.Kapa(g, del.Hoger, fl, Math.Max(20, plats));
                Utseende.Text(g, kort, fl, Utseende.Dampad, hogerKant, r.Y + 22, hoger: true);
            }
            string text = del.Ikon == null ? Utseende.Kapa(g, del.Text, del.Vald ? fh : f, r.Right - 12 - tx) : del.Text;
            Utseende.Text(g, text, del.Vald ? fh : f, Utseende.Marin, tx, r.Y + 22);
        }

        /// <summary>A: mikrofonerna i en egen ruta till vänster om kortet, i höjd med raden Mikrofon.</summary>
        private void RitaUnder(Graphics g, float s, Lagen hover, double under, float kortX, float radY)
        {
            var mikar = Mikar();
            float h = 2 * Pad + mikar.Count * RadH;
            float ux = kortX - Glapp - UnderB + (float)((1 - under) * 6);
            // Undermenyn står i höjd med raden, men aldrig under kortets nederkant
            float uy = Math.Min(Marg + radY - Pad, Marg + Hojd() - h);
            var sk = SkuggaFor(UnderB, h, s);
            using (var ia = new ImageAttributes())
            {
                var cm = new ColorMatrix { Matrix33 = (float)Math.Clamp(under, 0, 1) };
                ia.SetColorMatrix(cm);
                g.DrawImage(sk, new Rectangle((int)Math.Round((ux - Marg) * s), (int)Math.Round((uy - Marg) * s), sk.Width, sk.Height),
                    0, 0, sk.Width, sk.Height, GraphicsUnit.Pixel, ia);
            }
            using var lager = new Bitmap((int)Math.Ceiling(UnderB * s), (int)Math.Ceiling(h * s), PixelFormat.Format32bppArgb);
            using (var lg = Utseende.Rityta(lager))
            {
                lg.ScaleTransform(s, s);
                using (var v = Utseende.Rundad(new RectangleF(0, 0, UnderB, h), Radie)) lg.FillPath(Brushes.White, v);
                using (var v = Utseende.Rundad(new RectangleF(0.5f, 0.5f, UnderB - 1, h - 1), Radie - 0.5f))
                using (var pe = new Pen(Utseende.Linje, 1)) lg.DrawPath(pe, v);
                using var f = Utseende.Typsnitt(400, 13.5f);
                using var fh = Utseende.Typsnitt(600, 13.5f);
                for (int i = 0; i < mikar.Count; i++)
                {
                    var (id, namn) = mikar[i];
                    var r = new RectangleF(Pad, Pad + i * RadH, UnderB - 2 * Pad, RadH);
                    string mid = "mik:" + id;
                    float hv = hover.Av("h:" + mid);
                    if (hv > 0.01)
                        using (var v = Utseende.Rundad(r, 8))
                        using (var pe = new SolidBrush(Rorelse.Alfa(Utseende.Korall100, hv))) lg.FillPath(pe, v);
                    bool vald = id == _d.MikId;
                    if (vald) Utseende.Ikon(lg, "bock", r.X + 10, r.Y + 9, 16, Utseende.Marin, 2.8f);
                    var ff = vald ? fh : f;
                    Utseende.Text(lg, Utseende.Kapa(lg, namn, ff, r.Right - 12 - (r.X + 36)), ff, Utseende.Marin, r.X + 36, r.Y + 22);
                    _mal.Add((new RectangleF((ux + r.X) * s, (uy + r.Y) * s, r.Width * s, r.Height * s), mid));
                }
            }
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)Math.Clamp(under, 0, 1) });
                g.DrawImage(lager, new Rectangle((int)Math.Round(ux * s), (int)Math.Round(uy * s), lager.Width, lager.Height),
                    0, 0, lager.Width, lager.Height, GraphicsUnit.Pixel, ia);
            }
        }

        /// <summary>För bilderna (Diktera.exe --bild): menyn med musen över en rad och, i A, undermenyn öppen.</summary>
        public Bitmap Skiss(float s, string? over)
        {
            var l = new Lagen();
            if (over != null) l.Hamta("h:" + over).Satt(1);
            _under.Satt(Stil == MenyStil.A && over != null && (over == "mik" || over.StartsWith("mik:")) ? 1 : 0);
            return RitaBild(s, l, _under.Nu, 1);
        }
    }
}

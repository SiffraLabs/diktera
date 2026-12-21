using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>
    /// Rutan om en ny version: ett vitt kort nere till höger (riktning B). Glider upp 14 px och tonas in på 0,4 s;
    /// Senare för den samma väg ner. Tar aldrig fokus från det man skriver i. Har releasen en text om vad som är nytt
    /// står den under rubriken. Efter uppdateringen visar den nya versionen samma kort, lägre och utan knappar, med
    /// beskedet att den är installerad. Sök efter ny version i menyn använder samma kort: Söker medan GitHub
    /// tillfrågas, sedan antingen frågan om att uppdatera eller beskedet att den senaste redan finns (eller att
    /// GitHub inte gick att nå), som stängs av sig självt efter 6 s.
    /// </summary>
    internal sealed class Notis : LagerFonster
    {
        private const float B = 290, HFraga = 112, HKlar = 62, Marg = 30, Glid = 14, RadH = 18;

        /// <summary>Vad kortet säger: frågan om att uppdatera, eller ett besked utan knappar.</summary>
        internal enum Lage { Fraga, Klar, Soker, Senaste, Fel }

        private Lage _lage = Lage.Fraga;
        private bool Besked => _lage != Lage.Fraga;   // ingen knapp, stängs av ett klick (och av sig självt utom Söker)
        private float H => Besked ? HKlar : HFraga + NyttH;
        // Raderna om vad som är nytt står mellan rubriken och knapparna (HFraga är kortet med en rad); utan text står
        // knapparna direkt under rubriken
        private float NyttH => (_nyttRader.Count - 1) * RadH;
        private readonly System.Windows.Forms.Timer _klarTimer = new System.Windows.Forms.Timer { Interval = 6000 };
        public event Action? Hamta, Senare;

        private string _version = "";
        private List<string> _nyttRader = new List<string>(); // vad den nya versionen gör, i rader
        private double? _framsteg;     // satt efter klick på Uppdatera: hämtningen 0–1, 1 = installerar
        private readonly Varde _in = new Varde(0);
        private readonly Lagen _l = new Lagen();
        private RectangleF _hamta, _senare;
        private string? _over;
        private float _skala = 1f;
        private Screen? _skarm;
        private readonly Takt _takt;
        private static readonly Dictionary<(float, float), Bitmap> _skuggor = new Dictionary<(float, float), Bitmap>();

        public Notis() : base(klickaIgenom: false)
        {
            Text = "Diktera-ny-version";
            _takt = new Takt(() => { Rita(); return _in.Ror || _l.Ror; });
            _klarTimer.Tick += (_, _) => { _klarTimer.Stop(); Stang(); };
            MouseMove += (_, e) => SattOver(_hamta.Contains(e.Location) ? "hamta" : _senare.Contains(e.Location) ? "senare" : null);
            MouseLeave += (_, _) => SattOver(null);
            MouseDown += (_, e) => { if (_over != null) { _l.Till("t:" + _over, 1, 0.06); _takt.Starta(); } };
            MouseUp += (_, e) =>
            {
                string? id = _over;
                if (id != null) _l.Till("t:" + id, 0);
                _takt.Starta();
                if (Besked && e.Button == MouseButtons.Left) { _klarTimer.Stop(); Stang(); return; }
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

        /// <summary>Versionen som rutan visar just nu (frågan om att uppdatera), null när den är stängd.</summary>
        public string? Visar => _in.Mal == 1 && _lage == Lage.Fraga && _framsteg == null ? _version : null;

        /// <summary>Kortet är framme och säger Söker (Sök efter ny version i menyn väntar på GitHub).</summary>
        public bool Soker => _in.Mal == 1 && _lage == Lage.Soker;

        /// <summary>Frågan om att uppdatera till version, med meningen om vad den gör om releasen har en.</summary>
        public void Visa(string version, string? nytt = null)
        {
            _nyttRader = Radbryt(nytt);
            VisaLage(Lage.Fraga, version);
        }

        /// <summary>Den nya versionen kör: kortet säger att den är installerad och stängs efter 6 s eller ett klick.</summary>
        public void VisaKlar(string version) => VisaLage(Lage.Klar, version);

        /// <summary>
        /// Sök efter ny version: Söker medan GitHub tillfrågas (version är den installerade), sedan Senaste eller Fel,
        /// eller Visa med frågan. Ett kort som redan är framme byter text utan att glida in igen.
        /// </summary>
        public void VisaLage(Lage lage, string version)
        {
            bool framme = Visible && _in.Mal == 1;
            _version = version;
            _framsteg = null;
            _lage = lage;
            SattOver(null);
            _klarTimer.Stop();
            if (!framme)
            {
                _skarm = Screen.FromPoint(Cursor.Position);
                _skala = Skarmar.Skala(_skarm);
                _in.Satt(0);
                _in.Till(1, Rorelse.Lugn);
            }
            _takt.Starta();
            if (lage is Lage.Klar or Lage.Senaste or Lage.Fel) _klarTimer.Start();
        }

        /// <summary>Meningen i rader som ryms i kortet (högst tre; resten kortas med …).</summary>
        private static List<string> Radbryt(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new List<string>();
            using var bmp = new Bitmap(1, 1);
            using var g = Utseende.Rityta(bmp);
            using var f = Utseende.Typsnitt(400, 12.5f);
            var rader = Utseende.Radbryt(g, text, f, B - 28);
            if (rader.Count > 3)
            {
                rader[2] = Utseende.Kapa(g, rader[2] + " " + rader[3], f, B - 28);
                rader.RemoveRange(3, rader.Count - 3);
            }
            return rader;
        }

        /// <summary>
        /// Uppdateringen pågår: knapparna byts mot hur långt hämtningen kommit. Med version (klicket på Uppdatera i menyn
        /// eller under Om Diktera) visar kortet den versionen och vad den gör, vad kortet än sade senast.
        /// </summary>
        public void Framsteg(double p, string? version = null, string? nytt = null)
        {
            if (version != null) { _version = version; _nyttRader = Radbryt(nytt); }
            _framsteg = p;
            _lage = Lage.Fraga;
            _klarTimer.Stop();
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
            var yta = (_skarm ?? Skarmar.Huvud).WorkingArea;
            int x = yta.Right - (int)Math.Round((12 + B + Marg) * _skala);
            int y = yta.Bottom - (int)Math.Round((12 + H + Marg - 8) * _skala);
            Visa(bild, new Point(x, y), (byte)Math.Round(255 * Math.Clamp(_in.Nu, 0, 1)));
        }

        public Bitmap RitaBild(float s, out RectangleF hamta, out RectangleF senare)
        {
            float glid = (float)((1 - Math.Clamp(_in.Nu, 0, 1)) * Glid);
            float H = this.H;
            if (!_skuggor.TryGetValue((s, H), out var sk))
            {
                // 12 px extra nedtill: skuggan ligger 10 px under kortet och suddas 28 px, annars klipps den av
                sk = Skugga(new Size((int)Math.Ceiling((B + 2 * Marg) * s), (int)Math.Ceiling((H + 2 * Marg + 12) * s)),
                    new RectangleF(Marg * s, (Marg + 10) * s, B * s, H * s), 10 * s, 28 * s, Color.FromArgb(51, 0x06, 0x1a, 0x46));
                _skuggor[(s, H)] = sk;
            }
            // CA2000: bilden går till den som ritar, som släpper den med using (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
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
            RectangleF Px(RectangleF r) => new RectangleF((r.X + Marg) * s, (r.Y + Marg + glid) * s, r.Width * s, r.Height * s);
            if (Besked)
            {
                var (rubrik, rad) = _lage switch
                {
                    Lage.Soker => ("Söker efter ny version …", $"Du har Diktera {_version}."),
                    Lage.Senaste => ("Du har den senaste versionen", $"Diktera {_version} är den nyaste som finns."),
                    Lage.Fel => ("Kunde inte söka efter ny version", "Ingen kontakt med GitHub just nu."),
                    _ => ($"Diktera {_version} är installerad", "Ordlistan och inställningarna följde med."),
                };
                Utseende.Text(g, rubrik, f135, Utseende.Marin, 14, 26);
                Utseende.Text(g, rad, f125, Utseende.Dampad, 14, 45);
                hamta = senare = RectangleF.Empty;
                return bmp;
            }
            // Rubriken och vad den nya versionen gör (releasens text); knapparna under
            Utseende.Text(g, $"Diktera {_version} finns", f135, Utseende.Marin, 14, 26);
            for (int i = 0; i < _nyttRader.Count; i++)
                Utseende.Text(g, _nyttRader[i], f125, Utseende.Marin, 14, 46 + i * RadH);
            float ny = NyttH;
            if (_framsteg is double fr)
            {
                // Hämtningen: en tunn stapel och procenten; sist "Installerar" medan Diktera stängs och startar om
                string t = fr >= 1 ? "Installerar, Diktera startar om" : $"Hämtar {(int)Math.Round(fr * 100)} %";
                Utseende.Text(g, t, f13, Utseende.Marin, 14, 84 + ny);
                using (var v = Utseende.Rundad(new RectangleF(14, 66 + ny, B - 28, 4), 2))
                using (var pe = new SolidBrush(Utseende.Korall100)) g.FillPath(pe, v);
                using (var v = Utseende.Rundad(new RectangleF(14, 66 + ny, Math.Max(4, (B - 28) * (float)fr), 4), 2))
                using (var pe = new SolidBrush(Utseende.Marin)) g.FillPath(pe, v);
                hamta = senare = RectangleF.Empty;
                return bmp;
            }
            float hb = Utseende.Bredd(g, "Uppdatera", f13) + 28, sb = Utseende.Bredd(g, "Senare", f13) + 28;
            var rh = new RectangleF(14, 64 + ny, hb, 32);
            var rs = new RectangleF(14 + hb + 8, 64 + ny, sb, 32);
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

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _klarTimer.Dispose();
                _takt.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

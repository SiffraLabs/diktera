using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>Det som visas i Cellen.</summary>
    internal sealed record CellData(string Lage, Color Prick, string Tangent, string Mikrofon, string Ord);

    /// <summary>
    /// Cellen: fönstret är själva brickan, som en ruta ur periodiska systemet. Öppnas med ett klick på ikonen vid
    /// klockan och stängs när man klickar utanför. Måtten är skissens (320 × 364 px vid 100 %). Ordlista och
    /// Inställningar öppnar inställningsfönstret (riktning B).
    /// </summary>
    internal sealed class Cellen : LagerFonster
    {
        public const float Bredd = 320, Hojd = 364;
        private const float Radie = 22;
        // Skuggan: 0 16px 40px rgba(6,26,70,.2)
        private const float SkuggaY = 16, SkuggaSudd = 40;
        private static readonly Color SkuggFarg = Color.FromArgb(51, 0x06, 0x1a, 0x46);
        private const float MargSida = SkuggaSudd, MargTopp = SkuggaSudd - SkuggaY, MargBotten = SkuggaSudd + SkuggaY;

        public event Action? OrdlistaKlickad;
        public event Action? InstallningarKlickad;

        private CellData _data;
        private float _skala = 1f;
        private Screen? _skarm;
        private RectangleF _ordlista, _installningar; // i bildens pixlar
        private readonly Varde _in = new Varde(0);
        private readonly Lagen _l = new Lagen();
        private string? _over;
        private readonly Takt _takt;
        public DateTime StangdesSenast { get; private set; } = DateTime.MinValue;
        private const float Glid = 10;

        public Cellen(CellData data) : base(klickaIgenom: false)
        {
            _data = data;
            Text = "Diktera-cellen";
            _takt = new Takt(Ruta);
            Deactivate += (_, _) => Stang();
            MouseMove += (_, e) => SattOver(_ordlista.Contains(e.Location) ? "ord" : _installningar.Contains(e.Location) ? "inst" : null);
            MouseLeave += (_, _) => SattOver(null);
            MouseUp += (_, e) =>
            {
                if (e.Button != MouseButtons.Left || _in.Mal == 0) return;
                if (_ordlista.Contains(e.Location)) { Stang(); OrdlistaKlickad?.Invoke(); }
                else if (_installningar.Contains(e.Location)) { Stang(); InstallningarKlickad?.Invoke(); }
            };
            KeyPreview = true;
            KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Stang(); };
        }

        private void SattOver(string? id)
        {
            if (id == _over) return;
            if (_over != null) _l.Till(_over, 0, Rorelse.Normal);
            _over = id;
            if (id != null) _l.Till(id, 1, Rorelse.Normal);
            Cursor = id != null ? Cursors.Hand : Cursors.Default;
            _takt.Starta();
        }

        /// <summary>Glider ner 10 px och tonas bort på 0,2 s, samma kurva som när den öppnas.</summary>
        public void Stang()
        {
            if (!Visible || _in.Mal == 0) return;
            _in.Till(0, Rorelse.Normal);
            StangdesSenast = DateTime.UtcNow;
            SattOver(null);
            _takt.Starta();
        }

        public bool Oppen => Visible && _in.Mal == 1;

        /// <summary>Visar Cellen ovanför klockan på skärmen där musen är: glider upp 10 px och tonas in.</summary>
        public void Oppna()
        {
            _skarm = Screen.FromPoint(Cursor.Position);
            _skala = Skarmar.Skala(_skarm);
            if (!Visible) _in.Satt(0);
            _in.Till(1, Rorelse.Normal);
            Placera();
            Activate();
            Skarmar.TillForgrunden(Handle);
            _takt.Starta();
        }

        public void Uppdatera(CellData data)
        {
            _data = data;
            if (Visible) Placera();
        }

        private bool Ruta()
        {
            if (_in.Mal == 0 && !_in.Ror) { Hide(); return false; }
            Placera();
            return _in.Ror || _l.Ror;
        }

        private void Placera()
        {
            var skarm = _skarm ?? Screen.FromHandle(Handle);
            using var bild = RitaMedSkugga(_data, _skala, _l.Av("ord"), _l.Av("inst"), out _ordlista, out _installningar);
            var yta = skarm.WorkingArea;
            float glid = (float)((1 - Math.Clamp(_in.Nu, 0, 1)) * Glid);
            int x = yta.Right - (int)Math.Round((12 + Bredd + MargSida) * _skala);
            // Brickans nederkant 12 px över Aktivitetsfältet; skuggan under får gå ut över det.
            int y = yta.Bottom - (int)Math.Round((12 + Hojd + MargTopp - glid) * _skala);
            Visa(bild, new Point(x, y), (byte)Math.Round(255 * Math.Clamp(_in.Nu, 0, 1)));
        }

        private static readonly System.Collections.Generic.Dictionary<float, Bitmap> _skuggor = new System.Collections.Generic.Dictionary<float, Bitmap>();

        /// <summary>Brickan med skuggan runt, som den ligger på skärmen. Klickytorna kommer ut i bildens pixlar.</summary>
        public static Bitmap RitaMedSkugga(CellData d, float s, out RectangleF ordlista, out RectangleF installningar)
            => RitaMedSkugga(d, s, 0, 0, out ordlista, out installningar);

        public static Bitmap RitaMedSkugga(CellData d, float s, float ordHover, float instHover, out RectangleF ordlista, out RectangleF installningar)
        {
            int w = (int)Math.Ceiling((Bredd + 2 * MargSida) * s), h = (int)Math.Ceiling((Hojd + MargTopp + MargBotten) * s);
            var form = new RectangleF((float)Math.Round(MargSida * s), (float)Math.Round((MargTopp + SkuggaY) * s), Bredd * s, Hojd * s);
            if (!_skuggor.TryGetValue(s, out var skugga))
            {
                skugga = Skugga(new Size(w, h), form, Radie * s, SkuggaSudd * s, SkuggFarg);
                _skuggor[s] = skugga;
            }
            var bmp = new Bitmap(skugga);
            using (var g = Utseende.Rityta(bmp))
            using (var kort = Rita(d, s, ordHover, instHover, out var ord, out var inst))
            {
                int dx = (int)Math.Round(MargSida * s), dy = (int)Math.Round(MargTopp * s);
                g.DrawImageUnscaled(kort, dx, dy);
                ordlista = new RectangleF(ord.X + dx, ord.Y + dy, ord.Width, ord.Height);
                installningar = new RectangleF(inst.X + dx, inst.Y + dy, inst.Width, inst.Height);
            }
            return bmp;
        }

        /// <summary>Ritar själva brickan (utan skugga) i skalan s. Länkarnas klickytor kommer ut i bildens pixlar.</summary>
        public static Bitmap Rita(CellData d, float s, out RectangleF ordlista, out RectangleF installningar)
            => Rita(d, s, 0, 0, out ordlista, out installningar);

        public static Bitmap Rita(CellData d, float s, float ordHover, float instHover, out RectangleF ordlista, out RectangleF installningar)
        {
            // CA2000: bilden går till den som ritar, som släpper den med using (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
            var bmp = new Bitmap((int)Math.Ceiling(Bredd * s), (int)Math.Ceiling(Hojd * s), PixelFormat.Format32bppArgb);
            using var g = Utseende.Rityta(bmp);
            g.ScaleTransform(s, s);
            var marin = Utseende.Marin;

            using (var vag = Utseende.Rundad(new RectangleF(0, 0, Bredd, Hojd), Radie))
            using (var pensel = new SolidBrush(Utseende.Korall))
                g.FillPath(pensel, vag);

            // Ramen: 2,5 px, rundning 12 på ytterkanten
            using (var vag = Utseende.Rundad(new RectangleF(14 + 1.25f, 14 + 1.25f, 292 - 2.5f, 308 - 2.5f), 12 - 1.25f))
            using (var penna = new Pen(marin, 2.5f))
                g.DrawPath(penna, vag);

            using var f17 = Utseende.Typsnitt(500, 17);
            using var f13 = Utseende.Typsnitt(400, 13);
            using var f13h = Utseende.Typsnitt(600, 13);
            using var f96 = Utseende.Typsnitt(700, 96);
            using var f20 = Utseende.Typsnitt(400, 20);

            Utseende.Text(g, "01", f17, marin, 34, 51.4f);

            // Läget i en marinblå pill längst upp till höger
            float textB = Utseende.Bredd(g, d.Lage, f13h);
            float pillB = 9 + 7 + 7 + textB + 10;
            var pill = new RectangleF(286 - pillB, 32, pillB, 26);
            using (var vag = Utseende.Rundad(pill, 13))
            using (var pensel = new SolidBrush(marin))
                g.FillPath(pensel, vag);
            using (var pensel = new SolidBrush(d.Prick))
                g.FillEllipse(pensel, pill.X + 9, 41.5f, 7, 7);
            Utseende.Text(g, d.Lage, f13h, Color.White, pill.X + 9 + 7 + 7, 49.6f);

            // Dk med -4 px spärrning
            float dB = Utseende.Bredd(g, "D", f96);
            Utseende.Text(g, "D", f96, marin, 34, 150.7f);
            Utseende.Text(g, "k", f96, marin, 34 + dB - 4, 150.7f);
            Utseende.Text(g, "Diktera", f20, marin, 34, 185.8f);

            using (var penna = new Pen(marin, 1.5f))
                g.DrawLine(penna, 34, 209.75f, 286, 209.75f);

            // Håll in: tangenten
            Utseende.Text(g, "Håll in", f13, Utseende.MarinDampad, 34, 236.6f);
            float tB = Math.Max(30, Utseende.Bredd(g, d.Tangent, f13h) + 16) + 2;
            var tangent = new RectangleF(286 - tB, 224, tB, 26);
            using (var vag = Utseende.Rundad(tangent, 6))
            using (var pensel = new SolidBrush(Utseende.TangentKant))
                g.FillPath(pensel, vag);
            using (var vag = Utseende.Rundad(new RectangleF(tangent.X + 1, tangent.Y + 1, tangent.Width - 2, tangent.Height - 4), 5))
                g.FillPath(Brushes.White, vag);
            float tText = Utseende.Bredd(g, d.Tangent, f13h);
            Utseende.Text(g, d.Tangent, f13h, marin, tangent.X + (tangent.Width - tText) / 2, 240.6f);

            Utseende.Text(g, "Mikrofon", f13, Utseende.MarinDampad, 34, 272.6f);
            Utseende.Text(g, Utseende.Kapa(g, d.Mikrofon, f13h, 286 - 99), f13h, marin, 286, 272.6f, hoger: true);
            Utseende.Text(g, "I dag", f13, Utseende.MarinDampad, 34, 298.6f);
            Utseende.Text(g, d.Ord, f13h, marin, 286, 298.6f, hoger: true);

            Utseende.Text(g, "Ordlista", f13h, marin, 20, 346.6f);
            float iB = Utseende.Bredd(g, "Inställningar", f13h);
            Utseende.Text(g, "Inställningar", f13h, marin, 300, 346.6f, hoger: true);

            float oB = Utseende.Bredd(g, "Ordlista", f13h);
            // Länkstrecket dras från vänster vid hover (samma som länkarna på sajterna)
            using (var penna = new Pen(marin, 1.5f))
            {
                if (ordHover > 0.01f) g.DrawLine(penna, 20, 350.5f, 20 + oB * ordHover, 350.5f);
                if (instHover > 0.01f) g.DrawLine(penna, 300 - iB, 350.5f, 300 - iB + iB * instHover, 350.5f);
            }
            ordlista = new RectangleF((20 - 8) * s, 326 * s, (oB + 16) * s, 30 * s);
            installningar = new RectangleF((300 - iB - 8) * s, 326 * s, (iB + 16) * s, 30 * s);
            return bmp;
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

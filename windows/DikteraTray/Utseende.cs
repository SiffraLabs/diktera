using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DikteraTray
{
    /// <summary>Märkets färger, typsnitt (Be Vietnam Pro, inbäddat) och ikoner.</summary>
    internal static class Utseende
    {
        public static readonly Color Marin = Color.FromArgb(0x06, 0x1a, 0x46);
        public static readonly Color Korall = Color.FromArgb(0xff, 0xaa, 0xa3);
        public static readonly Color MarinDampad = Color.FromArgb(184, 0x06, 0x1a, 0x46); // rgba(6,26,70,.72)
        public static readonly Color Gra = Color.FromArgb(0x4a, 0x58, 0x78);
        public static readonly Color TangentKant = Color.FromArgb(0xc9, 0xd0, 0xdc);
        public static readonly Color PrickRedo = Color.FromArgb(0x7f, 0xd6, 0xa4);
        public static readonly Color PrickSpelar = Korall;
        public static readonly Color PrickLaddar = Color.FromArgb(0x9f, 0xb0, 0xcf);

        private static readonly PrivateFontCollection _typsnitt = new PrivateFontCollection();
        private static readonly Dictionary<int, (FontFamily Familj, FontStyle Stil)> _vikter = new Dictionary<int, (FontFamily, FontStyle)>();

        static Utseende()
        {
            foreach (int vikt in new[] { 400, 500, 600, 700 })
            {
                try
                {
                    byte[] data = LasResurs($"BeVietnamPro-{vikt}.ttf");
                    IntPtr minne = Marshal.AllocCoTaskMem(data.Length); // lever så länge appen lever
                    Marshal.Copy(data, 0, minne, data.Length);
                    _typsnitt.AddMemoryFont(minne, data.Length);
                }
                catch { }
            }
            FontFamily? Hitta(string namn)
            {
                foreach (var f in _typsnitt.Families)
                    if (f.Name.Equals(namn, StringComparison.OrdinalIgnoreCase)) return f;
                return null;
            }
            var bas = Hitta("Be Vietnam Pro");
            var medium = Hitta("Be Vietnam Pro Medium");
            var halvfet = Hitta("Be Vietnam Pro SemiBold");
            // Fetstilen har eget familjenamn i filen: i samma familj som normalvikten ritar GDI+ annars en påhittad
            // fetstil av normalvikten (tunnare strecken än typsnittets 700).
            var fet = Hitta("Be Vietnam Pro Bold");
            var reserv = new FontFamily("Segoe UI");
            _vikter[400] = (bas ?? reserv, FontStyle.Regular);
            _vikter[500] = (medium ?? bas ?? reserv, FontStyle.Regular);
            _vikter[600] = (halvfet ?? bas ?? reserv, halvfet == null ? FontStyle.Bold : FontStyle.Regular);
            _vikter[700] = fet != null ? (fet, FontStyle.Regular) : (bas ?? reserv, FontStyle.Bold);
        }

        public static byte[] LasResurs(string namn)
        {
            using Stream? s = Assembly.GetExecutingAssembly().GetManifestResourceStream(namn);
            if (s == null) throw new FileNotFoundException(namn);
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }

        /// <summary>Typsnittet i en vikt (400, 500, 600, 700) och storlek i pixlar.</summary>
        public static Font Typsnitt(int vikt, float px)
        {
            var (familj, stil) = _vikter[vikt];
            return new Font(familj, px, stil, GraphicsUnit.Pixel);
        }

        /// <summary>Avståndet från textens överkant till baslinjen när GDI+ ritar texten.</summary>
        public static float Uppstapel(Font f)
        {
            var ff = f.FontFamily;
            return f.Size * ff.GetCellAscent(f.Style) / ff.GetEmHeight(f.Style);
        }

        private static readonly StringFormat _format = SkapaFormat();

        private static StringFormat SkapaFormat()
        {
            var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            return sf;
        }

        public static float Bredd(Graphics g, string text, Font f)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            return g.MeasureString(text, f, PointF.Empty, _format).Width;
        }

        /// <summary>Ritar text med baslinjen på y. Med hoger=true är x textens högra kant.</summary>
        public static void Text(Graphics g, string text, Font f, Color farg, float x, float baslinje, bool hoger = false)
        {
            if (hoger) x -= Bredd(g, text, f);
            // Texten ritas som konturer: samma tyngd som i webbläsaren och ren kant mot genomskinligt.
            using var pensel = new SolidBrush(farg);
            using var vag = new GraphicsPath();
            vag.AddString(text, f.FontFamily, (int)f.Style, f.Size, new PointF(x, baslinje - Uppstapel(f)), _format);
            g.FillPath(pensel, vag);
        }

        /// <summary>Kortar texten med … så att den ryms i maxBredd.</summary>
        public static string Kapa(Graphics g, string text, Font f, float maxBredd)
        {
            if (Bredd(g, text, f) <= maxBredd) return text;
            for (int n = text.Length - 1; n > 0; n--)
            {
                string t = text.Substring(0, n).TrimEnd() + "…";
                if (Bredd(g, t, f) <= maxBredd) return t;
            }
            return "…";
        }

        public static GraphicsPath Rundad(RectangleF r, float radie)
        {
            float d = Math.Min(radie * 2, Math.Min(r.Width, r.Height));
            var p = new GraphicsPath();
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Graphics Rityta(Bitmap bmp)
        {
            var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.CompositingQuality = CompositingQuality.AssumeLinear; // blanda som webbläsaren (utan gammakorrigering)
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            return g;
        }

        /// <summary>Ikonen ur en .ico-resurs i närmaste storlek (Windows väljer bildrutan).</summary>
        public static Icon Ikon(string namn, int px)
        {
            using var ms = new MemoryStream(LasResurs(namn));
            return new Icon(ms, px, px);
        }

        /// <summary>Ikonen som bild i exakt px, ur närmaste större bildruta.</summary>
        public static Bitmap IkonBild(string namn, int px)
        {
            int[] rutor = { 16, 20, 24, 32, 40, 48, 64 };
            int ruta = rutor[rutor.Length - 1];
            foreach (int r in rutor) { if (r >= px) { ruta = r; break; } }
            using var ikon = Ikon(namn, ruta);
            using var kalla = ikon.ToBitmap();
            if (kalla.Width == px) return new Bitmap(kalla);
            var ut = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var g = Rityta(ut);
            g.DrawImage(kalla, new Rectangle(0, 0, px, px));
            return ut;
        }
    }
}

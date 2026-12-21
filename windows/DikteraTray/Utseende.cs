using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Diktera.Karna;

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

        // Skissens färger (utkast/verktyg-diktera/lagen/lagen.css i siffralabs)
        public static readonly Color Korall50 = Color.FromArgb(0xff, 0xf4, 0xf3);
        public static readonly Color Korall100 = Color.FromArgb(0xff, 0xe4, 0xe1);
        public static readonly Color Korall300 = Color.FromArgb(0xff, 0xc9, 0xc4);
        public static readonly Color Marin80 = Color.FromArgb(204, 0x06, 0x1a, 0x46);
        public static readonly Color Dampad = Color.FromArgb(168, 0x06, 0x1a, 0x46);   // .66
        public static readonly Color Svag = Color.FromArgb(107, 0x06, 0x1a, 0x46);     // .42
        public static readonly Color Linje = Color.FromArgb(31, 0x06, 0x1a, 0x46);     // .12
        public static readonly Color Gron = Color.FromArgb(0x7f, 0xd6, 0xa4);
        public static readonly Color Fel = Color.FromArgb(0xd4, 0x45, 0x3a);
        public static readonly Color Yta = Color.FromArgb(0xe9, 0xed, 0xf4);
        public static readonly Color MarinHover = Color.FromArgb(0x16, 0x2d, 0x5e);
        public static readonly Color MarinTryck = Color.FromArgb(0x00, 0x0d, 0x2b);

        private static readonly PrivateFontCollection _typsnitt = new PrivateFontCollection();
        private static readonly Dictionary<int, (FontFamily Familj, FontStyle Stil)> _vikter = new Dictionary<int, (FontFamily, FontStyle)>();

        [DllImport("gdi32.dll")] private static extern IntPtr AddFontMemResourceEx(IntPtr pbFont, uint cbFont, IntPtr pdv, ref uint pcFonts);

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
                    // Också för GDI, så att textfälten (TextBox) skriver i samma typsnitt
                    uint antal = 0;
                    Svar.InteNoll(AddFontMemResourceEx(minne, (uint)data.Length, IntPtr.Zero, ref antal).ToInt64(), "AddFontMemResourceEx");
                }
                catch (Exception e) when (e is FileNotFoundException or ArgumentException or ExternalException)
                {
                    Logg.Fel($"Typsnittet Be Vietnam Pro {vikt}, Segoe UI tar dess plats", e);
                }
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

        /// <summary>Bryter texten i rader som ryms i maxBredd, ord för ord.</summary>
        public static List<string> Radbryt(Graphics g, string text, Font f, float maxBredd)
        {
            var rader = new List<string>();
            string rad = "";
            foreach (string ord in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string prov = rad.Length == 0 ? ord : rad + " " + ord;
                if (rad.Length > 0 && Bredd(g, prov, f) > maxBredd) { rader.Add(rad); rad = ord; }
                else rad = prov;
            }
            if (rad.Length > 0) rader.Add(rad);
            return rader;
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

        /// <summary>
        /// Skissens ikoner (24-rutnät, streck 1,75, runda ändar), ritade i storlek px med övre vänstra hörnet i (x, y).
        /// </summary>
        public static void Ikon(Graphics g, string namn, float x, float y, float px, Color farg, float streck = 1.75f)
        {
            var gammal = g.Transform;
            g.TranslateTransform(x, y);
            g.ScaleTransform(px / 24f, px / 24f);
            using var p = new Pen(farg, streck) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            switch (namn)
            {
                case "bock":
                    g.DrawLines(p, new[] { new PointF(5, 12.5f), new PointF(9.5f, 17), new PointF(19, 7.5f) });
                    break;
                case "kryss":
                    g.DrawLine(p, 7, 7, 17, 17); g.DrawLine(p, 17, 7, 7, 17);
                    break;
                case "pil":
                    g.DrawLine(p, 5, 12, 19, 12);
                    g.DrawLines(p, new[] { new PointF(13, 6), new PointF(19, 12), new PointF(13, 18) });
                    break;
                case "av":
                    // Avsluta: en bruten ring med ett streck uppifrån
                    g.DrawArc(p, 5, 5.5f, 14, 14, -55, 290);
                    g.DrawLine(p, 12, 3.5f, 12, 11.5f);
                    break;
                case "ner":
                    // Uppdatera: en pil ner mot en linje
                    g.DrawLine(p, 12, 4, 12, 15);
                    g.DrawLines(p, new[] { new PointF(7, 10.5f), new PointF(12, 15.5f), new PointF(17, 10.5f) });
                    g.DrawLine(p, 5.5f, 20, 18.5f, 20);
                    break;
                case "sok":
                    // Sök efter ny version: en pil runt, som Windows Uppdatering
                    g.DrawArc(p, 4, 4, 16, 16, 0, 312);
                    g.DrawLines(p, new[] { new PointF(19.5f, 3.5f), new PointF(19.5f, 8), new PointF(15, 8) });
                    break;
                case "hoger":
                    g.DrawLines(p, new[] { new PointF(9.5f, 6), new PointF(15.5f, 12), new PointF(9.5f, 18) });
                    break;
                case "mik":
                    using (var v = Rundad(new RectangleF(9, 3, 6, 12), 3)) g.DrawPath(p, v);
                    g.DrawArc(p, 5, 4, 14, 14, 0, 180);
                    g.DrawLine(p, 12, 18, 12, 21);
                    break;
                case "tangent":
                    using (var v = Rundad(new RectangleF(3, 6, 18, 12), 2)) g.DrawPath(p, v);
                    foreach (float px2 in new[] { 7f, 11f, 15f }) g.DrawLine(p, px2, 10, px2 + 0.01f, 10);
                    g.DrawLine(p, 7, 14, 17, 14);
                    break;
                case "mus":
                    using (var v = Rundad(new RectangleF(7, 3, 10, 18), 5)) g.DrawPath(p, v);
                    g.DrawLine(p, 12, 7, 12, 10);
                    break;
                case "bok":
                    using (var v = new GraphicsPath())
                    {
                        v.AddLine(5, 19.5f, 5, 4.5f);
                        v.AddArc(5, 3, 3, 3, 180, 90);
                        v.AddLine(6.5f, 3, 19, 3);
                        v.AddLine(19, 3, 19, 18);
                        v.AddLine(19, 18, 6.5f, 18);
                        v.AddArc(5, 18, 3, 3, 270, -90);
                        v.AddArc(5, 18, 3, 3, 180, -90);
                        v.AddLine(6.5f, 21, 19, 21);
                        g.DrawPath(p, v);
                    }
                    break;
                case "reglage":
                    g.DrawLine(p, 4, 7, 13, 7); g.DrawLine(p, 17, 7, 20, 7);
                    g.DrawLine(p, 4, 17, 7, 17); g.DrawLine(p, 11, 17, 20, 17);
                    g.DrawEllipse(p, 13, 5, 4, 4); g.DrawEllipse(p, 7, 15, 4, 4);
                    break;
                case "info":
                    g.DrawEllipse(p, 3, 3, 18, 18);
                    g.DrawLine(p, 12, 11, 12, 16); g.DrawLine(p, 12, 8, 12, 8.01f);
                    break;
                case "plus":
                    g.DrawLine(p, 12, 5, 12, 19); g.DrawLine(p, 5, 12, 19, 12);
                    break;
                case "sop":
                    g.DrawLine(p, 4, 7, 20, 7); g.DrawLine(p, 10, 11, 10, 17); g.DrawLine(p, 14, 11, 14, 17);
                    g.DrawLines(p, new[] { new PointF(6, 7), new PointF(7, 20), new PointF(17, 20), new PointF(18, 7) });
                    g.DrawLines(p, new[] { new PointF(9, 7), new PointF(9, 4), new PointF(15, 4), new PointF(15, 7) });
                    break;
            }
            g.Transform = gammal;
        }

        /// <summary>Bocken ritad till andelen del (0–1) av sin längd, som när den dras med pennan.</summary>
        public static void Bock(Graphics g, float x, float y, float px, Color farg, double del, float streck = 2.2f)
        {
            if (del <= 0) return;
            var a = new PointF(5, 12.5f); var b = new PointF(9.5f, 17); var c = new PointF(19, 7.5f);
            float l1 = (float)Math.Sqrt(4.5 * 4.5 * 2), l2 = (float)Math.Sqrt(9.5 * 9.5 * 2), l = (float)(del * (l1 + l2));
            var gammal = g.Transform;
            g.TranslateTransform(x, y);
            g.ScaleTransform(px / 24f, px / 24f);
            using var p = new Pen(farg, streck) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            if (l <= l1)
            {
                float t = l / l1;
                g.DrawLine(p, a, new PointF(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
            }
            else
            {
                float t = Math.Min(1, (l - l1) / l2);
                g.DrawLines(p, new[] { a, b, new PointF(b.X + (c.X - b.X) * t, b.Y + (c.Y - b.Y) * t) });
            }
            g.Transform = gammal;
        }

        /// <summary>Tangenten som i skissen (.kap): vit med en kant som ger djup; nedtryckt sjunker den 2 px.</summary>
        public static RectangleF Tangent(Graphics g, string text, float x, float y, bool stor, double vald, double nere = 0,
            float minBredd = 0, double alfa = 1)
        {
            using var f = Typsnitt(600, stor ? 15 : 13);
            float h = stor ? 40 : 26, botten = stor ? 4 : 3, radie = stor ? 9 : 6;
            float b = TangentBredd(g, text, stor, minBredd);
            float sjunk = (float)(Math.Clamp(nere, 0, 1) * (botten - 1));
            var kant = Rorelse.Alfa(Rorelse.Blanda(TangentKant, MarinTryck, vald), alfa);
            var ring = Rorelse.Alfa(Rorelse.Blanda(TangentKant, Marin, vald), alfa);
            var yta = Rorelse.Alfa(Rorelse.Blanda(Color.White, Marin, vald), alfa);
            using (var v = Rundad(new RectangleF(x - 1, y - 1, b + 2, h + 2), radie + 1))
            using (var pe = new SolidBrush(ring))
                g.FillPath(pe, v);
            using (var v = Rundad(new RectangleF(x, y, b, h), radie))
            using (var pe = new SolidBrush(kant))
                g.FillPath(pe, v);
            using (var v = Rundad(new RectangleF(x, y + sjunk, b, h - botten), radie))
            using (var pe = new SolidBrush(yta))
                g.FillPath(pe, v);
            float tb = Bredd(g, text, f);
            float bas = y + sjunk + (h - botten) / 2 + f.Size * 0.36f;
            Text(g, text, f, Rorelse.Alfa(Rorelse.Blanda(Marin, Color.White, vald), alfa), x + (b - tb) / 2, bas);
            return new RectangleF(x, y, b, h);
        }

        public static float TangentBredd(Graphics g, string text, bool stor, float minBredd = 0)
        {
            using var f = Typsnitt(600, stor ? 15 : 13);
            return Math.Max(Math.Max(stor ? 56 : 30, minBredd), Bredd(g, text, f) + (stor ? 24 : 16));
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

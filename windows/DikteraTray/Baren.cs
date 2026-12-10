using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DikteraTray
{
    /// <summary>
    /// Baren: syns bara medan man håller in knappen, mitt ovanför Aktivitetsfältet. Lägespillen överst, under den en
    /// vit bar med ikonen, ljudnivån och tiden. Tar aldrig fokus och släpper igenom musen, så att texten hamnar där
    /// markören står. Måtten är skissens.
    /// </summary>
    internal sealed class Baren : LagerFonster
    {
        public const int Staplar = 19;
        public const float Hojd = 92;

        public Baren() : base(klickaIgenom: true) { }

        /// <summary>Visar eller ritar om Baren med nivåerna (0–1, äldst först) på skärmen där musen är.</summary>
        public void Visa(float[] nivaer, TimeSpan tid, string tangent)
        {
            var skarm = Screen.FromPoint(Cursor.Position);
            float s = Skarmar.Skala(skarm);
            using var bild = Rita(nivaer, tid, tangent, s);
            var yta = skarm.WorkingArea;
            int x = yta.Left + (yta.Width - bild.Width) / 2;
            int y = yta.Bottom - (int)Math.Round(16 * s) - bild.Height;
            Visa(bild, new Point(x, y));
        }

        public static string Pilltext(string tangent) => $"Spelar in · släpp {tangent} när du är klar";

        public static Bitmap Rita(float[] nivaer, TimeSpan tid, string tangent, float s)
        {
            string pilltext = Pilltext(tangent);
            string tidtext = $"{(int)tid.TotalMinutes}:{tid.Seconds:00}";
            using var f13 = Utseende.Typsnitt(500, 13);
            using var f13h = Utseende.Typsnitt(600, 13);
            float pillB, tidB;
            using (var matyta = Graphics.FromHwnd(IntPtr.Zero))
            {
                pillB = 14 + Utseende.Bredd(matyta, pilltext, f13) + 14;
                tidB = Utseende.Bredd(matyta, tidtext, f13h);
            }
            float barB = 2 + 12 + 22 + 14 + (Staplar * 6 - 3) + 14 + tidB + 18 + 2;
            float bredd = Math.Max(pillB, barB);

            var bmp = new Bitmap((int)Math.Ceiling(bredd * s), (int)Math.Ceiling(Hojd * s), PixelFormat.Format32bppArgb);
            using var g = Utseende.Rityta(bmp);
            g.ScaleTransform(s, s);
            var marin = Utseende.Marin;

            var pill = new RectangleF((bredd - pillB) / 2, 0, pillB, 30);
            using (var vag = Utseende.Rundad(pill, 15))
            using (var pensel = new SolidBrush(marin))
                g.FillPath(pensel, vag);
            Utseende.Text(g, pilltext, f13, Color.White, pill.X + 14, 19.6f);

            var bar = new RectangleF((bredd - barB) / 2, 40, barB, 52);
            using (var vag = Utseende.Rundad(bar, 26))
                g.FillPath(Brushes.White, vag);
            using (var vag = Utseende.Rundad(new RectangleF(bar.X + 1, bar.Y + 1, bar.Width - 2, bar.Height - 2), 25))
            using (var penna = new Pen(marin, 2))
                g.DrawPath(penna, vag);

            // Ikonen i exakta pixlar, så att den inte blir suddig
            int ikonPx = (int)Math.Round(22 * s);
            using (var ikon = Utseende.IkonBild("baren.ico", ikonPx))
            {
                var gammal = g.Transform;
                g.ResetTransform();
                g.DrawImage(ikon, (int)Math.Round((bar.X + 14) * s), (int)Math.Round(55 * s), ikonPx, ikonPx);
                g.Transform = gammal;
            }

            using (var pensel = new SolidBrush(marin))
            {
                for (int i = 0; i < Staplar; i++)
                {
                    float niva = i < nivaer.Length ? Math.Clamp(nivaer[i], 0f, 1f) : 0f;
                    float h = 6 + niva * 22;
                    using var vag = Utseende.Rundad(new RectangleF(bar.X + 50 + i * 6, 66 - h / 2, 3, h), 1.5f);
                    g.FillPath(pensel, vag);
                }
            }
            Utseende.Text(g, tidtext, f13h, Utseende.Gra, bar.X + 50 + Staplar * 6 - 3 + 14, 70.6f);
            return bmp;
        }
    }

    internal static class Skarmar
    {
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point pt, uint dwFlags);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

        /// <summary>Skärmens skalning (1,0 vid 100 %, 1,5 vid 150 % …).</summary>
        public static float Skala(Screen skarm)
        {
            try
            {
                var mitt = new Point(skarm.Bounds.Left + skarm.Bounds.Width / 2, skarm.Bounds.Top + skarm.Bounds.Height / 2);
                IntPtr mon = MonitorFromPoint(mitt, 2);
                if (GetDpiForMonitor(mon, 0, out uint dx, out _) == 0 && dx > 0) return dx / 96f;
            }
            catch { }
            return 1f;
        }

        public static void TillForgrunden(IntPtr hwnd) => SetForegroundWindow(hwnd);
    }
}

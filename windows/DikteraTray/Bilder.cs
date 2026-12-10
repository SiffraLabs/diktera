using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace DikteraTray
{
    /// <summary>Diktera.exe --bild &lt;mapp&gt;: Cellen och Baren ritade med samma kod som på skärmen, i 100, 150 och 200 %.</summary>
    internal static class Bilder
    {
        // Skissens ljudnivåer (staplarnas höjd 6–28 px)
        private static readonly int[] SkissVag = { 6, 10, 16, 22, 14, 26, 18, 12, 20, 28, 16, 10, 22, 14, 8, 12, 18, 10, 6 };

        public static void Skriv(string mapp)
        {
            Directory.CreateDirectory(mapp);
            var lagen = new[]
            {
                ("redo", "Redo", Utseende.PrickRedo),
                ("spelar", "Spelar in", Utseende.PrickSpelar),
                ("laddar", "Laddar", Utseende.PrickLaddar),
            };
            var nivaer = Array.ConvertAll(SkissVag, h => (h - 6) / 22f);
            foreach (float s in new[] { 1f, 1.5f, 2f })
            {
                string pct = ((int)(s * 100)).ToString();
                foreach (var (namn, lage, prick) in lagen)
                {
                    var d = new CellData(lage, prick, "F9", "Jabra Evolve2", "1 284 ord");
                    using var bmp = Cellen.RitaMedSkugga(d, s, out _, out _);
                    bmp.Save(Path.Combine(mapp, $"cellen-{namn}-{pct}.png"), ImageFormat.Png);
                }
                using var lang = Cellen.RitaMedSkugga(new CellData("Redo", Utseende.PrickRedo, "Höger Ctrl",
                    "Mikrofon (Realtek(R) High Definition Audio)", "0 ord"), s, out _, out _);
                lang.Save(Path.Combine(mapp, $"cellen-lang-mikrofon-{pct}.png"), ImageFormat.Png);
                using var bar = Baren.Rita(nivaer, TimeSpan.FromSeconds(7), "F9", s);
                bar.Save(Path.Combine(mapp, $"baren-{pct}.png"), ImageFormat.Png);
            }
        }
    }
}

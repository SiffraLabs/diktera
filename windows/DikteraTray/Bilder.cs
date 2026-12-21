using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>
    /// Diktera.exe --bild &lt;mapp&gt;: varje läge i Baren, Cellen, rutan om ny version, inställningarnas sidor och
    /// välkomstens steg, ritade med samma kod som på skärmen i 100, 150 och 200 %.
    /// Diktera.exe --film &lt;mapp&gt;: rörelserna bildruta för bildruta (60 per sekund) med klockan stilla på varje
    /// ruta, så att filmen visar exakt det skärmen visar. ffmpeg gör filmen av rutorna.
    /// </summary>
    internal static class Bilder
    {
        private static readonly float[] Tal =
            { .1f, .3f, .55f, .8f, .5f, .95f, .65f, .35f, .7f, 1f, .55f, .3f, .8f, .45f, .2f, .35f, .6f, .3f, .15f, .4f, .75f, .5f, .25f, .1f };

        public static void Skriv(string mapp)
        {
            Directory.CreateDirectory(mapp);
            Klocka.Fast = 100;
            var app = new Provappen();
            foreach (float s in new[] { 1f, 1.5f, 2f })
            {
                string pct = ((int)(s * 100)).ToString(CultureInfo.InvariantCulture);
                foreach (BarLage l in Enum.GetValues<BarLage>())
                {
                    if (l == BarLage.Dold) continue;
                    // CA2000: bildverktyget avslutas direkt efter bilderna, och processen släpper resten (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                    var bar = NyBar(l);
                    Klocka.Fast = 200;
                    using var bmp = bar.Rita(s, out _);
                    bmp.Save(Path.Combine(mapp, $"baren-{Gemen(l)}-{pct}.png"), ImageFormat.Png);
                    Klocka.Fast = 100;
                }
                // Mikrofonens besked i Baren, ett per fel
                foreach (MikFel fel in Enum.GetValues<MikFel>())
                {
                    if (fel == MikFel.Ingen) continue;
                    uint kod = fel switch { MikFel.Upptagen => 4u, MikFel.Saknas => 2u, MikFel.Format => 32u, MikFel.Annat => 1u, _ => 0u };
                    // CA2000: bildverktyget avslutas direkt efter bilderna, och processen släpper resten (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                    var bar = new Baren { Besked = new MikBesked(fel, kod) };
                    Klocka.Fast = 100; bar.Byt(BarLage.IngenMik); Klocka.Fast = 200;
                    using var bmp = bar.Rita(s, out _);
                    bmp.Save(Path.Combine(mapp, $"baren-mik-{Gemen(fel)}-{pct}.png"), ImageFormat.Png);
                    Klocka.Fast = 100;
                }
                // Menyn vid högerklick
                var mikar = new List<(int, string)> { (0, "Mikrofonmatris (Realtek Audio)"), (1, "Jabra Evolve2 65") };
                // CA2000: bildverktyget avslutas direkt efter bilderna, och processen släpper resten (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                var meny = new Menyn(new MenyData("Redo", Utseende.PrickRedo, "F9", mikar, 0, "0.4.1"));
                foreach (string? over in new[] { null, "mik:1", "sok" })
                    using (var b = meny.Skiss(s, over))
                        b.Save(Path.Combine(mapp, $"meny{(over == null ? "" : over == "sok" ? "-sok" : "-hover")}-{pct}.png"), ImageFormat.Png);
                // De senaste dikteringarna i menyn
                var idag = DateTime.Today;
                var senaste = new List<Diktering>
                {
                    new Diktering("Hej Anna, jag skickar underlaget till mötet på torsdag så att ni hinner titta på det innan. ", idag.AddHours(14).AddMinutes(32)),
                    new Diktering("Kan vi flytta avstämningen till nästa vecka? ", idag.AddHours(14).AddMinutes(18)),
                    new Diktering("Tack för i dag, det var ett bra möte och jag återkommer med offerten i morgon. ", idag.AddHours(11).AddMinutes(5)),
                };
                // CA2000: bildverktyget avslutas direkt efter bilderna, och processen släpper resten (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                var menyS = new Menyn(new MenyData("Redo", Utseende.PrickRedo, "F9", mikar, 0, null, senaste));
                foreach (string? over in new[] { null, "sen:0" })
                    using (var b = menyS.Skiss(s, over))
                        b.Save(Path.Combine(mapp, $"meny-senaste{(over == null ? "" : "-hover")}-{pct}.png"), ImageFormat.Png);
                using (var cell = Cellen.RitaMedSkugga(new CellData("Redo", Utseende.PrickRedo, "F9", "Jabra Evolve2 65", "1 284 ord"), s, out _, out _))
                    cell.Save(Path.Combine(mapp, $"cellen-{pct}.png"), ImageFormat.Png);
                // CA2000: bildverktyget avslutas direkt efter bilderna, och processen släpper resten (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                var notis = new Notis();
                Klocka.Fast = 100; notis.Visa("0.6.1"); Klocka.Fast = 200;
                using (var n = notis.RitaBild(s, out _, out _)) n.Save(Path.Combine(mapp, $"ny-version-{pct}.png"), ImageFormat.Png);
                Klocka.Fast = 100; notis.Framsteg(0.43); Klocka.Fast = 200;
                using (var n = notis.RitaBild(s, out _, out _)) n.Save(Path.Combine(mapp, $"ny-version-hamtar-{pct}.png"), ImageFormat.Png);
                Klocka.Fast = 100; notis.VisaKlar("0.6.1"); Klocka.Fast = 200;
                using (var n = notis.RitaBild(s, out _, out _)) n.Save(Path.Combine(mapp, $"ny-version-klar-{pct}.png"), ImageFormat.Png);
                // Rutan med vad den nya versionen gör, och Sök efter ny version: söker, senaste, fel
                string nytt = Inbyggt.Nyheter.Count > 0 ? Inbyggt.Nyheter[0].Text : "Sök efter ny version i menyn.";
                Klocka.Fast = 100; notis.Visa("0.6.7", nytt); Klocka.Fast = 200;
                using (var n = notis.RitaBild(s, out _, out _)) n.Save(Path.Combine(mapp, $"ny-version-nytt-{pct}.png"), ImageFormat.Png);
                Klocka.Fast = 100; notis.Framsteg(0.43); Klocka.Fast = 200;
                using (var n = notis.RitaBild(s, out _, out _)) n.Save(Path.Combine(mapp, $"ny-version-nytt-hamtar-{pct}.png"), ImageFormat.Png);
                foreach (var lage in new[] { Notis.Lage.Soker, Notis.Lage.Senaste, Notis.Lage.Fel })
                {
                    Klocka.Fast = 100; notis.Stang(); notis.VisaLage(lage, "0.6.7"); Klocka.Fast = 200;
                    using var n = notis.RitaBild(s, out _, out _);
                    n.Save(Path.Combine(mapp, $"sok-{Gemen(lage)}-{pct}.png"), ImageFormat.Png);
                }
                Klocka.Fast = 100;
                // CA2000: bildverktyget avslutas direkt efter bilderna, och processen släpper resten (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                var f = new Fonstret(app) { Film = true };
                foreach (Sida sida in Enum.GetValues<Sida>())
                {
                    Klocka.Fast = 100;
                    f.FilmVisa(sida);
                    Klocka.Fast = 200;
                    using var b = f.RitaBild(s);
                    b.Save(Path.Combine(mapp, $"installningar-{Gemen(sida)}-{pct}.png"), ImageFormat.Png);
                }
                // Om Diktera när en ny version finns: rutan överst, listan kortas så att den ryms
                app.Ny = "0.6.8";
                Klocka.Fast = 100; f.FilmVisa(Sida.Om); Klocka.Fast = 200;
                using (var b = f.RitaBild(s)) b.Save(Path.Combine(mapp, $"installningar-om-ny-{pct}.png"), ImageFormat.Png);
                app.Ny = null;
                using var v = new Valkommen(app) { Film = true };
                for (int steg = 0; steg < 3; steg++)
                {
                    Klocka.Fast = 100;
                    v.FilmSteg(steg);
                    v.Mata();
                    Klocka.Fast = 200;
                    v.Mata();
                    using var b = v.RitaBild(s);
                    b.Save(Path.Combine(mapp, $"valkommen-{steg + 1}-{pct}.png"), ImageFormat.Png);
                }
            }
            Klocka.Fast = null;
        }

        private static string Gemen(Enum v) => new string(v.ToString().Select(char.ToLowerInvariant).ToArray());

        private static Baren NyBar(BarLage l)
        {
            var bar = new Baren { Ord = 42, App = "Outlook", Tid = TimeSpan.FromSeconds(7), Framsteg = 0.47, Hamtat = "312 av 660 MB" };
            Klocka.Fast = 100;
            bar.Byt(l);
            if (l == BarLage.Spelar || l == BarLage.Skriver)
            {
                if (l == BarLage.Skriver) { bar.Byt(BarLage.Spelar); }
                for (int i = 0; i < 26; i++)
                {
                    bar.NyNiva(Tal[i % Tal.Length]);
                    Klocka.Fast = 100 + (i + 1) * 0.05;
                    bar.StegaVag();
                }
                if (l == BarLage.Skriver) bar.Byt(BarLage.Skriver);
            }
            return bar;
        }

        // ---------------- Filmen ----------------

        private const int Fps = 60;

        /// <summary>Skriver rutorna för varje scen i en egen mapp: baren, fel, cellen, inställningarna, välkomsten.</summary>
        public static void Film(string mapp, float s = 1.5f)
        {
            Directory.CreateDirectory(mapp);
            var app = new Provappen();
            FilmBaren(Path.Combine(mapp, "1-baren"), s);
            FilmFel(Path.Combine(mapp, "2-fel"), s);
            FilmCellen(Path.Combine(mapp, "3-cellen"), s);
            FilmInstallningar(Path.Combine(mapp, "4-installningar"), s, app);
            FilmValkommen(Path.Combine(mapp, "5-valkommen"), s, app);
            Klocka.Fast = null;
        }

        /// <summary>En skrivbordsyta med Aktivitetsfältet och ikonen vid klockan, som i skisserna.</summary>
        private static Bitmap Skrivbord(int w, int h, float s, Color ikon)
        {
            // CA2000: bilden går till den som ritar, som släpper den med using (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using var g = Utseende.Rityta(bmp);
            using (var pe = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(0xdf, 0xe4, 0xee), Color.FromArgb(0xd0, 0xd7, 0xe4), 90f))
                g.FillRectangle(pe, 0, 0, w, h);
            float tb = 40 * s;
            using (var pe = new SolidBrush(Color.FromArgb(242, 246, 247, 250))) g.FillRectangle(pe, 0, h - tb, w, tb);
            using (var p = new Pen(Color.FromArgb(20, 6, 26, 70))) g.DrawLine(p, 0, h - tb, w, h - tb);
            using var f = Utseende.Typsnitt(400, 12 * s);
            Utseende.Text(g, "21:40", f, Utseende.Marin, w - 16 * s, h - tb / 2 + 4.5f * s, hoger: true);
            float ix = w - 16 * s - Utseende.Bredd(g, "21:40", f) - 30 * s;
            using (var v = Utseende.Rundad(new RectangleF(ix, h - tb / 2 - 9 * s, 18 * s, 18 * s), 4 * s))
            using (var pe = new SolidBrush(ikon)) g.FillPath(pe, v);
            using var fd = Utseende.Typsnitt(700, 9 * s);
            Utseende.Text(g, "Dk", fd, Utseende.Marin, ix + 3.2f * s, h - tb / 2 + 3.4f * s);
            return bmp;
        }

        private static void Ruta(string mapp, int nr, Bitmap bmp) => bmp.Save(Path.Combine(mapp, $"{nr:00000}.png"), ImageFormat.Png);

        private static void LaggBar(Graphics g, Baren bar, float s, int w, int h)
        {
            using var b = bar.Rita(s, out _);
            var horn = Baren.KapselHorn(s);
            int x = (w - b.Width) / 2;
            int y = h - (int)(40 * s) - (int)Math.Round((16 + Baren.H) * s) - (int)horn.Y;
            using var ia = new ImageAttributes();
            ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)bar.Alfa });
            g.DrawImage(b, new Rectangle(x, y, b.Width, b.Height), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, ia);
        }

        private static void FilmBaren(string mapp, float s)
        {
            Directory.CreateDirectory(mapp);
            int w = (int)(760 * s), h = (int)(240 * s);
            // CA2000: bildverktyget avslutas direkt efter filmen, och processen släpper resten (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
            var bar = new Baren { Tangent = "F9", App = "Outlook" };
            var rnd = new Random(7);
            double t0 = 1000;
            int nr = 0;
            double langd = 6.2;
            double nastaNiva = 0;
            int ord = 0;
            for (double t = 0; t < langd; t += 1.0 / Fps)
            {
                Klocka.Fast = t0 + t;
                if (Mellan(t, 0.3)) bar.Byt(BarLage.Spelar);
                if (t >= 0.3 && t < 3.0)
                {
                    // Två nivåer var tionde sekund, som från mikrofonen
                    while (nastaNiva <= t)
                    {
                        double tal = 0.5 + 0.5 * Math.Sin(t * 5.3) * Math.Sin(t * 1.7 + 1);
                        bool paus = t > 1.6 && t < 1.85;
                        // CA5394: slumpen ger nivåmätaren i filmen liv och har inget med säkerhet att göra; fast frö så att filmen blir likadan varje gång (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca5394)
                        float n1 = paus ? 0.02f : (float)Math.Clamp(tal * (0.6 + 0.6 * rnd.NextDouble()), 0, 1);
                        // CA5394: slumpen ger nivåmätaren i filmen liv och har inget med säkerhet att göra; fast frö så att filmen blir likadan varje gång (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca5394)
                        float n2 = paus ? 0.02f : (float)Math.Clamp(tal * (0.6 + 0.6 * rnd.NextDouble()), 0, 1);
                        bar.NyNiva(n1 * n1 * 1.4f); bar.NyNiva(n2 * n2 * 1.4f);
                        nastaNiva += 0.1;
                    }
                    bar.Tid = TimeSpan.FromSeconds(t - 0.3);
                    bar.StegaVag();
                    bar.Uppdatera();
                }
                else nastaNiva = t;
                if (Mellan(t, 3.0)) bar.Byt(BarLage.Skriver);
                if (Mellan(t, 3.9)) { ord = 42; bar.Ord = ord; bar.Byt(BarLage.Klart); }
                if (Mellan(t, 3.9 + 1.9)) bar.Byt(BarLage.Dold);
                // CA2000: using släpper den också när ett undantag kastas, vilket analysen inte ser här (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                using var bmp = Skrivbord(w, h, s, Utseende.Korall);
                using (var g = Graphics.FromImage(bmp))
                    if (t >= 0.3) LaggBar(g, bar, s, w, h);
                Ruta(mapp, nr++, bmp);
            }
        }

        private static void FilmFel(string mapp, float s)
        {
            Directory.CreateDirectory(mapp);
            int w = (int)(760 * s), h = (int)(240 * s);
            // CA2000: bildverktyget avslutas direkt efter filmen, och processen släpper resten (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
            var bar = new Baren { Tangent = "F9", Framsteg = 0.12, Hamtat = "79 av 660 MB" };
            double t0 = 2000;
            int nr = 0;
            for (double t = 0; t < 7.4; t += 1.0 / Fps)
            {
                Klocka.Fast = t0 + t;
                if (Mellan(t, 0.3)) bar.Byt(BarLage.Laddar);
                if (t > 0.3 && t < 2.2)
                {
                    double f = 0.12 + (t - 0.3) / 1.9 * 0.86;
                    bar.Framsteg = f;
                    bar.Hamtat = $"{(int)(f * 660)} av 660 MB";
                    if (((int)(t * 60)) % 15 == 0) bar.Uppdatera();
                }
                if (Mellan(t, 2.4)) bar.Byt(BarLage.Dold);
                if (Mellan(t, 3.0)) bar.Byt(BarLage.IngenMik);
                if (Mellan(t, 3.8)) bar.FilmHover(true);
                if (Mellan(t, 4.4)) bar.FilmHover(false);
                if (Mellan(t, 4.8)) bar.Byt(BarLage.Motorn);
                if (Mellan(t, 6.4)) bar.Byt(BarLage.Dold);
                // CA2000: using släpper den också när ett undantag kastas, vilket analysen inte ser här (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                using var bmp = Skrivbord(w, h, s, t > 0.3 && t < 2.4 ? Utseende.PrickLaddar : Utseende.Korall);
                using (var g = Graphics.FromImage(bmp))
                {
                    if (t >= 0.3) LaggBar(g, bar, s, w, h);
                    if (t > 3.5 && t < 4.6) Pekare(g, w / 2f + 128 * s, h - 40 * s - 39 * s + (float)Math.Max(0, 4.0 - t) * 30 * s, s);
                }
                Ruta(mapp, nr++, bmp);
            }
        }

        private static void FilmCellen(string mapp, float s)
        {
            Directory.CreateDirectory(mapp);
            int w = (int)(760 * s), h = (int)(520 * s);
            double t0 = 3000;
            int nr = 0;
            var inV = new Varde(0);
            var ordH = new Varde(0);
            var instH = new Varde(0);
            var data = new CellData("Redo", Utseende.PrickRedo, "F9", "Jabra Evolve2 65", "1 284 ord");
            for (double t = 0; t < 4.2; t += 1.0 / Fps)
            {
                Klocka.Fast = t0 + t;
                if (Mellan(t, 0.4)) inV.Till(1, Rorelse.Normal);
                if (Mellan(t, 1.4)) ordH.Till(1, Rorelse.Normal);
                if (Mellan(t, 2.0)) ordH.Till(0, Rorelse.Normal);
                if (Mellan(t, 2.2)) instH.Till(1, Rorelse.Normal);
                if (Mellan(t, 2.9)) instH.Till(0, Rorelse.Normal);
                if (Mellan(t, 3.3)) inV.Till(0, Rorelse.Normal);
                using var bmp = Skrivbord(w, h, s, Utseende.Korall);
                using (var g = Graphics.FromImage(bmp))
                {
                    double a = Math.Clamp(inV.Nu, 0, 1);
                    using var cell = Cellen.RitaMedSkugga(data, s, ordH.F, instH.F, out var ord, out var inst);
                    int x = w - (int)Math.Round((12 + 320 + 40) * s);
                    int y = h - (int)(40 * s) - (int)Math.Round((12 + 364 + 24 - (1 - a) * 10) * s);
                    using var ia = new ImageAttributes();
                    ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)a });
                    if (a > 0.001) g.DrawImage(cell, new Rectangle(x, y, cell.Width, cell.Height), 0, 0, cell.Width, cell.Height, GraphicsUnit.Pixel, ia);
                    PointF mus = t < 1.2 ? new PointF(w - 60 * s, h - 20 * s)
                        : t < 2.1 ? new PointF(x + ord.X + ord.Width / 2, y + ord.Y + ord.Height / 2)
                        : t < 3.0 ? new PointF(x + inst.X + inst.Width / 2, y + inst.Y + inst.Height / 2)
                        : new PointF(w * 0.35f, h * 0.4f);
                    Pekare(g, mus.X, mus.Y, s);
                }
                Ruta(mapp, nr++, bmp);
            }
        }

        /// <summary>Inställningarna: menyn, korten, vippan, nivåmätaren, ett nytt ord, ett borttaget med Ångra.</summary>
        private static void FilmInstallningar(string mapp, float s, Provappen app)
        {
            Directory.CreateDirectory(mapp);
            double t0 = 4000;
            Klocka.Fast = t0;
            using var f = new Fonstret(app) { Film = true };
            f.FilmVisa(Sida.Allmant);
            int marg = (int)(40 * s);
            int w = (int)(680 * s) + 2 * marg, h = (int)(460 * s) + 2 * marg;
            using var skugga = LagerFonster.Skugga(new Size(w, h), new RectangleF(marg, marg + 8 * s, 680 * s, 460 * s), 8 * s, 32 * s, Color.FromArgb(56, 6, 26, 70));
            // Musens väg: (tid, x, y, klick)
            var vag = new List<(double T, float X, float Y, bool Klick)>
            {
                (0.0, 520, 300, false), (0.6, 400, 152, false), (0.9, 400, 152, true),          // Allmänt: Bara ikonen
                (1.5, 266, 152, false), (1.8, 266, 152, true),                                     // tillbaka till Baren
                (2.4, 600, 272, false), (2.7, 600, 272, true),                                     // Starta med Windows
                (3.3, 90, 128, false), (3.55, 90, 128, true),                                      // Knappen
                (4.3, 340, 179, false), (4.7, 340, 241, false), (5.0, 560, 303, false), (5.3, 560, 303, true), // hover, sedan Höger Ctrl
                (5.5, 560, 241, false), (5.75, 560, 241, true),
                (6.0, 90, 164, false), (6.25, 90, 164, true),                                      // Mikrofon
                (6.9, 450, 159, false), (7.2, 450, 159, true),                                     // välj Jabra
                (8.6, 90, 200, false), (8.85, 90, 200, true),                                      // Ordlista
                (10.4, 400, 206, false), (10.9, 631, 206, false), (11.2, 631, 206, true),          // ta bort raden
                (12.0, 522, 427, false), (12.5, 522, 427, false), (12.75, 522, 427, true),         // Ångra
                (13.6, 90, 236, false), (13.85, 90, 236, true),                                    // Om Diktera
                (14.8, 560, 200, false), (15.6, 560, 200, false),
            };
            int nr = 0;
            int steg = 0;
            bool skrivit = false, lagt = false;
            for (double t = 0; t < 16.2; t += 1.0 / Fps)
            {
                Klocka.Fast = t0 + t;
                while (steg + 1 < vag.Count && vag[steg + 1].T <= t) { steg++; if (vag[steg].Klick) f.FilmKlick(new PointF(vag[steg].X, vag[steg].Y)); }
                var (ta, xa, ya, _) = vag[steg];
                var (tb, xb, yb, _) = steg + 1 < vag.Count ? vag[steg + 1] : vag[steg];
                double u = tb > ta ? Rorelse.Mjuk((t - ta) / (tb - ta)) : 1;
                var mus = new PointF(Rorelse.Lerp(xa, xb, u), Rorelse.Lerp(ya, yb, u));
                // Ordlistan: skriv ett ord och tryck Enter
                if (t > 9.3 && !skrivit) { skrivit = true; }
                if (t > 9.3 && t < 9.9)
                {
                    string a = "olsson framåt", b = "Olsson-Framåt";
                    double d = (t - 9.3) / 0.6;
                    int n1 = Math.Min(a.Length, (int)(d * 2 * a.Length)), n2 = Math.Max(0, Math.Min(b.Length, (int)((d * 2 - 1) * b.Length)));
                    f.FilmSkriv(a.Substring(0, n1), b.Substring(0, n2));
                }
                if (t > 10.0 && !lagt) { lagt = true; f.FilmSkriv("olsson framåt", "Olsson-Framåt"); f.FilmEnter(); }
                f.Mata();
                // CA2000: using släpper den också när ett undantag kastas, vilket analysen inte ser här (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                using var fonster = f.RitaBild(s);
                f.FilmMus(mus);
                // CA2000: using släpper den också när ett undantag kastas, vilket analysen inte ser här (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.FromArgb(0xe4, 0xe8, 0xf0));
                    g.DrawImageUnscaled(skugga, 0, 0);
                    using (var v = Utseende.Rundad(new RectangleF(marg, marg, fonster.Width, fonster.Height), 8 * s))
                    using (var tb2 = new TextureBrush(fonster))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        tb2.TranslateTransform(marg, marg);
                        g.FillPath(tb2, v);
                    }
                    Pekare(g, marg + mus.X * s, marg + mus.Y * s, s);
                }
                Ruta(mapp, nr++, bmp);
            }
        }

        private static void FilmValkommen(string mapp, float s, Provappen app)
        {
            Directory.CreateDirectory(mapp);
            double t0 = 5000;
            Klocka.Fast = t0;
            app.Hamtar = 0.1;
            app.ArRedo = false;
            using var v = new Valkommen(app) { Film = true };
            int marg = (int)(40 * s);
            int w = (int)(680 * s) + 2 * marg, h = (int)(440 * s) + 2 * marg;
            using var skugga = LagerFonster.Skugga(new Size(w, h), new RectangleF(marg, marg + 8 * s, 680 * s, 440 * s), 8 * s, 32 * s, Color.FromArgb(56, 6, 26, 70));
            var vag = new List<(double T, float X, float Y, bool Klick)>
            {
                (0.0, 600, 300, false), (0.7, 430, 152, false), (1.0, 430, 152, true),       // Höger Ctrl
                (1.6, 346, 152, false), (1.85, 346, 152, true),                              // F9
                (2.6, 330, 366, false), (2.85, 330, 366, true),                              // Fortsätt
                (3.6, 420, 186, false), (3.85, 420, 186, true),                              // Jabra
                (5.4, 330, 366, false), (5.65, 330, 366, true),                              // Fortsätt
                (8.4, 330, 366, false), (9.0, 330, 366, false),
            };
            int nr = 0, steg = 0;
            for (double t = 0; t < 9.2; t += 1.0 / Fps)
            {
                Klocka.Fast = t0 + t;
                while (steg + 1 < vag.Count && vag[steg + 1].T <= t) { steg++; if (vag[steg].Klick) v.FilmKlick(new PointF(vag[steg].X, vag[steg].Y)); }
                var (ta, xa, ya, _) = vag[steg];
                var (tb, xb, yb, _) = steg + 1 < vag.Count ? vag[steg + 1] : vag[steg];
                double u = tb > ta ? Rorelse.Mjuk((t - ta) / (tb - ta)) : 1;
                var mus = new PointF(Rorelse.Lerp(xa, xb, u), Rorelse.Lerp(ya, yb, u));
                if (t > 5.65) app.Hamtar = Math.Min(1, 0.1 + (t - 5.65) / 1.8 * 0.9);
                if (t > 7.6) app.ArRedo = true;
                v.Mata();
                // CA2000: using släpper den också när ett undantag kastas, vilket analysen inte ser här (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                using var fonster = v.RitaBild(s);
                v.FilmMus(mus);
                // CA2000: using släpper den också när ett undantag kastas, vilket analysen inte ser här (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.FromArgb(0xe4, 0xe8, 0xf0));
                    g.DrawImageUnscaled(skugga, 0, 0);
                    using (var p = Utseende.Rundad(new RectangleF(marg, marg, fonster.Width, fonster.Height), 8 * s))
                    using (var tb2 = new TextureBrush(fonster))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        tb2.TranslateTransform(marg, marg);
                        g.FillPath(tb2, p);
                    }
                    Pekare(g, marg + mus.X * s, marg + mus.Y * s, s);
                }
                Ruta(mapp, nr++, bmp);
            }
        }

        private static bool Mellan(double t, double nar) => t >= nar && t < nar + 1.0 / Fps;

        /// <summary>Windows pil, ritad: vit med svart kant.</summary>
        private static void Pekare(Graphics g, float x, float y, float s)
        {
            var p = new[] { new PointF(0, 0), new PointF(0, 17), new PointF(4.2f, 13.2f), new PointF(7, 19.5f), new PointF(9.6f, 18.4f), new PointF(6.9f, 12.2f), new PointF(12.4f, 12.2f) };
            for (int i = 0; i < p.Length; i++) p[i] = new PointF(x + p[i].X * s, y + p[i].Y * s);
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillPolygon(Brushes.White, p);
            using (var pen = new Pen(Color.Black, 1.1f * s) { LineJoin = LineJoin.Round }) g.DrawPolygon(pen, p);
            g.Restore(st);
        }
    }

    /// <summary>En app med provdata, för bilderna och filmen.</summary>
    internal sealed class Provappen : IAppen
    {
        public double? Hamtar = 0.47;
        public bool ArRedo = true;
        private TriggerMode _knapp = TriggerMode.F9;
        private int _mik;
        private bool _baren = true, _auto = true;
        private readonly Ordlista _ord;

        public Provappen()
        {
            string fil = Path.Combine(Path.GetTempPath(), "diktera-prov-ordlista.json");
            File.WriteAllText(fil, "{\"Siffra Labs\":\"SiffraLabs\",\"saas\":\"SaaS\",\"k p i\":\"KPI\",\"team s\":\"Teams\",\"chat g p t\":\"ChatGPT\"}");
            _ord = new Ordlista(fil);
        }

        public TriggerMode Knapp => _knapp;
        public void ValjKnapp(TriggerMode m) => _knapp = m;
        public List<(int Id, string Namn)> Mikrofoner() => new List<(int, string)> { (0, "Jabra Evolve2 65"), (1, "Mikrofonmatris (Realtek(R) Audio)"), (2, "Röstbrevlåda (Teams)") };
        public int MikId => _mik;
        public void ValjMik(int id, string namn) => _mik = id;
        public bool VisaBaren => _baren;
        public void SattVisaBaren(bool pa) => _baren = pa;
        public bool Autostart => _auto;
        public void SattAutostart(bool pa) => _auto = pa;
        public string Status => ArRedo ? "Redo" : "Laddar";
        public Color StatusFarg => ArRedo ? Utseende.PrickRedo : Utseende.PrickLaddar;
        public string Version => "0.3.0";
        public string? Ny;
        public string? NyVersion => Ny;
        public void HamtaNyVersion() { }
        public double? Uppdaterar => null;
        public void StartaOmMotorn() { }
        public bool MotornStartar => false;
        public void VisaLogg() { }
        public void OppnaGithub() { }
        public void Avsluta() { }
        public Ordlista Ordlista => _ord;
        public double? Hamtning => ArRedo ? null : Hamtar;
        public string HamtatText => Hamtar.HasValue ? $"{(int)(Hamtar.Value * 660)} av 660 MB" : "";
        public bool Redo => ArRedo;
        public float MikNiva
        {
            get
            {
                double t = Klocka.Nu;
                double tal = Math.Max(0, Math.Sin(t * 4.1) * Math.Sin(t * 1.3 + 0.5));
                return (float)Math.Clamp(tal * 1.1, 0, 1);
            }
        }
        public void ProvaMik(bool pa) { }
        public string? MikFelText => null;
    }
}

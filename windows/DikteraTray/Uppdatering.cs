using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>
    /// Ny version från GitHub. Diktera ser efter själv 20 s efter start, var fjärde timme och när datorn vaknat
    /// (Program.KollaVersion). Besluten (vad GitHub svarade, om versionen är nyare, om filen stämmer) ligger i
    /// Diktera.Karna (Utgavor), med prov. Med ett klick på Uppdatera frågas GitHub igen efter den senaste releasen (rutan kan ha
    /// visats för flera timmar sedan), installationsfilen hämtas ur den, storleken och kontrollsumman (sha256 som
    /// GitHub räknat fram) jämförs, och filen körs tyst. Diktera stänger sig själv, installationen väntar på det, byter
    /// filerna utan att visa något fönster och startar Diktera igen med --uppdaterad. Ordlistan och inställningarna
    /// ligger i %APPDATA%\Diktera och rörs inte.
    /// DIKTERA_UPPDATERING_URL pekar på en annan adress än GitHubs (för prov med en egen release).
    /// </summary>
    internal static class Uppdatering
    {
        public const string Adress = "https://api.github.com/repos/SiffraLabs/diktera/releases/latest";

        public static string KallAdress => Environment.GetEnvironmentVariable("DIKTERA_UPPDATERING_URL") ?? Adress;

        public static async Task<Release?> Hamta(string nuvarande, CancellationToken ct)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Diktera/" + nuvarande);
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            string json = await http.GetStringAsync(new Uri(KallAdress), ct);
            return Utgavor.Tolka(json);
        }

        /// <summary>
        /// Går det att uppdatera på plats? Bara när Diktera kör där installationsfilen lägger den
        /// (%LOCALAPPDATA%\Programs\Diktera); den som packat upp zip-filen någon annanstans får sidan i stället.
        /// </summary>
        public static bool Installerad
        {
            get
            {
                if (Environment.GetEnvironmentVariable("DIKTERA_UPPDATERING_URL") != null) return true;
                string mapp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Diktera");
                string exe = Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "";
                return string.Equals(Path.GetFullPath(exe).TrimEnd('\\'), Path.GetFullPath(mapp).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>
        /// Hämtar installationsfilen till %TEMP%\Diktera-uppdatering och kontrollerar den. framsteg får 0–1.
        /// Kastar om storleken eller kontrollsumman inte stämmer.
        /// </summary>
        public static async Task<string> HamtaFil(Release r, Action<double> framsteg, Action<string> logg, CancellationToken ct)
        {
            if (r.FilUrl == null) throw new InvalidOperationException("Releasen har ingen installationsfil");
            string mapp = Path.Combine(Path.GetTempPath(), "Diktera-uppdatering");
            Directory.CreateDirectory(mapp);
            string fil = Path.Combine(mapp, $"Diktera-Setup-{r.Version.ToString(3)}.exe");
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Diktera");
            using var svar = await http.GetAsync(new Uri(r.FilUrl), HttpCompletionOption.ResponseHeadersRead, ct);
            svar.EnsureSuccessStatusCode();
            long total = svar.Content.Headers.ContentLength ?? r.Storlek;
            using (var ut = File.Create(fil))
            using (var inn = await svar.Content.ReadAsStreamAsync(ct))
            using (var sha = SHA256.Create())
            {
                var buf = new byte[1 << 16];
                long har = 0;
                int n;
                while ((n = await inn.ReadAsync(buf, ct)) > 0)
                {
                    await ut.WriteAsync(buf.AsMemory(0, n), ct);
                    sha.TransformBlock(buf, 0, n, null, 0);
                    har += n;
                    if (total > 0) framsteg(Math.Min(1, (double)har / total));
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                string summa = Convert.ToHexString(sha.Hash ?? Array.Empty<byte>());
                string? fel = Utgavor.Kontrollera(r, har, summa);
                if (fel != null)
                {
                    ut.Close();
                    TaBort(fil, logg);
                    throw new InvalidDataException(fel);
                }
                logg($"[UPP] Hämtad {Path.GetFileName(fil)}, {har} byte, sha256 {summa}" + (r.Sha256 != null ? " (stämmer med GitHub)" : ""));
            }
            return fil;
        }

        private static void TaBort(string fil, Action<string> logg)
        {
            try { File.Delete(fil); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                logg($"[UPP] Den felaktiga filen {Path.GetFileName(fil)} gick inte att ta bort: {e.Message}");
            }
        }

        /// <summary>
        /// Kör installationsfilen tyst; den väntar på att Diktera stängt sig och startar Diktera igen när den är klar
        /// (/starta=1 i Diktera.iss).
        /// </summary>
        public static void Installera(string fil)
        {
            Process.Start(new ProcessStartInfo(fil, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /starta=1") { UseShellExecute = true });
        }
    }
}

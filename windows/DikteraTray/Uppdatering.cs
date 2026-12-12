using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DikteraTray
{
    /// <summary>
    /// Ny version från GitHub. Diktera ser efter själv 20 s efter start, var fjärde timme och när datorn vaknat
    /// (Program.KollaVersion). Med ett klick på Uppdatera frågas GitHub igen efter den senaste releasen (rutan kan ha
    /// visats för flera timmar sedan), installationsfilen hämtas ur den, storleken och kontrollsumman (sha256 som
    /// GitHub räknat fram) jämförs, och filen körs tyst. Diktera stänger sig själv, installationen väntar på det, byter
    /// filerna utan att visa något fönster och startar Diktera igen med --uppdaterad. Ordlistan och inställningarna
    /// ligger i %APPDATA%\Diktera och rörs inte.
    /// DIKTERA_UPPDATERING_URL pekar på en annan adress än GitHubs (för prov med en egen release).
    /// </summary>
    internal static class Uppdatering
    {
        public const string Adress = "https://api.github.com/repos/SiffraLabs/diktera/releases/latest";

        /// <summary>
        /// Det som finns på GitHub: versionen, sidan, installationsfilen (om releasen har en) och meningen om vad
        /// versionen gör (releasens text, ur NYHETER.md; null för releaser utan text).
        /// </summary>
        public sealed record Release(Version Version, string Sida, string? FilUrl, long Storlek, string? Sha256, string? Nytt = null);

        public static string KallAdress => Environment.GetEnvironmentVariable("DIKTERA_UPPDATERING_URL") ?? Adress;

        public static async Task<Release?> Hamta(string nuvarande, CancellationToken ct)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Diktera/" + nuvarande);
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            string json = await http.GetStringAsync(KallAdress, ct);
            return Tolka(json);
        }

        /// <summary>Läser GitHubs svar om senaste releasen. Installationsfilen heter Diktera-Setup-&lt;version&gt;.exe.</summary>
        public static Release? Tolka(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var rot = doc.RootElement;
            string tagg = rot.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tagg.TrimStart('v', 'V'), out var v)) return null;
            string sida = rot.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "";
            string? url = null, sha = null;
            long storlek = 0;
            if (rot.TryGetProperty("assets", out var filer) && filer.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in filer.EnumerateArray())
                {
                    string namn = f.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (!namn.StartsWith("Diktera-Setup-", StringComparison.OrdinalIgnoreCase) || !namn.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    url = f.TryGetProperty("browser_download_url", out var b) ? b.GetString() : null;
                    storlek = f.TryGetProperty("size", out var s) && s.TryGetInt64(out long sl) ? sl : 0;
                    string dig = f.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
                    if (dig.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = dig.Substring(7).ToLowerInvariant();
                    break;
                }
            }
            string? nytt = rot.TryGetProperty("body", out var bd) && bd.ValueKind == JsonValueKind.String ? Nyheter.UrRelease(bd.GetString()) : null;
            return new Release(v, sida, url, storlek, sha, nytt);
        }

        /// <summary>
        /// Vilken release som ska installeras vid klicket på Uppdatera: den som GitHub säger är senaste just nu (farsk),
        /// om den har en installationsfil och inte är äldre än den rutan visade (sparad); annars den sparade.
        /// </summary>
        public static Release Senaste(Release sparad, Release? farsk) =>
            farsk != null && farsk.FilUrl != null && farsk.Version >= sparad.Version ? farsk : sparad;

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
            using var svar = await http.GetAsync(r.FilUrl, HttpCompletionOption.ResponseHeadersRead, ct);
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
                string summa = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
                string? fel = r.Storlek > 0 && har != r.Storlek ? $"Fel storlek: {har} av {r.Storlek} byte"
                    : r.Sha256 != null && summa != r.Sha256 ? "Kontrollsumman stämmer inte" : null;
                if (fel != null)
                {
                    ut.Close();
                    try { File.Delete(fil); } catch { }
                    throw new InvalidDataException(fel);
                }
                logg($"[UPP] Hämtad {Path.GetFileName(fil)}, {har} byte, sha256 {summa}" + (r.Sha256 != null ? " (stämmer med GitHub)" : ""));
            }
            return fil;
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

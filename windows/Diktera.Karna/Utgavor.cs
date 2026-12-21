using System;
using System.Globalization;
using System.Text.Json;

namespace Diktera.Karna
{
    /// <summary>
    /// Det som finns på GitHub: versionen, sidan, installationsfilen (om releasen har en) och meningen om vad
    /// versionen gör (releasens text, ur NYHETER.md; null för releaser utan text).
    /// </summary>
    internal sealed record Release(Version Version, string Sida, string? FilUrl, long Storlek, string? Sha256, string? Nytt = null);

    /// <summary>
    /// Besluten om en ny version: vad GitHubs svar säger, om det är nyare än den som körs, om rutan ska fråga nu och om
    /// den hämtade installationsfilen är den GitHub beskrev. Hämtningen och installationen ligger i appen (Uppdatering).
    /// </summary>
    internal static class Utgavor
    {
        /// <summary>Efter Senare frågar rutan om samma version tidigast så här mycket senare.</summary>
        public static readonly TimeSpan FragaIgenEfter = TimeSpan.FromHours(20);

        /// <summary>
        /// Läser GitHubs svar om senaste releasen
        /// (https://docs.github.com/rest/releases/releases#get-the-latest-release). Installationsfilen heter
        /// Diktera-Setup-&lt;version&gt;.exe. Null, och en rad i loggen, när svaret inte har en läsbar version.
        /// </summary>
        public static Release? Tolka(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var rot = doc.RootElement;
            string tagg = rot.ValueKind == JsonValueKind.Object ? Text(rot, "tag_name") ?? "" : "";
            if (!Version.TryParse(tagg.TrimStart('v', 'V'), out var v))
            {
                Logg.Upprepat("GitHubs svar om senaste versionen", "ingen läsbar version (tag_name \"" + tagg + "\")");
                return null;
            }
            string? url = null, sha = null;
            long storlek = 0;
            if (rot.TryGetProperty("assets", out var filer) && filer.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in filer.EnumerateArray())
                {
                    if (f.ValueKind != JsonValueKind.Object) continue;
                    string namn = Text(f, "name") ?? "";
                    if (!namn.StartsWith("Diktera-Setup-", StringComparison.OrdinalIgnoreCase) || !namn.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    url = Text(f, "browser_download_url");
                    storlek = f.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out long sl) ? sl : 0;
                    string dig = Text(f, "digest") ?? "";
                    if (dig.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = dig[7..].ToUpperInvariant();
                    break;
                }
            }
            return new Release(v, Text(rot, "html_url") ?? "", url, storlek, sha, Nyheter.UrRelease(Text(rot, "body")));
        }

        private static string? Text(JsonElement e, string namn) =>
            e.TryGetProperty(namn, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        /// <summary>Är releasen nyare än versionen som körs? Nej när någon av dem inte går att läsa.</summary>
        public static bool ArNyare(string nuvarande, Release? r) =>
            r != null && Version.TryParse(nuvarande, out var nu) && r.Version > nu;

        /// <summary>
        /// Vilken release som ska installeras vid klicket på Uppdatera: den som GitHub säger är senaste just nu (farsk),
        /// om den har en installationsfil och inte är äldre än den rutan visade (sparad); annars den sparade.
        /// </summary>
        public static Release Valj(Release sparad, Release? farsk)
        {
            ArgumentNullException.ThrowIfNull(sparad);
            return farsk != null && farsk.FilUrl != null && farsk.Version >= sparad.Version ? farsk : sparad;
        }

        /// <summary>Har man sagt Senare till just den här versionen för mindre än <see cref="FragaIgenEfter"/> sedan?</summary>
        public static bool SagtSenare(string ny, string senareVersion, DateTime senareTid, DateTime nu) =>
            senareVersion == ny && nu - senareTid < FragaIgenEfter;

        /// <summary>
        /// Stämmer den hämtade filen med releasen? Null när den gör det, annars vad som inte stämmer. Storleken prövas när
        /// GitHub angett den, och kontrollsumman (sha256 i hex, stora eller små bokstäver) när GitHub räknat fram den.
        /// </summary>
        public static string? Kontrollera(Release r, long har, string sha256)
        {
            ArgumentNullException.ThrowIfNull(r);
            if (r.Storlek > 0 && har != r.Storlek)
                return string.Create(CultureInfo.InvariantCulture, $"Fel storlek: {har} av {r.Storlek} byte");
            if (r.Sha256 != null && !string.Equals(sha256, r.Sha256, StringComparison.OrdinalIgnoreCase))
                return "Kontrollsumman stämmer inte";
            return null;
        }
    }
}

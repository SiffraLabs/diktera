using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Diktera.Karna
{
    /// <summary>En version och meningen om vad den gör.</summary>
    internal sealed record Nyhet(string Version, string Text);

    /// <summary>
    /// Vad varje version gör, ur NYHETER.md i förrådets rot (inbyggd i appen). Samma mening blir releasens text på
    /// GitHub (.github/nyheter.py i bygget), och rutan om en ny version läser den ur releasen.
    /// </summary>
    internal static partial class Nyheter
    {
        /// <summary>Så många versioner visas under Om Diktera.</summary>
        public const int Antal = 3;

        /// <summary>
        /// Versionerna i en NYHETER.md, nyaste först. Saknas filen (resursen kom inte med i bygget) blir listan tom,
        /// och loggen säger det.
        /// </summary>
        public static List<Nyhet> Las(Stream? fil)
        {
            if (fil == null)
            {
                Logg.Upprepat("NYHETER.md", "finns inte i appen");
                return new List<Nyhet>();
            }
            using var r = new StreamReader(fil);
            return Tolka(r.ReadToEnd());
        }

        /// <summary>NYHETER.md: en rubrik "## &lt;version&gt;" per version och meningen under den.</summary>
        public static List<Nyhet> Tolka(string md)
        {
            ArgumentNullException.ThrowIfNull(md);
            var ut = new List<Nyhet>();
            string? version = null;
            var rader = new List<string>();
            void Klar()
            {
                if (version != null && rader.Count > 0) ut.Add(new Nyhet(version, string.Join(' ', rader)));
                rader.Clear();
            }
            foreach (string rad in md.Replace("\r", "", StringComparison.Ordinal).Split('\n'))
            {
                var m = Rubrik().Match(rad);
                if (m.Success) { Klar(); version = m.Groups[1].Value; }
                else if (version != null && rad.Trim().Length > 0) rader.Add(rad.Trim());
            }
            Klar();
            return ut;
        }

        /// <summary>
        /// Releasens text från GitHub som en mening för rutan: rubriker och GitHubs egna rader (som länken till
        /// jämförelsen) tas bort. Null när releasen inte har någon text (versioner före 0.6.7).
        /// </summary>
        public static string? UrRelease(string? body)
        {
            if (string.IsNullOrWhiteSpace(body)) return null;
            var rader = new List<string>();
            foreach (string rad in body.Replace("\r", "", StringComparison.Ordinal).Split('\n'))
            {
                string t = rad.Trim();
                if (t.Length == 0 || t.StartsWith('#') || t.StartsWith("**", StringComparison.Ordinal) || t.Contains("://", StringComparison.Ordinal)) continue;
                rader.Add(t.TrimStart('-', '*', ' '));
            }
            string text = string.Join(' ', rader).Trim();
            if (text.Length == 0) return null;
            return text.Length > 200 ? string.Concat(text.AsSpan(0, 199).TrimEnd(), "…") : text;
        }

        [GeneratedRegex(@"^##\s+[vV]?(\S+)")]
        private static partial Regex Rubrik();
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace DikteraTray
{
    /// <summary>En version och meningen om vad den gör.</summary>
    internal sealed record Nyhet(string Version, string Text);

    /// <summary>
    /// Vad varje version gör, ur NYHETER.md i förrådets rot (inbyggd i appen). Samma mening blir releasens text på
    /// GitHub (.github/nyheter.py i bygget), och rutan om en ny version läser den ur releasen. Ren logik utan Windows.
    /// </summary>
    internal static class Nyheter
    {
        public const int Antal = 3; // så många visas under Om Diktera

        private static List<Nyhet>? _inbyggda;

        /// <summary>Versionerna i den här byggda appen, nyaste först.</summary>
        public static List<Nyhet> Inbyggda
        {
            get
            {
                if (_inbyggda != null) return _inbyggda;
                try
                {
                    using var s = typeof(Nyheter).Assembly.GetManifestResourceStream("NYHETER.md");
                    using var r = new StreamReader(s!);
                    _inbyggda = Tolka(r.ReadToEnd());
                }
                catch { _inbyggda = new List<Nyhet>(); }
                return _inbyggda;
            }
        }

        /// <summary>NYHETER.md: en rubrik "## &lt;version&gt;" per version och meningen under den.</summary>
        public static List<Nyhet> Tolka(string md)
        {
            var ut = new List<Nyhet>();
            string? version = null;
            var rader = new List<string>();
            void Klar()
            {
                if (version != null && rader.Count > 0) ut.Add(new Nyhet(version, string.Join(" ", rader)));
                rader.Clear();
            }
            foreach (string rad in md.Replace("\r", "").Split('\n'))
            {
                var m = Regex.Match(rad, @"^##\s+[vV]?(\S+)");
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
            foreach (string rad in body.Replace("\r", "").Split('\n'))
            {
                string t = rad.Trim();
                if (t.Length == 0 || t.StartsWith("#") || t.StartsWith("**") || t.Contains("://")) continue;
                rader.Add(t.TrimStart('-', '*', ' '));
            }
            string text = string.Join(" ", rader).Trim();
            if (text.Length == 0) return null;
            return text.Length > 200 ? text.Substring(0, 199).TrimEnd() + "…" : text;
        }
    }
}

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Diktera.Karna.Tests
{
    [TestClass]
    internal sealed class UtgavorTests
    {
        private const string Svaret = """
            {
              "tag_name": "v0.6.8",
              "html_url": "https://github.com/SiffraLabs/diktera/releases/tag/v0.6.8",
              "body": "Diktera säger till när något går fel.\n\n**Full Changelog**: https://github.com/SiffraLabs/diktera/compare/v0.6.7...v0.6.8",
              "assets": [
                { "name": "Diktera-Windows-x64-Portable.zip", "browser_download_url": "https://example.com/zip", "size": 5 },
                { "name": "Diktera-Setup-0.6.8.exe", "browser_download_url": "https://example.com/setup.exe", "size": 123456,
                  "digest": "sha256:ABCDEF0123" }
              ]
            }
            """;

        private static Release R(string version, string? fil = "https://example.com/setup.exe", long storlek = 0, string? sha = null) =>
            new Release(Version.Parse(version), "", fil, storlek, sha);

        [TestMethod]
        public void LaserVersionSidaInstallationsfilOchVadSomArNytt()
        {
            var r = Utgavor.Tolka(Svaret);
            Assert.IsNotNull(r);
            Assert.AreEqual(new Version(0, 6, 8), r.Version);
            Assert.AreEqual("https://github.com/SiffraLabs/diktera/releases/tag/v0.6.8", r.Sida);
            Assert.AreEqual("https://example.com/setup.exe", r.FilUrl);
            Assert.AreEqual(123456, r.Storlek);
            Assert.AreEqual("ABCDEF0123", r.Sha256);
            Assert.AreEqual("Diktera säger till när något går fel.", r.Nytt);
        }

        [TestMethod]
        public void ReleaseUtanInstallationsfil()
        {
            var r = Utgavor.Tolka("""{"tag_name": "0.7.0", "assets": "inte en lista"}""");
            Assert.IsNotNull(r);
            Assert.IsNull(r.FilUrl);
            Assert.IsNull(r.Sha256);
            Assert.IsNull(r.Nytt);
            Assert.AreEqual("", r.Sida);
        }

        [TestMethod]
        public void SvarUtanLasbarVersionGerNullOchEnRad()
        {
            using var logg = new Loggen();
            Assert.IsNull(Utgavor.Tolka("""{"tag_name": "nightly"}"""));
            Assert.IsNull(Utgavor.Tolka("""{"message": "API rate limit exceeded"}"""));
            Assert.IsNull(Utgavor.Tolka("[]"));
            Assert.HasCount(3, logg.Rader);
            Assert.Contains("nightly", logg.Rader[0]);
        }

        [TestMethod]
        public void NyareBaraNarBadaGarAttLasa()
        {
            Assert.IsTrue(Utgavor.ArNyare("0.6.7", R("0.6.8")));
            Assert.IsTrue(Utgavor.ArNyare("0.6.7", R("0.10.0")));
            Assert.IsFalse(Utgavor.ArNyare("0.6.7", R("0.6.7")));
            Assert.IsFalse(Utgavor.ArNyare("0.6.8", R("0.6.7")));
            Assert.IsFalse(Utgavor.ArNyare("okänd", R("9.9.9")));
            Assert.IsFalse(Utgavor.ArNyare("0.6.7", null));
        }

        [TestMethod]
        public void UppdateraValjerDenFarskaBaraOmDenDuger()
        {
            var sparad = R("0.6.8");
            Assert.AreSame(sparad, Utgavor.Valj(sparad, null));
            Assert.AreSame(sparad, Utgavor.Valj(sparad, R("0.6.9", fil: null)));
            Assert.AreSame(sparad, Utgavor.Valj(sparad, R("0.6.7")));
            var farsk = R("0.6.9");
            Assert.AreSame(farsk, Utgavor.Valj(sparad, farsk));
        }

        [TestMethod]
        public void SenareGallerSammaVersionITjugoTimmar()
        {
            var da = new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc);
            Assert.IsTrue(Utgavor.SagtSenare("0.6.8", "0.6.8", da, da.AddHours(19)));
            Assert.IsFalse(Utgavor.SagtSenare("0.6.8", "0.6.8", da, da.Add(Utgavor.FragaIgenEfter)));
            Assert.IsFalse(Utgavor.SagtSenare("0.6.9", "0.6.8", da, da.AddMinutes(1)));
            Assert.IsFalse(Utgavor.SagtSenare("0.6.8", "", default, da));
        }

        [TestMethod]
        public void HamtadFilProvasMotStorlekOchKontrollsumma()
        {
            var r = R("0.6.8", storlek: 10, sha: "ABCDEF");
            Assert.IsNull(Utgavor.Kontrollera(r, 10, "abcdef"));
            Assert.AreEqual("Fel storlek: 9 av 10 byte", Utgavor.Kontrollera(r, 9, "abcdef"));
            Assert.AreEqual("Kontrollsumman stämmer inte", Utgavor.Kontrollera(r, 10, "abcdee"));
            Assert.IsNull(Utgavor.Kontrollera(R("0.6.8"), 77, "vad som helst"), "utan storlek och summa från GitHub finns inget att jämföra");
        }

        [TestMethod]
        public void SvaretFranGithubsExempelGarAttLasa()
        {
            var r = Utgavor.Tolka(Svaret);
            Assert.IsNotNull(r);
            Assert.IsTrue(new[] { r.Sida, r.FilUrl }.All(u => u != null && u.StartsWith("https://", StringComparison.Ordinal)));
        }
    }
}

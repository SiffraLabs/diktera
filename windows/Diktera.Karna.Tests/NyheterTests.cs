using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Diktera.Karna.Tests
{
    [TestClass]
    internal sealed class NyheterTests
    {
        [TestMethod]
        public void TolkarEnRubrikPerVersionOchRadernaUnder()
        {
            var lista = Nyheter.Tolka("# Nyheter\r\n\r\n## v0.6.8\r\nFörsta raden\r\nandra raden.\r\n\r\n## 0.6.7\r\nSök efter ny version.\r\n## 0.6.6\r\n");
            Assert.HasCount(2, lista);
            Assert.AreEqual(new Nyhet("0.6.8", "Första raden andra raden."), lista[0]);
            Assert.AreEqual(new Nyhet("0.6.7", "Sök efter ny version."), lista[1]);
        }

        [TestMethod]
        public void ReleasensTextUtanRubrikerOchLankar()
        {
            string body = "## Vad är nytt\n\n- Diktera säger till när något går fel.\n\n**Full Changelog**: https://github.com/x/y/compare/a...b\n";
            Assert.AreEqual("Diktera säger till när något går fel.", Nyheter.UrRelease(body));
            Assert.IsNull(Nyheter.UrRelease("  \n"));
            Assert.IsNull(Nyheter.UrRelease("## Bara en rubrik"));
            Assert.IsNull(Nyheter.UrRelease(null));
        }

        [TestMethod]
        public void LangReleasetextKortasMedEllips()
        {
            string text = Nyheter.UrRelease(new string('a', 300)) ?? "";
            Assert.AreEqual(200, text.Length);
            Assert.EndsWith("…", text);
        }

        [TestMethod]
        public void SaknadFilGerTomListaOchEnRad()
        {
            using var logg = new Loggen();
            Assert.IsEmpty(Nyheter.Las(null));
            Assert.AreEqual("[FEL] NYHETER.md: finns inte i appen", logg.Rader.Single());
        }

        [TestMethod]
        public void ForradetsNyheterBorjarMedAppensVersion()
        {
            string rot = Forradet.Rot();
            using var fil = File.OpenRead(Path.Combine(rot, "NYHETER.md"));
            var lista = Nyheter.Las(fil);
            string projekt = File.ReadAllText(Path.Combine(rot, "windows", "DikteraTray", "DikteraTray.csproj"));
            string version = Regex.Match(projekt, "<Version>([^<]+)</Version>").Groups[1].Value;
            Assert.IsGreaterThanOrEqualTo(Nyheter.Antal, lista.Count);
            Assert.AreEqual(version, lista[0].Version, "NYHETER.md ska börja med versionen i DikteraTray.csproj");
            Assert.IsTrue(lista.All(n => n.Text.Length is > 0 and <= 110), "varje mening ska rymmas på två rader (som i .github/nyheter.py)");
        }

        [TestMethod]
        public void VersionenArDensammaIAppenMotornOchInstallationen()
        {
            string rot = Forradet.Rot();
            string Ur(string fil, string monster) => Regex.Match(File.ReadAllText(Path.Combine(rot, fil)), monster, RegexOptions.Multiline).Groups[1].Value;
            string appen = Ur(Path.Combine("windows", "DikteraTray", "DikteraTray.csproj"), "<Version>([^<]+)</Version>");
            Assert.AreEqual(appen, Ur("pyproject.toml", "^version = \"([^\"]+)\""), "pyproject.toml");
            Assert.AreEqual(appen, Ur(Path.Combine("windows", "installer", "Diktera.iss"), "^#define MyAppVersion \"([^\"]+)\""), "Diktera.iss");
            Assert.AreEqual(appen, Ur(Path.Combine("src", "diktera", "__init__.py"), "^__version__ = \"([^\"]+)\""), "__init__.py");
        }
    }
}

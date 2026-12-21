using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Diktera.Karna.Tests
{
    [TestClass]
    internal sealed class OrdlistaTests
    {
        [TestMethod]
        public void SaknadFilGerTomLista()
        {
            using var mapp = new Mapp();
            var ol = new Ordlista(mapp.Fil("replacements.json"));
            Assert.IsTrue(ol.Ladda());
            Assert.IsEmpty(ol.Ord);
        }

        [TestMethod]
        public void LaserFilensOrdningOchHopparOverAnnatAnText()
        {
            using var mapp = new Mapp();
            string fil = mapp.Fil("replacements.json");
            File.WriteAllText(fil, "{\"SAAS\": \"SaaS\", \"tal\": 3, \"Siffra Labs\": \"SiffraLabs\"}", Encoding.UTF8);
            var ol = new Ordlista(fil);
            CollectionAssert.AreEqual(new[] { ("SAAS", "SaaS"), ("Siffra Labs", "SiffraLabs") }, ol.Ord);
        }

        [TestMethod]
        public void TrasigFilGerFalseOchEnRadILoggen()
        {
            using var mapp = new Mapp();
            using var logg = new Loggen();
            string fil = mapp.Fil("replacements.json");
            File.WriteAllText(fil, "{\"SAAS\": ", Encoding.UTF8);
            var ol = new Ordlista(fil);
            Assert.IsFalse(ol.Ladda());
            Assert.IsEmpty(ol.Ord);
            Assert.StartsWith("[FEL] Ordlistan gick inte att läsa: Json", logg.Rader[0]);
        }

        [TestMethod]
        public void FilMedEnListaIStalletForOrdGerFalse()
        {
            using var mapp = new Mapp();
            using var logg = new Loggen();
            string fil = mapp.Fil("replacements.json");
            File.WriteAllText(fil, "[1, 2]", Encoding.UTF8);
            Assert.IsFalse(new Ordlista(fil).Ladda());
            Assert.Contains("är inte ett JSON-objekt", logg.Rader[0]);
        }

        [TestMethod]
        public void NyttOrdHamnarOverstOchAndratStarKvar()
        {
            using var mapp = new Mapp();
            var ol = new Ordlista(mapp.Fil("replacements.json"));
            ol.Satt("ett", "1", 0);
            ol.Satt("två", "2", 0);
            ol.Satt("ETT", "ett!", -1);
            CollectionAssert.AreEqual(new[] { ("två", "2"), ("ETT", "ett!") }, ol.Ord);
            ol.Satt("ett", "1", 0);
            Assert.AreEqual(0, ol.Plats("Ett"));
            ol.Satt("tre", "3", 99);
            Assert.AreEqual(2, ol.Plats("tre"));
            ol.TaBort("två");
            Assert.IsFalse(ol.Finns("två"));
            ol.TaBort("finns inte");
            Assert.HasCount(2, ol.Ord);
        }

        [TestMethod]
        public void SparadListaLasesTillbakaMedÅÄÖ()
        {
            using var mapp = new Mapp();
            string fil = mapp.Fil("replacements.json");
            var ol = new Ordlista(fil);
            ol.Satt("göteborg", "Göteborg", 0);
            ol.Satt("\"citat\"", "”citat”", 0);
            Assert.IsTrue(ol.Spara());
            Assert.IsFalse(File.Exists(fil + ".ny"));
            Assert.Contains("Göteborg", File.ReadAllText(fil, Encoding.UTF8));
            CollectionAssert.AreEqual(ol.Ord.ToList(), new Ordlista(fil).Ord.ToList());
        }

        [TestMethod]
        public void SparaIEnMappSomInteFinnsGerFalseOchEnRad()
        {
            using var mapp = new Mapp();
            using var logg = new Loggen();
            var ol = new Ordlista(Path.Combine(mapp.Vag, "saknas", "replacements.json"));
            ol.Satt("a", "b", 0);
            Assert.IsFalse(ol.Spara());
            Assert.StartsWith("[FEL] Ordlistan gick inte att spara: DirectoryNotFoundException", logg.Rader[0]);
        }
    }
}

using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Diktera.Karna.Tests
{
    [TestClass]
    internal sealed class InstallningarTests
    {
        private static readonly DateTime Idag = new DateTime(2026, 12, 21, 9, 30, 0, DateTimeKind.Local);

        [TestMethod]
        public void UtanFilGallerForvalen()
        {
            using var mapp = new Mapp();
            var c = Installningar.Las(mapp.Fil("config.json"));
            Assert.AreEqual(TriggerMode.Mouse5, c.Knapp);
            Assert.AreEqual("ws://127.0.0.1:8765", c.ServerUrl);
            Assert.IsTrue(c.VisaBaren);
        }

        [TestMethod]
        public void SparadeInstallningarLasesTillbaka()
        {
            using var mapp = new Mapp();
            string fil = mapp.Fil("config.json");
            var c = new AppConfig { Trigger = "F9", MicName = "Headset (Jabra)", VisaBaren = false, SenareVersion = "0.6.8" };
            Assert.IsTrue(Installningar.Spara(c, fil));
            var l = Installningar.Las(fil);
            Assert.AreEqual(TriggerMode.F9, l.Knapp);
            Assert.AreEqual("Headset (Jabra)", l.MicName);
            Assert.IsFalse(l.VisaBaren);
            Assert.AreEqual("0.6.8", l.SenareVersion);
        }

        [TestMethod]
        public void FilFranTidigareVersionerGarAttLasa()
        {
            using var mapp = new Mapp();
            string fil = mapp.Fil("config.json");
            File.WriteAllText(fil, "{\r\n  \"Trigger\": \"RightCtrl\",\r\n  \"MicName\": \"\",\r\n  \"ServerUrl\": \"ws://127.0.0.1:8765\"\r\n}", Encoding.UTF8);
            var c = Installningar.Las(fil);
            Assert.AreEqual(TriggerMode.RightCtrl, c.Knapp);
            Assert.IsTrue(c.VisaBaren);
        }

        [TestMethod]
        public void TrasigFilGerForvalenOchEnRad()
        {
            using var mapp = new Mapp();
            using var logg = new Loggen();
            string fil = mapp.Fil("config.json");
            File.WriteAllText(fil, "{\"Trigger\": ", Encoding.UTF8);
            Assert.AreEqual(TriggerMode.Mouse5, Installningar.Las(fil).Knapp);
            File.WriteAllText(fil, "null", Encoding.UTF8);
            Assert.IsTrue(Installningar.Las(fil).VisaBaren);
            Assert.HasCount(2, logg.Rader);
            Assert.StartsWith("[FEL] Inställningarna gick inte att läsa, förvalen används: JsonException", logg.Rader[0]);
        }

        [TestMethod]
        public void SparaIEnMappSomInteFinnsGerFalse()
        {
            using var mapp = new Mapp();
            using var logg = new Loggen();
            Assert.IsFalse(Installningar.Spara(new AppConfig(), Path.Combine(mapp.Vag, "saknas", "config.json")));
            Assert.HasCount(1, logg.Rader);
        }

        [TestMethod]
        public void OkandKnappGerMouse5()
        {
            Assert.AreEqual(TriggerMode.Mouse4, new AppConfig { Trigger = "mouse4" }.Knapp);
            Assert.AreEqual(TriggerMode.Mouse5, new AppConfig { Trigger = "Mittenknappen" }.Knapp);
            Assert.AreEqual(TriggerMode.Mouse5, new AppConfig { Trigger = "17" }.Knapp);
        }

        [TestMethod]
        public void OrdenRaknasPerDag()
        {
            var c = new AppConfig();
            c.RaknaOrd("Hej  på\ndig ", Idag);
            c.RaknaOrd("   ", Idag);
            Assert.AreEqual(3, c.OrdIDagen(Idag));
            Assert.AreEqual(0, c.OrdIDagen(Idag.AddDays(1)));
            c.RaknaOrd("ny dag", Idag.AddDays(1));
            Assert.AreEqual(2, c.OrdIDagen(Idag.AddDays(1)));
            Assert.AreEqual("2026-12-22", c.OrdDatum);
        }

        [TestMethod]
        public void AntalOrd()
        {
            Assert.AreEqual(0, Installningar.AntalOrd(null));
            Assert.AreEqual(0, Installningar.AntalOrd(""));
            Assert.AreEqual(4, Installningar.AntalOrd(" Det här\tär text.\n"));
        }
    }
}

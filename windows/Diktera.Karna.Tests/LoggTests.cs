using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Diktera.Karna.Tests
{
    [TestClass]
    internal sealed class LoggTests
    {
        [TestMethod]
        public void SammaFelSkrivsForstaGangernaOchSedanGlest()
        {
            using var logg = new Loggen();
            for (int i = 0; i < Logg.SedanVar; i++) Logg.Upprepat("waveInAddBuffer", "svarade 5");
            Assert.HasCount(Logg.ForstaGangerna + 1, logg.Rader);
            Assert.AreEqual("[FEL] waveInAddBuffer: svarade 5", logg.Rader[0]);
            Assert.AreEqual("[FEL] waveInAddBuffer: svarade 5 (1000 gånger)", logg.Rader[^1]);
        }

        [TestMethod]
        public void OlikaFelRaknasVarForSig()
        {
            using var logg = new Loggen();
            for (int i = 0; i < 5; i++) { Logg.Upprepat("a", "x"); Logg.Upprepat("b", "y"); }
            Assert.HasCount(2 * Logg.ForstaGangerna, logg.Rader);
        }

        [TestMethod]
        public void FelSagerVilkenSortOchVarfor()
        {
            using var logg = new Loggen();
            Logg.Fel("Ordlistan gick inte att spara", new IOException("disken är full"));
            Assert.AreEqual("[FEL] Ordlistan gick inte att spara: IOException: disken är full", logg.Rader[0]);
        }

        [TestMethod]
        public void UtanSkrivareForsvinnerRadernaUtanFel()
        {
            Logg.Koppla(null);
            Logg.Skriv("ingen lyssnar");
            Logg.Fel("ingen lyssnar", new InvalidOperationException("x"));
            Logg.Nollstall();
        }
    }
}

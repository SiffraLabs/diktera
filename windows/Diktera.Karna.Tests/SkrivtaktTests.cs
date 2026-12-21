using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Diktera.Karna.Tests
{
    [TestClass]
    internal sealed class SkrivtaktTests
    {
        private static string Kor(Skrivtakt t, double sekunder, double dt = Skrivtakt.Tick)
        {
            var ut = new StringBuilder();
            for (double s = 0; s < sekunder - 1e-9; s += dt) ut.Append(t.Steg(dt));
            return ut.ToString();
        }

        [TestMethod]
        public void TomKoGerIngetOchSamlarIngenBudget()
        {
            var t = new Skrivtakt();
            Assert.AreEqual("", Kor(t, 5));
            t.Lagg("ab");
            Assert.AreEqual("", t.Steg(Skrivtakt.Tick), "budgeten från tomgången får inte skriva allt på en gång");
        }

        [TestMethod]
        public void KonSkrivsITaktOchHinnerAlltidIkapp()
        {
            var t = new Skrivtakt();
            string text = "Det här är en mening som motorn bekräftade på en gång.";
            t.Lagg(text);
            string forsta = Kor(t, 0.1);
            Assert.IsGreaterThan(0, forsta.Length);
            Assert.IsLessThan(text.Length, forsta.Length, "texten ska inte komma i ett ryck");
            string resten = Kor(t, 2);
            Assert.AreEqual(text, forsta + resten);
            Assert.IsTrue(t.Tom);
        }

        [TestMethod]
        public void EfterSlapptArRestenSkrivenInomTomS()
        {
            var t = new Skrivtakt();
            t.Lagg(new string('a', 400));
            t.Slapp();
            Kor(t, Skrivtakt.TomS + 2 * Skrivtakt.Tick);
            Assert.IsTrue(t.Tom);
        }

        [TestMethod]
        public void EttTeckenITvaDelarDelasAldrig()
        {
            var t = new Skrivtakt();
            t.Lagg("a😀b");
            var ut = new StringBuilder();
            while (!t.Tom)
            {
                string bit = t.Steg(0.25);
                if (bit.Length > 0) Assert.IsFalse(char.IsHighSurrogate(bit[^1]), "biten slutar mitt i ett tecken: " + bit);
                ut.Append(bit);
            }
            Assert.AreEqual("a😀b", ut.ToString());
        }

        [TestMethod]
        public void AlltTommerKonOchTryckBorjarOm()
        {
            var t = new Skrivtakt();
            t.Lagg("hej");
            Assert.AreEqual(3, t.Langd);
            Assert.AreEqual("hej", t.Allt());
            Assert.IsTrue(t.Tom);
            t.Slapp();
            t.Tryck();
            t.Lagg("x");
            Assert.AreEqual("", t.Steg(Skrivtakt.Tick), "efter ett nytt tryck gäller grundtakten igen");
        }
    }
}

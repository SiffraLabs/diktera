using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Diktera.Karna.Tests
{
    [TestClass]
    internal sealed class SenasteTests
    {
        private static readonly DateTime Nar = new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Local);

        [TestMethod]
        public void DelarnaBlirEnDikteringNarMotornArKlar()
        {
            var s = new Senaste();
            s.Lagg("Hej ");
            s.Lagg("");
            s.Lagg("världen.");
            Assert.IsEmpty(s.Lista());
            s.Klar(Nar);
            Assert.AreEqual(new Diktering("Hej världen.", Nar), s.Lista().Single());
        }

        [TestMethod]
        public void TystInspelningBlirIngenDiktering()
        {
            var s = new Senaste();
            s.Lagg("  \n");
            s.Klar(Nar);
            s.Klar(Nar);
            Assert.IsEmpty(s.Lista());
        }

        [TestMethod]
        public void NyastForstOchHogstAntal()
        {
            var s = new Senaste();
            for (int i = 1; i <= Senaste.Antal + 2; i++)
            {
                s.Lagg("nr " + i);
                s.Klar(Nar.AddMinutes(i));
            }
            var lista = s.Lista();
            Assert.HasCount(Senaste.Antal, lista);
            Assert.AreEqual("nr 7", lista[0].Text);
            Assert.AreEqual("nr 3", lista[^1].Text);
        }

        [TestMethod]
        public void RadenArEnRadOchHogst80Tecken()
        {
            Assert.AreEqual("Första raden andra", new Diktering("Första  raden\r\n\tandra ", Nar).Rad);
            Assert.AreEqual(80, new Diktering(new string('x', 120), Nar).Rad.Length);
        }
    }
}

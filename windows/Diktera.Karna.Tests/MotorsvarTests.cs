using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Diktera.Karna.Tests
{
    [TestClass]
    internal sealed class MotorsvarTests
    {
        [TestMethod]
        public void TextKlarOchRedo()
        {
            Assert.AreEqual(new Motorsvar(Motorsvarstyp.Text, "Hej världen "), Motorsvar.Tolka("""{"type": "commit", "text": "Hej världen "}"""));
            Assert.AreEqual(new Motorsvar(Motorsvarstyp.Klar), Motorsvar.Tolka("""{"type": "done"}"""));
            Assert.AreEqual(new Motorsvar(Motorsvarstyp.Redo, "pianissimo-sv"), Motorsvar.Tolka("""{"type": "ready", "model": "pianissimo-sv"}"""));
        }

        [TestMethod]
        public void TextSomInteArTextBlirTom()
        {
            Assert.AreEqual(new Motorsvar(Motorsvarstyp.Text, ""), Motorsvar.Tolka("""{"type": "commit", "text": 42}"""));
            Assert.AreEqual(new Motorsvar(Motorsvarstyp.Redo, ""), Motorsvar.Tolka("""{"type": "ready"}"""));
        }

        [TestMethod]
        public void NyaTyperHoppasOverUtanRad()
        {
            using var logg = new Loggen();
            Assert.IsNull(Motorsvar.Tolka("""{"type": "level", "db": -30}"""));
            Assert.IsEmpty(logg.Rader);
        }

        [TestMethod]
        public void OlasbartMeddelandeGerNullOchEnRad()
        {
            using var logg = new Loggen();
            Assert.IsNull(Motorsvar.Tolka("{\"type\": \"com"));
            Assert.IsNull(Motorsvar.Tolka("""{"text": "utan typ"}"""));
            Assert.IsNull(Motorsvar.Tolka("""["commit"]"""));
            Assert.IsNull(Motorsvar.Tolka("""{"type": 1}"""));
            Assert.HasCount(4, logg.Rader);
            Assert.StartsWith("[FEL] Motorns meddelande gick inte att läsa: Json", logg.Rader[0]);
        }
    }
}

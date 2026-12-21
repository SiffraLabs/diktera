using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Diktera.Karna.Tests
{
    [TestClass]
    internal sealed class SvarTests
    {
        private static readonly string[] Vantat =
        {
            "[FEL] waveInStart: svarade 4",
            "[FEL] DwmSetWindowAttribute: svarade 0x80070005",
            "[FEL] ReleaseDC: gick inte, felkod 1400",
            "[FEL] GetRawInputData: gav -1 i stället för 24",
            "[FEL] AddFontMemResourceEx: gick inte",
        };

        [TestMethod]
        public void LyckatSvarGerTrueOchIngenRad()
        {
            using var logg = new Loggen();
            Assert.IsTrue(Svar.Mm(0, "waveInStart"));
            Assert.IsTrue(Svar.Hr(0, "DwmExtendFrameIntoClientArea"));
            Assert.IsTrue(Svar.Hr(1, "S_FALSE räknas som lyckat"));
            Assert.IsTrue(Svar.InteNoll(42, "GetWindowThreadProcessId", 0));
            Assert.IsTrue(Svar.Antal(24, 24, "GetRawInputData"));
            Assert.IsEmpty(logg.Rader);
        }

        [TestMethod]
        public void NollArEttSvarNarFelkodenArNoll()
        {
            using var logg = new Loggen();
            Assert.IsTrue(Svar.NollKanVaraSvar(0, "SetWindowLong", 0));
            Assert.IsTrue(Svar.NollKanVaraSvar(0x20, "SetWindowLong", 0));
            Assert.IsEmpty(logg.Rader);
            Assert.IsFalse(Svar.NollKanVaraSvar(0, "SetWindowLong", 1400));
            Assert.AreEqual("[FEL] SetWindowLong: gick inte, felkod 1400", logg.Rader[0]);
        }

        [TestMethod]
        public void MisslyckatSvarGerFalseOchSagerAnropOchKod()
        {
            using var logg = new Loggen();
            Assert.IsFalse(Svar.Mm(4, "waveInStart"));
            Assert.IsFalse(Svar.Hr(unchecked((int)0x80070005), "DwmSetWindowAttribute"));
            Assert.IsFalse(Svar.InteNoll(0, "ReleaseDC", 1400));
            Assert.IsFalse(Svar.Antal(-1, 24, "GetRawInputData"));
            Assert.IsFalse(Svar.InteNoll(0, "AddFontMemResourceEx"));
            CollectionAssert.AreEqual(Vantat, logg.Rader);
        }
    }
}

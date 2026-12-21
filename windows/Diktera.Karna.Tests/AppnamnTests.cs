using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Diktera.Karna.Tests
{
    [TestClass]
    internal sealed class AppnamnTests
    {
        [TestMethod]
        [DataRow("Microsoft Outlook", "OUTLOOK", "Outlook")]
        [DataRow("Google Chrome", "chrome", "Chrome")]
        [DataRow("Mozilla Firefox", "firefox", "Firefox")]
        [DataRow("Windows Explorer", "explorer", "Utforskaren")]
        [DataRow("", "explorer", "Utforskaren")]
        [DataRow(null, "notepad", "Notepad")]
        [DataRow("En väldigt lång beskrivning av programmet", "slack", "Slack")]
        [DataRow("Microsoft ab", "x", "Microsoft ab")]
        [DataRow("", "ett-processnamn-som-ar-for-langt", "")]
        public void Namnet(string? beskrivning, string process, string vantat) => Assert.AreEqual(vantat, Appnamn.Stada(beskrivning, process));
    }
}

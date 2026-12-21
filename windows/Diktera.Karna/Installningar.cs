using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Diktera.Karna
{
    /// <summary>Knappen man håller in för att diktera.</summary>
    internal enum TriggerMode
    {
        Mouse5,
        Mouse4,
        RightCtrl,
        F9,
    }

    /// <summary>Inställningarna i config.json. Namnen på egenskaperna är filens nycklar och byts aldrig.</summary>
    internal sealed class AppConfig
    {
        public string Trigger { get; set; } = "Mouse5";
        public string MicName { get; set; } = "";
        public string ServerUrl { get; set; } = "ws://127.0.0.1:8765";
        public bool VisaBaren { get; set; } = true;
        public string SenareVersion { get; set; } = "";
        public DateTime SenareTid { get; set; }
        public string OrdDatum { get; set; } = "";
        public int OrdIDag { get; set; }

        /// <summary>Knappen i filen, eller Mouse5 när filen har något annat.</summary>
        public TriggerMode Knapp => Enum.TryParse<TriggerMode>(Trigger, true, out var k) && Enum.IsDefined(k) ? k : TriggerMode.Mouse5;

        /// <summary>Orden som dikterats i dag (räkningen börjar om när dagen bytts).</summary>
        public int OrdIDagen(DateTime idag) => OrdDatum == Dag(idag) ? OrdIDag : 0;

        /// <summary>Lägger dikteringens ord till dagens räkning.</summary>
        public void RaknaOrd(string text, DateTime idag)
        {
            int antal = Installningar.AntalOrd(text);
            if (antal == 0) return;
            string dag = Dag(idag);
            if (OrdDatum != dag) { OrdDatum = dag; OrdIDag = 0; }
            OrdIDag += antal;
        }

        private static string Dag(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>Läser och sparar config.json. Går filen inte att läsa används förvalen, och loggen säger varför.</summary>
    internal static class Installningar
    {
        private static readonly JsonSerializerOptions Indraget = new JsonSerializerOptions { WriteIndented = true };

        public static AppConfig Las(string fil)
        {
            if (!File.Exists(fil)) return new AppConfig();
            try
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(fil, Encoding.UTF8));
                if (cfg != null) return cfg;
                Logg.Upprepat("Inställningarna " + Path.GetFileName(fil), "filen är tom (null), förvalen används");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                Logg.Fel("Inställningarna gick inte att läsa, förvalen används", e);
            }
            return new AppConfig();
        }

        public static bool Spara(AppConfig config, string fil)
        {
            try
            {
                File.WriteAllText(fil, JsonSerializer.Serialize(config, Indraget), Encoding.UTF8);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Logg.Fel("Inställningarna gick inte att spara", e);
                return false;
            }
        }

        /// <summary>Orden i en text: det som står mellan blanktecken.</summary>
        public static int AntalOrd(string? text) =>
            string.IsNullOrEmpty(text) ? 0 : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
    }
}

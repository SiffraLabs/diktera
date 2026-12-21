using System;
using System.Globalization;

namespace Diktera.Karna
{
    /// <summary>Appens namn för Klart-raden ("i Outlook"), ur filens beskrivning och processens namn.</summary>
    internal static class Appnamn
    {
        /// <summary>Längre namn än så visas inte.</summary>
        public const int Langst = 22;

        private static readonly string[] Tillverkare = { "Microsoft ", "Google ", "Mozilla " };

        /// <summary>
        /// Beskrivningen utan tillverkarens namn ("Microsoft Outlook" blir "Outlook"), eller processens namn när
        /// beskrivningen saknas eller är för lång. Utforskaren heter Utforskaren, och namnet börjar med stor bokstav.
        /// Tom text när inget namn blir kort nog.
        /// </summary>
        public static string Stada(string? beskrivning, string processnamn)
        {
            string namn = beskrivning?.Trim() ?? "";
            if (namn.Length == 0 || namn.Length > Langst) namn = processnamn ?? "";
            foreach (string bort in Tillverkare)
                if (namn.StartsWith(bort, StringComparison.OrdinalIgnoreCase) && namn.Length > bort.Length + 2) namn = namn[bort.Length..];
            if (namn.Equals("explorer", StringComparison.OrdinalIgnoreCase) || namn.Equals("Windows Explorer", StringComparison.OrdinalIgnoreCase)) namn = "Utforskaren";
            if (namn.Length > 0 && char.IsLower(namn[0])) namn = char.ToUpper(namn[0], CultureInfo.InvariantCulture) + namn[1..];
            return namn.Length > Langst ? "" : namn;
        }
    }
}

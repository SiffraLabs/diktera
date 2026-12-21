using System;
using System.Collections.Concurrent;
using System.Threading;

namespace Diktera.Karna
{
    /// <summary>
    /// Appens logg (diktera.log) för de delar som inte själva har en: appen kopplar in sin skrivare när den startar.
    /// Fel som kommer om och om igen (till exempel ett svar från mikrofonen tio gånger i sekunden) skrivs de tre
    /// första gångerna och sedan var tusende gång, med antalet.
    /// </summary>
    internal static class Logg
    {
        /// <summary>Så många gånger skrivs samma fel innan loggen bara räknar det.</summary>
        public const int ForstaGangerna = 3;

        /// <summary>Därefter skrivs felet var så här många gånger.</summary>
        public const int SedanVar = 1000;

        private static Action<string>? _skrivare;
        private static readonly ConcurrentDictionary<string, int> _antal = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);

        /// <summary>Där raderna hamnar. Utan skrivare försvinner de, som i proven.</summary>
        public static void Koppla(Action<string>? skrivare) => Volatile.Write(ref _skrivare, skrivare);

        public static void Skriv(string rad) => Volatile.Read(ref _skrivare)?.Invoke(rad);

        /// <summary>Ett fel som fångats: vad som inte gick och varför, en gång per <see cref="Upprepat"/>.</summary>
        public static void Fel(string vad, Exception fel)
        {
            ArgumentNullException.ThrowIfNull(fel);
            Upprepat(vad, $"{fel.GetType().Name}: {fel.Message}");
        }

        /// <summary>Skriver <c>[FEL] vad: varfor</c>, men samma vad bara de första gångerna och sedan glest.</summary>
        public static void Upprepat(string vad, string varfor)
        {
            int n = _antal.AddOrUpdate(vad, 1, (_, gammalt) => gammalt == int.MaxValue ? gammalt : gammalt + 1);
            if (n <= ForstaGangerna) Skriv($"[FEL] {vad}: {varfor}");
            else if (n % SedanVar == 0) Skriv($"[FEL] {vad}: {varfor} ({n} gånger)");
        }

        /// <summary>Glömmer hur många gånger varje fel kommit (för proven).</summary>
        public static void Nollstall() => _antal.Clear();
    }
}

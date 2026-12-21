using System;
using System.Globalization;

namespace Diktera.Karna
{
    /// <summary>
    /// Svaren från Windows anrop: varje svar som säger att något inte gick skrivs i loggen med anropet och felkoden, och
    /// metoden svarar true när anropet gick. Felkoderna står i Windows dokumentation för varje anrop, till exempel
    /// https://learn.microsoft.com/windows/win32/api/mmeapi/nf-mmeapi-waveinstart (MMRESULT) och
    /// https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-releasedc (heltal där 0 betyder fel).
    /// </summary>
    internal static class Svar
    {
        /// <summary>MMRESULT från ljudanropen (waveIn…, timeBeginPeriod): 0 är MMSYSERR_NOERROR och TIMERR_NOERROR.</summary>
        public static bool Mm(uint resultat, string anrop)
        {
            if (resultat == 0) return true;
            Logg.Upprepat(anrop, "svarade " + resultat.ToString(CultureInfo.InvariantCulture));
            return false;
        }

        /// <summary>HRESULT: 0 och högre är lyckat (S_OK, S_FALSE), negativt är fel.</summary>
        public static bool Hr(int resultat, string anrop)
        {
            if (resultat >= 0) return true;
            Logg.Upprepat(anrop, "svarade 0x" + resultat.ToString("X8", CultureInfo.InvariantCulture));
            return false;
        }

        /// <summary>
        /// Anrop som svarar 0 (eller false) när de inte gick, med felkoden från GetLastError för de anrop som sätter den
        /// (utan felkod för dem som inte gör det, som ReleaseDC).
        /// </summary>
        public static bool InteNoll(long resultat, string anrop, int? felkod = null)
        {
            if (resultat != 0) return true;
            Logg.Upprepat(anrop, "gick inte" + (felkod is int k ? ", felkod " + k.ToString(CultureInfo.InvariantCulture) : ""));
            return false;
        }

        /// <summary>
        /// Anrop där 0 också kan vara ett riktigt svar (SetWindowLong lämnar det förra värdet, som kan vara 0): felet
        /// syns bara på att GetLastError, nollställt före anropet, inte längre är 0.
        /// </summary>
        public static bool NollKanVaraSvar(long resultat, string anrop, int felkod) =>
            resultat != 0 || felkod == 0 || InteNoll(0, anrop, felkod);

        /// <summary>Ett anrop som ska lämna tillbaka ett visst antal (byte, tecken, händelser) men gav ett annat.</summary>
        public static bool Antal(long fick, long vantat, string anrop)
        {
            if (fick == vantat) return true;
            Logg.Upprepat(anrop, string.Create(CultureInfo.InvariantCulture, $"gav {fick} i stället för {vantat}"));
            return false;
        }
    }
}

using System;
using System.Text;

namespace Diktera.Karna
{
    /// <summary>
    /// Takten Jämn: motorn bekräftar ett ord i taget med 0,2–1,6 s mellanrum,
    /// och skrevs varje bekräftelse ut på en gång kom texten i ryck. Kön skrivs i stället ut ett tecken i taget. Varje
    /// steg får kön en budget takt * dt, där takt = 5 tecken/s + kö / 0,4 s: snabbare när kön växer, så den hinner
    /// alltid ikapp. När knappen släpps töms resten inom 0,15 s, och det motorn skickar efter släppet skrivs lika
    /// snabbt. Samma regel som i siffralabs utkast/verktyg-diktera/utmatning (utmatning.js, matning/simulera.py).
    /// Ett tecken som består av två (ett surrogatpar, som en emoji) delas aldrig. Tråden som skriver är Utmatning i appen.
    /// </summary>
    internal sealed class Skrivtakt
    {
        /// <summary>Tecken per sekund när kön nästan är tom.</summary>
        public const double Grund = 5;

        /// <summary>Sekunder: kön på n tecken ger n / Tau tecken per sekund till.</summary>
        public const double Tau = 0.4;

        /// <summary>Sekunder: resten är skriven så här snart efter släppet.</summary>
        public const double TomS = 0.15;

        /// <summary>Sekunder: tömningen går aldrig långsammare än ett tecken per tick.</summary>
        public const double Tick = 0.016;

        private readonly StringBuilder _ko = new StringBuilder();
        private double _budget;
        /// <summary>Tecken per sekund efter släppet, 0 medan knappen hålls.</summary>
        private double _tomtakt;
        private bool _slappt;

        public bool Tom => _ko.Length == 0;
        public int Langd => _ko.Length;

        public void Lagg(string text)
        {
            _ko.Append(text);
            if (_tomtakt > 0) _tomtakt = Math.Max(_tomtakt, _ko.Length / TomS);
        }

        /// <summary>Knappen släppt: töm resten med fast takt, klart inom <see cref="TomS"/>.</summary>
        public void Slapp()
        {
            _slappt = true;
            _tomtakt = Math.Max(_ko.Length / TomS, 1 / Tick);
        }

        /// <summary>Ny inspelning. Ligger det kvar från förra töms det klart i samma takt först.</summary>
        public void Tryck()
        {
            _slappt = false;
            if (_ko.Length == 0) _tomtakt = 0;
        }

        /// <summary>Det som ska skrivas efter <paramref name="dt"/> sekunder.</summary>
        public string Steg(double dt)
        {
            if (_ko.Length == 0)
            {
                _budget = Math.Min(_budget, 1);
                if (!_slappt) _tomtakt = 0;
                return "";
            }
            double takt = Math.Max(Grund + _ko.Length / Tau, _tomtakt);
            _budget += takt * dt;
            int n = (int)Math.Max(0, Math.Min(_ko.Length, Math.Floor(_budget)));
            if (n > 0 && n < _ko.Length && char.IsHighSurrogate(_ko[n - 1])) n++;
            _budget -= n;
            string ut = _ko.ToString(0, n);
            _ko.Remove(0, n);
            if (_ko.Length == 0 && !_slappt) _tomtakt = 0;
            return ut;
        }

        /// <summary>Hela kön på en gång.</summary>
        public string Allt()
        {
            string ut = _ko.ToString();
            _ko.Clear();
            if (!_slappt) _tomtakt = 0;
            return ut;
        }
    }
}

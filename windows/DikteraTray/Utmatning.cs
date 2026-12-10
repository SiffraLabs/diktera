using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace DikteraTray
{
    /// <summary>
    /// Takten Jämn (SFLABS-P3-99, vald av Sami 2026-12-10): motorn bekräftar ett ord i taget med 0,2–1,6 s mellanrum,
    /// och skrevs varje bekräftelse ut på en gång kom texten i ryck. Kön skrivs i stället ut ett tecken i taget. Varje
    /// steg får kön en budget takt * dt, där takt = 5 tecken/s + kö / 0,4 s: snabbare när kön växer, så den hinner
    /// alltid ikapp. När knappen släpps töms resten inom 0,15 s, och det motorn skickar efter släppet skrivs lika
    /// snabbt. Samma regel som i siffralabs utkast/verktyg-diktera/utmatning (utmatning.js, matning/simulera.py).
    /// Ren beräkning utan Windows, så att den går att prova var som helst; tråden som skriver är <see cref="Utmatning"/>.
    /// </summary>
    internal sealed class Skrivtakt
    {
        public const double Grund = 5;    // tecken/s när kön nästan är tom
        public const double Tau = 0.4;    // s: kön på n tecken ger n / Tau tecken/s till
        public const double TomS = 0.15;  // s: resten är skriven så här snart efter släppet
        public const double Tick = 0.016; // s: tömningen går aldrig långsammare än ett tecken per tick

        private readonly StringBuilder _ko = new StringBuilder();
        private double _budget;
        private double _tomtakt; // tecken/s efter släppet, 0 medan knappen hålls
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
            if (n > 0 && n < _ko.Length && char.IsHighSurrogate(_ko[n - 1])) n++; // dela aldrig ett tecken i två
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

    /// <summary>
    /// Skriver kön i <see cref="Skrivtakt"/> i en egen tråd. <c>skriv</c> skriver där markören står och svarar false när
    /// Windows inte tog emot texten (appen i förgrunden körs som administratör): då läggs resten i samma veva.
    /// </summary>
    internal sealed class Utmatning : IDisposable
    {
        private readonly Skrivtakt _takt = new Skrivtakt();
        private readonly object _las = new object();
        private readonly AutoResetEvent _vacka = new AutoResetEvent(false);
        private readonly Func<string, bool> _skriv;
        private readonly List<Action> _narTom = new List<Action>();
        private readonly Thread _trad;
        private volatile bool _slut;

        public Utmatning(Func<string, bool> skriv)
        {
            _skriv = skriv;
            _trad = new Thread(Slinga) { IsBackground = true, Name = "Diktera utmatning", Priority = ThreadPriority.AboveNormal };
            _trad.Start();
        }

        public void Lagg(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (_las) _takt.Lagg(text);
            _vacka.Set();
        }

        public void Slapp() { lock (_las) _takt.Slapp(); _vacka.Set(); }

        public void Tryck() { lock (_las) _takt.Tryck(); }

        /// <summary>Kör <paramref name="gor"/> när allt är skrivet (direkt om kön redan är tom).</summary>
        public void NarTom(Action gor)
        {
            lock (_las)
            {
                if (!_takt.Tom) { _narTom.Add(gor); _vacka.Set(); return; }
            }
            gor();
        }

        private void Slinga()
        {
            var klocka = Stopwatch.StartNew();
            double forra = 0;
            while (!_slut)
            {
                Action[]? klara = null;
                bool tom;
                lock (_las)
                {
                    tom = _takt.Tom;
                    if (tom && _narTom.Count > 0) { klara = _narTom.ToArray(); _narTom.Clear(); }
                }
                if (klara != null) foreach (var a in klara) { try { a(); } catch { } }
                if (tom)
                {
                    _vacka.WaitOne();
                    forra = klocka.Elapsed.TotalSeconds;
                    continue;
                }
                // 10 ms väntan ger Windows vanliga klocksteg (15,6 ms); dt mäts, så takten stämmer ändå.
                Thread.Sleep(10);
                double nu = klocka.Elapsed.TotalSeconds;
                double dt = nu - forra;
                forra = nu;
                string ut;
                lock (_las) ut = _takt.Steg(dt);
                if (ut.Length == 0) continue;
                bool ok;
                try { ok = _skriv(ut); } catch { ok = false; }
                if (!ok)
                {
                    string rest;
                    lock (_las) rest = _takt.Allt();
                    if (rest.Length > 0) { try { _skriv(rest); } catch { } }
                }
            }
        }

        public void Dispose()
        {
            _slut = true;
            _vacka.Set();
        }
    }
}

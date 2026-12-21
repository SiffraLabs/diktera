using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>
    /// Skriver kön i <see cref="Skrivtakt"/> i en egen tråd. <c>skriv</c> skriver där markören står och svarar false när
    /// Windows inte tog emot texten (appen i förgrunden körs som administratör): då läggs resten i samma veva.
    /// </summary>
    internal sealed class Utmatning : IDisposable
    {
        private readonly Skrivtakt _takt = new Skrivtakt();
        private readonly object _las = new object();
        // CA2213: skrivtråden kan vänta på den när Dispose körs, så den släpps med processen (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2213)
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
                if (klara != null) foreach (var a in klara) Kor(a);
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
                if (!Skriv(ut))
                {
                    string rest;
                    lock (_las) rest = _takt.Allt();
                    if (rest.Length > 0) Skriv(rest);
                }
            }
        }

        /// <summary>
        /// Skriver och svarar om Windows tog emot texten. Ett fel (fönstret som skulle få beskedet finns inte längre)
        /// stoppar inte tråden; loggen säger det, och resten går samma väg som text Windows inte tog emot.
        /// </summary>
        private bool Skriv(string text)
        {
            try { return _skriv(text); }
            catch (InvalidOperationException e)
            {
                Logg.Fel("Texten gick inte att skriva", e);
                return false;
            }
        }

        private static void Kor(Action gor)
        {
            try { gor(); }
            catch (InvalidOperationException e) { Logg.Fel("Beskedet efter utmatningen gick inte fram", e); }
        }

        public void Dispose()
        {
            _slut = true;
            _vacka.Set();
        }
    }
}

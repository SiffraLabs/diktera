using System;
using System.Collections.Generic;
using System.Text;

namespace Diktera.Karna
{
    /// <summary>En diktering i listan: texten som den skrevs och när den var klar.</summary>
    internal sealed record Diktering(string Text, DateTime Nar)
    {
        /// <summary>Början av texten på en rad, för menyn (högst 80 tecken; menyn kortar den med … till radens bredd).</summary>
        public string Rad
        {
            get
            {
                string rad = string.Join(" ", Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                return rad.Length > 80 ? rad.Substring(0, 80) : rad;
            }
        }
    }

    /// <summary>
    /// De senaste dikteringarna, för menyn vid klockan: hamnade en diktering fel efter ett missklick
    /// skrivs den in igen med ett klick. Motorns delar samlas tills den säger att inspelningen är klar. Listan finns
    /// bara medan Diktera körs och sparas aldrig på disken.
    /// </summary>
    internal sealed class Senaste
    {
        /// <summary>Så många dikteringar sparas i listan.</summary>
        public const int Antal = 5;

        private readonly object _las = new object();
        private readonly StringBuilder _pagar = new StringBuilder();
        /// <summary>Dikteringarna, nyaste först.</summary>
        private readonly List<Diktering> _lista = new List<Diktering>();

        /// <summary>En del av dikteringen som pågår (motorns commit).</summary>
        public void Lagg(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (_las) _pagar.Append(text);
        }

        /// <summary>Motorn är klar med inspelningen: dikteringen hamnar först i listan om något sades.</summary>
        public void Klar(DateTime nar)
        {
            lock (_las)
            {
                string text = _pagar.ToString();
                _pagar.Clear();
                if (text.Trim().Length == 0) return;
                _lista.Insert(0, new Diktering(text, nar));
                if (_lista.Count > Antal) _lista.RemoveRange(Antal, _lista.Count - Antal);
            }
        }

        public List<Diktering> Lista()
        {
            lock (_las) return new List<Diktering>(_lista);
        }
    }
}

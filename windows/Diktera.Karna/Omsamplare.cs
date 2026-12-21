using System;
using System.Collections.Generic;

namespace Diktera.Karna
{
    /// <summary>
    /// Gör om mikrofonens ljud (16 bit, valfri takt, mono eller stereo) till 16 kHz mono. Kanalerna medlas, ett
    /// lågpassfilter (fönstrad sinc, 127 steg, gräns 7 kHz) tar bort det som annars viks ner, och proven tas ut med
    /// linjär interpolation. Minns slutet av förra biten, så att skarvarna inte hörs.
    /// </summary>
    internal sealed class Omsamplare
    {
        private const int Steg = 127;
        private readonly int _kanaler;
        private readonly double _kvot;
        private readonly float[] _karna = new float[Steg];
        private readonly float[] _historik = new float[Steg - 1];
        private readonly List<float> _filtrerat = new List<float>();
        private double _t;

        public Omsamplare(int hz, int kanaler)
        {
            _kanaler = Math.Max(1, kanaler);
            _kvot = hz / 16000.0;
            double grans = 7000.0 / hz;
            double summa = 0;
            for (int i = 0; i < Steg; i++)
            {
                double n = i - (Steg - 1) / 2.0;
                double sinc = n == 0 ? 2 * grans : Math.Sin(2 * Math.PI * grans * n) / (Math.PI * n);
                double fonster = 0.42 - 0.5 * Math.Cos(2 * Math.PI * i / (Steg - 1)) + 0.08 * Math.Cos(4 * Math.PI * i / (Steg - 1));
                _karna[i] = (float)(sinc * fonster);
                summa += _karna[i];
            }
            for (int i = 0; i < Steg; i++) _karna[i] = (float)(_karna[i] / summa);
        }

        public byte[] Till16k(byte[] pcm, int langd)
        {
            int ramar = langd / (2 * _kanaler);
            var mono = new float[_historik.Length + ramar];
            Array.Copy(_historik, mono, _historik.Length);
            for (int r = 0; r < ramar; r++)
            {
                int s = 0;
                for (int k = 0; k < _kanaler; k++) s += BitConverter.ToInt16(pcm, (r * _kanaler + k) * 2);
                mono[_historik.Length + r] = (float)s / _kanaler;
            }
            for (int r = 0; r < ramar; r++)
            {
                float y = 0;
                for (int i = 0; i < Steg; i++) y += _karna[i] * mono[r + i];
                _filtrerat.Add(y);
            }
            Array.Copy(mono, mono.Length - _historik.Length, _historik, 0, _historik.Length);

            var ut = new List<short>(ramar);
            while (_t + 1 < _filtrerat.Count)
            {
                int i = (int)_t;
                double del = _t - i;
                double v = _filtrerat[i] * (1 - del) + _filtrerat[i + 1] * del;
                ut.Add((short)Math.Clamp(Math.Round(v), short.MinValue, short.MaxValue));
                _t += _kvot;
            }
            int bort = Math.Min((int)_t, _filtrerat.Count);
            _filtrerat.RemoveRange(0, bort);
            _t -= bort;
            var bytes = new byte[ut.Count * 2];
            Buffer.BlockCopy(ut.ToArray(), 0, bytes, 0, bytes.Length);
            return bytes;
        }
    }
}

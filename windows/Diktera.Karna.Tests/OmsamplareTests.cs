using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Diktera.Karna.Tests
{
    [TestClass]
    internal sealed class OmsamplareTests
    {
        /// <summary>En sekund sinuston i 16 bit, samma i alla kanaler.</summary>
        private static byte[] Ton(int hz, int kanaler, double frekvens, double amplitud)
        {
            var ut = new byte[hz * kanaler * 2];
            for (int i = 0; i < hz; i++)
            {
                short v = (short)Math.Round(amplitud * Math.Sin(2 * Math.PI * frekvens * i / hz));
                for (int k = 0; k < kanaler; k++) BitConverter.TryWriteBytes(ut.AsSpan((i * kanaler + k) * 2), v);
            }
            return ut;
        }

        /// <summary>Roten ur medelkvadraten, utan början och slut där filtret fylls.</summary>
        private static double Rms(byte[] pcm)
        {
            int n = pcm.Length / 2, fran = n / 10, till = n - n / 10;
            double summa = 0;
            for (int i = fran; i < till; i++)
            {
                double v = BitConverter.ToInt16(pcm, i * 2);
                summa += v * v;
            }
            return Math.Sqrt(summa / (till - fran));
        }

        [TestMethod]
        [DataRow(48000, 2)]
        [DataRow(44100, 1)]
        [DataRow(16000, 1)]
        public void EnSekundBlirEnSekundI16kHzMono(int hz, int kanaler)
        {
            var o = new Omsamplare(hz, kanaler);
            byte[] ut = o.Till16k(Ton(hz, kanaler, 440, 8000), hz * kanaler * 2);
            Assert.IsInRange(16000 - 70, 16000, ut.Length / 2);
            Assert.AreEqual(8000 / Math.Sqrt(2), Rms(ut), 8000 * 0.03, "talets frekvenser ska passera oförändrade");
        }

        [TestMethod]
        public void ToneOverAttaKilohertzVikesInteNer()
        {
            var o = new Omsamplare(48000, 1);
            byte[] ut = o.Till16k(Ton(48000, 1, 12000, 8000), 48000 * 2);
            Assert.IsLessThan(8000 * 0.01, Rms(ut), "12 kHz skulle annars bli en 4 kHz-ton i 16 kHz");
        }

        [TestMethod]
        public void BitarISerieGerSammaSomEnHel()
        {
            byte[] ton = Ton(48000, 2, 440, 8000);
            byte[] hel = new Omsamplare(48000, 2).Till16k(ton, ton.Length);
            var o = new Omsamplare(48000, 2);
            var bitar = new System.Collections.Generic.List<byte>();
            int bit = 48000 * 2 * 2 / 10;
            for (int i = 0; i < ton.Length; i += bit)
            {
                byte[] del = ton.AsSpan(i, Math.Min(bit, ton.Length - i)).ToArray();
                bitar.AddRange(o.Till16k(del, del.Length));
            }
            CollectionAssert.AreEqual(hel, bitar.ToArray(), "skarvarna mellan bitarna ska inte höras");
        }
    }
}

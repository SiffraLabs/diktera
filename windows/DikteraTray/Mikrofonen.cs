using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DikteraTray
{
    /// <summary>Varför mikrofonen inte gick att öppna. Varje fel har ett eget besked i Baren (SFLABS-P2-101).</summary>
    /// Tystad: avstängd i Windows (mute, ofta mikrofontangenten). Tyst: inspelningen gav ingen text och nästan inget ljud,
    /// som när en mute-knapp på headsetet är på, vilket Windows inte vet om (SFLABS-P1-109).
    internal enum MikFel { Ingen, IngenMik, Sekretess, Upptagen, Saknas, Format, Annat, Tystad, Tyst }

    /// <summary>Beskedet i Baren: rubriken, den lilla texten efter och knappen som löser det.</summary>
    internal readonly record struct MikBesked(MikFel Fel, uint Kod)
    {
        public string Rubrik => Fel switch
        {
            MikFel.IngenMik => "Ingen mikrofon",
            MikFel.Sekretess => "Windows stänger av mikrofonen",
            MikFel.Upptagen => "Mikrofonen är upptagen",
            MikFel.Saknas => "Mikrofonen hittas inte",
            MikFel.Format => "Mikrofonen tar inte emot ljudet",
            MikFel.Tystad => "Mikrofonen är avstängd",
            MikFel.Tyst => "Mikrofonen verkar avstängd",
            _ => "Mikrofonen gick inte att öppna",
        };

        public string Liten => Fel switch
        {
            MikFel.IngenMik => "Anslut en",
            MikFel.Sekretess => "",
            MikFel.Upptagen => "av en annan app",
            MikFel.Saknas => "",
            MikFel.Tystad => "i Windows",
            MikFel.Tyst => "hörde inget",
            _ => "fel " + Kod,
        };

        /// <summary>Sekretess öppnar Windows inställning för mikrofonen, Tystad slår på den i Windows; resten öppnar Dikteras mikrofonval.</summary>
        public string Knapp => Fel switch { MikFel.Sekretess => "Öppna", MikFel.Tystad => "Slå på", _ => "Välj" };

        /// <summary>En mening för inställningarnas mikrofonsida.</summary>
        public string Mening => Fel switch
        {
            MikFel.IngenMik => "Ingen mikrofon hittades. Anslut en, så syns den här.",
            MikFel.Sekretess => "Windows stänger av mikrofonen för appar. Slå på den under Sekretess, Mikrofon.",
            MikFel.Upptagen => "En annan app håller mikrofonen. Stäng den eller välj en annan.",
            MikFel.Saknas => "Mikrofonen hittas inte längre. Välj en annan.",
            MikFel.Format => $"Mikrofonen tar inte emot ljudet (fel {Kod}). Välj en annan.",
            MikFel.Tystad => "Mikrofonen är avstängd i Windows. Slå på den med mikrofontangenten eller i Baren.",
            MikFel.Tyst => "Diktera hörde inget från mikrofonen. Se om den har en egen mute-knapp som är på.",
            _ => $"Mikrofonen gick inte att öppna (fel {Kod}). Välj en annan.",
        };
    }

    /// <summary>
    /// Öppnar en mikrofon för inspelning i 16 kHz mono, som motorn vill ha. Många inbyggda laptopmikrofoner tar inte
    /// det formatet direkt (fel 32, WAVERR_BADFORMAT): då provas Windows omvandling (WAVE_MAPPED), sedan mikrofonens
    /// egna format (48 och 44,1 kHz, mono eller stereo) som Omsamplare gör om till 16 kHz mono. Hittas inte den valda
    /// mikrofonen längre provas Windows standardmikrofon. Varje försök står i loggen med sin kod.
    /// </summary>
    internal static class Mikrofonen
    {
        public const int StandardEnhet = -1; // WAVE_MAPPER
        public const uint CALLBACK_FUNCTION = 0x00030000, WAVE_MAPPED = 0x0004;
        public const uint MMSYSERR_BADDEVICEID = 2, MMSYSERR_ALLOCATED = 4, MMSYSERR_NODRIVER = 6, WAVERR_BADFORMAT = 32;

        [StructLayout(LayoutKind.Sequential)]
        public struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }

        public delegate void WaveInProc(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

        [DllImport("winmm.dll")] private static extern uint waveInOpen(out IntPtr h, int dev, ref WAVEFORMATEX f, WaveInProc cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] public static extern uint waveInGetNumDevs();

        /// <summary>Det som öppnades: handtaget, formatet och hur (för loggen).</summary>
        public sealed record Oppnad(IntPtr H, int Hz, int Kanaler, string Vag, int Enhet)
        {
            /// <summary>Bytes för ms millisekunder i mikrofonens format.</summary>
            public int Bytes(int ms) => Hz * Kanaler * 2 * ms / 1000;
            public bool Direkt => Hz == 16000 && Kanaler == 1;
        }

        private static WAVEFORMATEX Format(int hz, int kanaler) => new WAVEFORMATEX
        {
            wFormatTag = 1, nChannels = (ushort)kanaler, nSamplesPerSec = (uint)hz, wBitsPerSample = 16,
            nBlockAlign = (ushort)(kanaler * 2), nAvgBytesPerSec = (uint)(hz * kanaler * 2), cbSize = 0,
        };

        /// <summary>Försöken i ordning för en enhet.</summary>
        private static IEnumerable<(int Hz, int Kanaler, uint Flaggor, string Vag)> Forsok(int enhet)
        {
            // DIKTERA_PROV_FORMAT=48000x2 hoppar över 16 kHz, så att omsamplingen går att prova på vilken dator som helst
            string? prov = Environment.GetEnvironmentVariable("DIKTERA_PROV_FORMAT");
            if (prov != null)
            {
                var d = prov.Split('x');
                if (d.Length == 2 && int.TryParse(d[0], out int phz) && int.TryParse(d[1], out int pk))
                {
                    yield return (phz, pk, CALLBACK_FUNCTION, $"prov {phz} Hz × {pk}");
                    yield break;
                }
            }
            yield return (16000, 1, CALLBACK_FUNCTION, "16 kHz mono direkt");
            if (enhet != StandardEnhet) yield return (16000, 1, CALLBACK_FUNCTION | WAVE_MAPPED, "16 kHz mono via Windows omvandling");
            foreach (int hz in new[] { 48000, 44100 })
                foreach (int k in new[] { 1, 2 })
                    yield return (hz, k, CALLBACK_FUNCTION, $"{hz} Hz × {k}, egen omsampling");
        }

        /// <summary>
        /// Öppnar enheten. Lyckas inget kommer koden från det mest talande försöket ut (ett annat fel än 32 går före 32,
        /// eftersom det säger mer än att formatet inte passade).
        /// </summary>
        public static Oppnad? Oppna(int enhet, WaveInProc cb, Action<string> logg, out uint kod)
        {
            kod = 0;
            // DIKTERA_PROV_MIKFEL=<kod> låtsas att varje försök ger den koden, för prov av beskeden
            uint? latsas = uint.TryParse(Environment.GetEnvironmentVariable("DIKTERA_PROV_MIKFEL"), out uint lk) ? lk : null;
            var enheter = new List<int> { enhet };
            uint basta = 0;
            for (int ei = 0; ei < enheter.Count; ei++)
            {
                int e = enheter[ei];
                foreach (var (hz, k, flaggor, vag) in Forsok(e))
                {
                    var fmt = Format(hz, k);
                    IntPtr h = IntPtr.Zero;
                    uint res = latsas ?? waveInOpen(out h, e, ref fmt, cb, IntPtr.Zero, flaggor);
                    if (res == 0)
                    {
                        logg($"[MIC] Öppnad: {vag}" + (e != enhet ? " (Windows standardmikrofon)" : ""));
                        return new Oppnad(h, hz, k, vag, e);
                    }
                    logg($"[FEL] waveInOpen kod {res} ({KodNamn(res)}), {vag}, enhet {e}");
                    if (basta == 0 || basta == WAVERR_BADFORMAT) basta = res;
                    // Enheten finns inte: fler format hjälper inte
                    if (res == MMSYSERR_BADDEVICEID || res == MMSYSERR_NODRIVER) break;
                }
                if (e != StandardEnhet && (basta == MMSYSERR_BADDEVICEID || basta == MMSYSERR_NODRIVER || basta == WAVERR_BADFORMAT))
                    enheter.Add(StandardEnhet);
            }
            kod = basta;
            return null;
        }

        public static string KodNamn(uint kod) => kod switch
        {
            1 => "MMSYSERR_ERROR",
            2 => "MMSYSERR_BADDEVICEID",
            4 => "MMSYSERR_ALLOCATED",
            5 => "MMSYSERR_INVALHANDLE",
            6 => "MMSYSERR_NODRIVER",
            7 => "MMSYSERR_NOMEM",
            8 => "MMSYSERR_NOTSUPPORTED",
            11 => "MMSYSERR_INVALPARAM",
            32 => "WAVERR_BADFORMAT",
            _ => "okänt",
        };

        /// <summary>
        /// Har Windows stängt av mikrofonen (Sekretess och säkerhet, Mikrofon)? Tre brytare: för hela datorn (HKLM), för
        /// alla appar och för skrivbordsappar som Diktera (NonPackaged).
        /// </summary>
        public static bool AvstangdIWindows()
        {
            if (Environment.GetEnvironmentVariable("DIKTERA_PROV_SEKRETESS") == "1") return true;
            const string nyckel = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
            static bool Nekad(RegistryKey rot, string vag)
            {
                try
                {
                    using var k = rot.OpenSubKey(vag, false);
                    return string.Equals(k?.GetValue("Value") as string, "Deny", StringComparison.OrdinalIgnoreCase);
                }
                catch { return false; }
            }
            return Nekad(Registry.LocalMachine, nyckel) || Nekad(Registry.CurrentUser, nyckel) || Nekad(Registry.CurrentUser, nyckel + @"\NonPackaged");
        }

        /// <summary>
        /// Beskedet för ett fel från waveInOpen (kod 0: inget fel, men ingen mikrofon, sekretess och, med enhet, Windows
        /// mute-läge för den mikrofonen kollas ändå).
        /// </summary>
        public static MikBesked Besked(uint kod, int? enhet = null)
        {
            if (waveInGetNumDevs() == 0 && Environment.GetEnvironmentVariable("DIKTERA_PROV_MIKFEL") == null) return new MikBesked(MikFel.IngenMik, kod);
            if (AvstangdIWindows()) return new MikBesked(MikFel.Sekretess, kod);
            if (kod == 0 && enhet.HasValue && Ljudvolym.Tystad(enhet.Value) == true) return new MikBesked(MikFel.Tystad, 0);
            return kod switch
            {
                0 => new MikBesked(MikFel.Ingen, 0),
                MMSYSERR_ALLOCATED => new MikBesked(MikFel.Upptagen, kod),
                MMSYSERR_BADDEVICEID or MMSYSERR_NODRIVER => new MikBesked(MikFel.Saknas, kod),
                WAVERR_BADFORMAT => new MikBesked(MikFel.Format, kod),
                _ => new MikBesked(MikFel.Annat, kod),
            };
        }
    }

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

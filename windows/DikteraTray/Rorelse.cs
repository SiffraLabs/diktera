using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>
    /// Rörelsen i Diktera: en kurva (snabbt in, tydlig inbromsning) och tre tider, som i designsystemets tokens
    /// (--tid-kvick .12s, --tid-normal .2s, --tid-lugn .4s). Inget studsar och inget skalas upp.
    /// </summary>
    internal static class Rorelse
    {
        public const double Kvick = 0.12, Normal = 0.2, Lugn = 0.4;

        /// <summary>Expo ut: 1 − 2^(−10t), normerad så att den når exakt 1.</summary>
        public static double ExpoUt(double t)
        {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            return (1 - Math.Pow(2, -10 * t)) / (1 - Math.Pow(2, -10));
        }

        /// <summary>Mjuk i båda ändar, för det som går i slinga (prickarna, glansen).</summary>
        public static double Mjuk(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        public static float Lerp(float a, float b, double t) => (float)(a + (b - a) * t);

        public static Color Blanda(Color a, Color b, double t)
        {
            t = Math.Clamp(t, 0, 1);
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * t), (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static Color Alfa(Color c, double a) => Color.FromArgb((int)Math.Round(Math.Clamp(a, 0, 1) * c.A), c);
    }

    /// <summary>
    /// Klockan som all rörelse läser. I filmläget (Diktera.exe --film) står den på den tid som ritas, så att varje
    /// bildruta blir exakt och samma kod ger både skärmen och filmen.
    /// </summary>
    internal static class Klocka
    {
        private static readonly Stopwatch _ur = Stopwatch.StartNew();
        public static double? Fast;
        public static double Nu => Fast ?? _ur.Elapsed.TotalSeconds;
    }

    /// <summary>Ett tal som glider mot sitt mål med expo-kurvan. Ett nytt mål börjar där talet står just nu.</summary>
    internal sealed class Varde
    {
        private double _fran, _till, _start, _tid;

        public Varde(double start = 0) { _fran = _till = start; _start = -1; _tid = 0; }

        public double Mal => _till;

        public double Nu
        {
            get
            {
                if (_tid <= 0) return _till;
                double t = (Klocka.Nu - _start) / _tid;
                return t >= 1 ? _till : _fran + (_till - _fran) * Rorelse.ExpoUt(t);
            }
        }

        public float F => (float)Nu;

        public bool Ror => _tid > 0 && Klocka.Nu - _start < _tid;

        public void Till(double mal, double tid = Rorelse.Normal)
        {
            if (Math.Abs(mal - _till) < 1e-9) return;
            _fran = Nu;
            _till = mal;
            _start = Klocka.Nu;
            _tid = tid;
        }

        public void Satt(double varde)
        {
            _fran = _till = varde;
            _tid = 0;
        }
    }

    /// <summary>
    /// Takten: ett anrop per bildruta (cirka 60 per sekund) så länge något rör sig, och inget annars. Windows timer
    /// går i steg om 15,6 ms om ingen ber om finare; medan något rör sig ber vi om 1 ms, så att rutorna kommer jämnt.
    /// </summary>
    internal sealed class Takt : IDisposable
    {
        [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);

        private static int _igang;
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 15 };
        private readonly Func<bool> _ruta;
        private bool _gar;

        /// <param name="ruta">Ritar en bildruta; svarar true så länge något fortfarande rör sig.</param>
        public Takt(Func<bool> ruta)
        {
            _ruta = ruta;
            _timer.Tick += (_, _) => { if (!_ruta()) Stanna(); };
        }

        public void Starta()
        {
            if (_gar) return;
            _gar = true;
            if (_igang++ == 0) Svar.Mm(timeBeginPeriod(1), "timeBeginPeriod");
            _timer.Start();
        }

        public void Stanna()
        {
            if (!_gar) return;
            _gar = false;
            _timer.Stop();
            if (--_igang == 0) Svar.Mm(timeEndPeriod(1), "timeEndPeriod");
        }

        public void Dispose()
        {
            Stanna();
            _timer.Dispose();
        }
    }

    /// <summary>Hover och tryck per sak i ett ritat fönster: varje id har sitt eget glidande värde 0–1.</summary>
    internal sealed class Lagen
    {
        private readonly Dictionary<string, Varde> _v = new Dictionary<string, Varde>();

        public Varde Hamta(string id, double start = 0)
        {
            if (!_v.TryGetValue(id, out var v)) { v = new Varde(start); _v[id] = v; }
            return v;
        }

        public float Av(string id) => _v.TryGetValue(id, out var v) ? v.F : 0f;

        public void Till(string id, double mal, double tid = Rorelse.Kvick) => Hamta(id).Till(mal, tid);

        public bool Ror
        {
            get
            {
                foreach (var v in _v.Values) if (v.Ror) return true;
                return false;
            }
        }
    }
}

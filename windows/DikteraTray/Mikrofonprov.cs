using System;
using System.Runtime.InteropServices;

namespace DikteraTray
{
    /// <summary>
    /// Lyssnar på en mikrofon bara för att visa nivån (Mikrofon i inställningarna och i välkomstfönstret). Inget
    /// sparas och inget skickas till motorn. Stängs när sidan stängs och innan en inspelning börjar.
    /// </summary>
    internal sealed class Mikrofonprov : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }

        private delegate void WaveInProc(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

        [DllImport("winmm.dll")] private static extern uint waveInOpen(out IntPtr h, int dev, ref WAVEFORMATEX f, WaveInProc cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] private static extern uint waveInStart(IntPtr h);
        [DllImport("winmm.dll")] private static extern uint waveInReset(IntPtr h);
        [DllImport("winmm.dll")] private static extern uint waveInClose(IntPtr h);

        private const uint CALLBACK_FUNCTION = 0x00030000, WIM_DATA = 0x3C0;
        private const int BYTES = 16000 * 2 / 20; // 50 ms
        private const int ANTAL = 4;

        private readonly object _las = new object();
        private readonly WaveInProc _proc;
        private IntPtr _h = IntPtr.Zero;
        private IntPtr[] _hdr = Array.Empty<IntPtr>(), _buf = Array.Empty<IntPtr>();
        private volatile bool _gar;
        private double _topp = -30;

        public volatile float Niva;
        public int Enhet { get; private set; } = int.MinValue;

        public Mikrofonprov() { _proc = Ta; }

        public void Starta(int enhet)
        {
            lock (_las)
            {
                if (_gar && enhet == Enhet) return;
                StoppaInne();
                var fmt = new WAVEFORMATEX { wFormatTag = 1, nChannels = 1, nSamplesPerSec = 16000, wBitsPerSample = 16, nBlockAlign = 2, nAvgBytesPerSec = 32000 };
                if (waveInOpen(out _h, enhet, ref fmt, _proc, IntPtr.Zero, CALLBACK_FUNCTION) != 0) { _h = IntPtr.Zero; return; }
                Enhet = enhet;
                uint storlek = (uint)Marshal.SizeOf<WAVEHDR>();
                _hdr = new IntPtr[ANTAL]; _buf = new IntPtr[ANTAL];
                for (int i = 0; i < ANTAL; i++)
                {
                    _buf[i] = Marshal.AllocHGlobal(BYTES);
                    _hdr[i] = Marshal.AllocHGlobal((int)storlek);
                    Marshal.StructureToPtr(new WAVEHDR { lpData = _buf[i], dwBufferLength = BYTES }, _hdr[i], false);
                    waveInPrepareHeader(_h, _hdr[i], storlek);
                    waveInAddBuffer(_h, _hdr[i], storlek);
                }
                _gar = true;
                waveInStart(_h);
            }
        }

        public void Stoppa()
        {
            lock (_las) StoppaInne();
        }

        private void StoppaInne()
        {
            _gar = false;
            Niva = 0;
            if (_h == IntPtr.Zero) return;
            IntPtr h = _h;
            _h = IntPtr.Zero;
            waveInReset(h);
            uint storlek = (uint)Marshal.SizeOf<WAVEHDR>();
            for (int i = 0; i < _hdr.Length; i++)
            {
                waveInUnprepareHeader(h, _hdr[i], storlek);
                Marshal.FreeHGlobal(_hdr[i]);
                Marshal.FreeHGlobal(_buf[i]);
            }
            _hdr = Array.Empty<IntPtr>(); _buf = Array.Empty<IntPtr>();
            waveInClose(h);
            Enhet = int.MinValue;
        }

        private void Ta(IntPtr hwi, uint msg, IntPtr inst, IntPtr p1, IntPtr p2)
        {
            if (msg != WIM_DATA || p1 == IntPtr.Zero || !_gar) return;
            var hdr = Marshal.PtrToStructure<WAVEHDR>(p1);
            int n = (int)hdr.dwBytesRecorded / 2;
            if (n > 0)
            {
                var data = new short[n];
                Marshal.Copy(hdr.lpData, data, 0, n);
                double summa = 0;
                foreach (short v in data) summa += (v / 32768.0) * (v / 32768.0);
                double db = 20 * Math.Log10(Math.Max(Math.Sqrt(summa / n), 1e-6));
                // Samma skala som vågen i Baren: talets egen topp, 30 dB under den är tyst
                _topp = Math.Max(Math.Max(db, _topp - 0.3), -42);
                double lin = Math.Clamp((db - (_topp - 30)) / 30, 0, 1);
                Niva = (float)lin;
            }
            if (_gar && _h != IntPtr.Zero) waveInAddBuffer(_h, p1, (uint)Marshal.SizeOf<WAVEHDR>());
        }

        public void Dispose() => Stoppa();
    }
}

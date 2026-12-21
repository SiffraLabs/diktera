using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>
    /// Knappen man håller in (F9, Höger Ctrl eller musens sidoknapp), lyssnad på i hela Windows.
    ///
    /// Varför en egen tråd: Windows väntar bara en kort stund på den som lyssnar på tangenter och musknappar. Svarar
    /// tråden inte i tid skickas händelsen vidare utan att Diktera sett den. När lyssnandet låg på samma tråd som ritar
    /// Baren och ikonen vid klockan räckte det att datorn var upptagen när knappen släpptes: släppet tappades och
    /// inspelningen fortsatte tills man tryckte igen. Här gör tråden inget annat än att lyssna, med högsta prioritet.
    ///
    /// Reserven: tråden tar också emot Windows rådata från tangentbord och mus. Den kommer fram även när lyssnaren inte
    /// hann svara, så att ett släpp aldrig tappas; då kopplas lyssnaren in på nytt, eftersom Windows kan ha tagit bort den.
    ///
    /// Ned och Upp anropas på knappens tråd och ska bara lämna över arbetet (Post, Task.Run), aldrig vänta.
    /// </summary>
    // CA2216: kroken tas bort på knappens egen tråd, vilket en finalizer inte kan; den försvinner med processen (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2216)
    internal sealed class Knappen : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
        private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
        private const int WM_XBUTTONDOWN = 0x020B, WM_XBUTTONUP = 0x020C;
        private const int WM_INPUT = 0x00FF, WM_QUIT = 0x0012, WM_TIMER = 0x0113;
        private const int KONTROLL_MS = 500, MARGINAL_MS = 150;
        private const uint VK_CONTROL = 0x11, VK_RCONTROL = 0xA3, VK_F9 = 0x78;
        private const uint RID_INPUT = 0x10000003, RIM_TYPEMOUSE = 0, RIM_TYPEKEYBOARD = 1, RIDEV_INPUTSINK = 0x100;
        private const ushort RI_KEY_BREAK = 1, RI_KEY_E0 = 2;
        private const ushort RI_MOUSE_BUTTON_4_DOWN = 0x0040, RI_MOUSE_BUTTON_4_UP = 0x0080;
        private const ushort RI_MOUSE_BUTTON_5_DOWN = 0x0100, RI_MOUSE_BUTTON_5_UP = 0x0200;
        private const int THREAD_PRIORITY_TIME_CRITICAL = 15;

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] private struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
        [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }
        [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTHEADER { public uint dwType, dwSize; public IntPtr hDevice, wParam; }

        private delegate IntPtr LowLevelHookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelHookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? lpModuleName);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] private static extern bool SetThreadPriority(IntPtr hThread, int nPriority);
        [DllImport("user32.dll")] private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint min, uint max);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG lpMsg);
        [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern int GetMessageTime();
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
        [DllImport("user32.dll")] private static extern IntPtr SetTimer(IntPtr hWnd, IntPtr id, uint ms, IntPtr proc);
        [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hWnd, IntPtr id);
        [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

        public event Action? Ned;
        public event Action? Upp;
        public event Action<string>? Logg;

        private volatile TriggerMode _lage;
        private readonly LowLevelHookProc _tangentProc, _musProc;
        private IntPtr _tangentKrok, _musKrok;
        private Thread? _trad;
        private uint _tradId;
        private RadataFonster? _fonster;

        // Bara på knappens tråd
        private bool _nere;
        private uint _nedTid, _uppTid;
        // Senaste händelsen av varje slag som lyssnaren respektive rådatan såg (Windows tid i ms)
        private uint _krokNed, _krokUpp, _radNed, _radUpp;
        private bool _kontrollVantar;

        public Knappen(TriggerMode lage)
        {
            _lage = lage;
            _tangentProc = TangentKrok;
            _musProc = MusKrok;
        }

        public TriggerMode Lage
        {
            get => _lage;
            set => _lage = value;
        }

        /// <summary>Startar knappens tråd. Falskt om Windows inte lät Diktera lyssna alls.</summary>
        public bool Starta()
        {
            using var klar = new ManualResetEventSlim();
            bool ok = false;
            _trad = new Thread(() =>
            {
                SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_TIME_CRITICAL);
                _tradId = GetCurrentThreadId();
                _nedTid = _uppTid = _krokNed = _krokUpp = _radNed = _radUpp = (uint)Environment.TickCount;
                ok = Kroka();
                _fonster = new RadataFonster(this);
                klar.Set();
                while (GetMessage(out MSG m, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref m);
                    DispatchMessage(ref m);
                }
                Avkroka();
                _fonster.DestroyHandle();
            })
            { IsBackground = true, Name = "Diktera knappen" };
            _trad.SetApartmentState(ApartmentState.STA);
            _trad.Start();
            klar.Wait();
            return ok;
        }

        private bool Kroka()
        {
            IntPtr hMod = GetModuleHandle(null);
            _tangentKrok = SetWindowsHookEx(WH_KEYBOARD_LL, _tangentProc, hMod, 0);
            _musKrok = SetWindowsHookEx(WH_MOUSE_LL, _musProc, hMod, 0);
            return _tangentKrok != IntPtr.Zero || _musKrok != IntPtr.Zero;
        }

        private void Avkroka()
        {
            if (_tangentKrok != IntPtr.Zero) { UnhookWindowsHookEx(_tangentKrok); _tangentKrok = IntPtr.Zero; }
            if (_musKrok != IntPtr.Zero) { UnhookWindowsHookEx(_musKrok); _musKrok = IntPtr.Zero; }
        }

        /// <summary>Trycket eller släppet, från lyssnaren eller rådatan, vilken som kommer först.</summary>
        private void Hantera(bool ned, uint tid, bool franKroken)
        {
            if (franKroken) { if (ned) _krokNed = tid; else _krokUpp = tid; }
            else
            {
                if (ned) _radNed = tid; else _radUpp = tid;
                // Om en stund: såg lyssnaren samma händelse? (Rådatan kommer före lyssnaren för musen, efter för tangenter.)
                if (!_kontrollVantar && _fonster != null)
                {
                    _kontrollVantar = true;
                    SetTimer(_fonster.Handle, (IntPtr)1, KONTROLL_MS, IntPtr.Zero);
                }
            }
            if (ned)
            {
                if (_nere) return; // tangenten upprepar sig medan den hålls in, eller den andra vägen var först
                _nere = true;
                _nedTid = tid;
                Ned?.Invoke();
            }
            else
            {
                if (!_nere) return;
                _nere = false;
                _uppTid = tid;
                Upp?.Invoke();
            }
        }

        /// <summary>
        /// Lyssnaren missade en händelse som rådatan såg: Windows hann inte vänta på den, eller har tagit bort den.
        /// Koppla in den igen, så att nästa tryck når inte appen.
        /// </summary>
        private void Kontrollera()
        {
            _kontrollVantar = false;
            if (_fonster != null) KillTimer(_fonster.Handle, (IntPtr)1);
            string? missad = (int)(_radNed - _krokNed) > MARGINAL_MS ? "trycket"
                : (int)(_radUpp - _krokUpp) > MARGINAL_MS ? "släppet" : null;
            if (missad == null) return;
            Avkroka();
            bool ok = Kroka();
            _krokNed = _radNed;
            _krokUpp = _radUpp;
            Logg?.Invoke($"[KNAPP] Lyssnaren missade {missad}, rådatan tog det; lyssnaren inkopplad igen ({(ok ? "ok" : "misslyckades")}).");
        }

        private IntPtr TangentKrok(int nCode, IntPtr wParam, IntPtr lParam)
        {
            var lage = _lage;
            if (nCode >= 0 && (lage == TriggerMode.RightCtrl || lage == TriggerMode.F9))
            {
                int msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN || msg == WM_KEYUP || msg == WM_SYSKEYUP)
                {
                    var kb = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    if (kb.vkCode == (lage == TriggerMode.RightCtrl ? VK_RCONTROL : VK_F9))
                    {
                        Hantera(msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN, kb.time, franKroken: true);
                        return (IntPtr)1; // knappen når inte appen
                    }
                }
            }
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        private IntPtr MusKrok(int nCode, IntPtr wParam, IntPtr lParam)
        {
            var lage = _lage;
            if (nCode >= 0 && (lage == TriggerMode.Mouse5 || lage == TriggerMode.Mouse4))
            {
                int msg = wParam.ToInt32();
                if (msg == WM_XBUTTONDOWN || msg == WM_XBUTTONUP)
                {
                    var ms = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    int xKnapp = (int)((ms.mouseData >> 16) & 0xFFFF);
                    if (xKnapp == (lage == TriggerMode.Mouse5 ? 2 : 1))
                    {
                        Hantera(msg == WM_XBUTTONDOWN, ms.time, franKroken: true);
                        return (IntPtr)1; // webbläsaren går inte bakåt eller framåt
                    }
                }
            }
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        /// <summary>Rådata från tangentbord och mus. Kommer fram också när lyssnaren inte hann svara.</summary>
        private void Radata(IntPtr hRaw)
        {
            uint huvud = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
            uint storlek = 0;
            if (!Svar.Antal(GetRawInputData(hRaw, RID_INPUT, IntPtr.Zero, ref storlek, huvud), 0, "GetRawInputData (storleken)")) return;
            if (storlek == 0 || storlek > 1024) return;
            IntPtr buf = Marshal.AllocHGlobal((int)storlek);
            try
            {
                if (!Svar.Antal(GetRawInputData(hRaw, RID_INPUT, buf, ref storlek, huvud), storlek, "GetRawInputData")) return;
                uint typ = (uint)Marshal.ReadInt32(buf, 0);
                int d = (int)huvud;
                var lage = _lage;
                bool? ned = null;
                if (typ == RIM_TYPEKEYBOARD && (lage == TriggerMode.F9 || lage == TriggerMode.RightCtrl))
                {
                    ushort flaggor = (ushort)Marshal.ReadInt16(buf, d + 2);
                    ushort vk = (ushort)Marshal.ReadInt16(buf, d + 6);
                    bool traff = lage == TriggerMode.F9
                        ? vk == VK_F9
                        : vk == VK_RCONTROL || (vk == VK_CONTROL && (flaggor & RI_KEY_E0) != 0);
                    if (traff) ned = (flaggor & RI_KEY_BREAK) == 0;
                }
                else if (typ == RIM_TYPEMOUSE && (lage == TriggerMode.Mouse5 || lage == TriggerMode.Mouse4))
                {
                    ushort knappar = (ushort)Marshal.ReadInt16(buf, d + 4);
                    ushort nedFlagga = lage == TriggerMode.Mouse5 ? RI_MOUSE_BUTTON_5_DOWN : RI_MOUSE_BUTTON_4_DOWN;
                    ushort uppFlagga = lage == TriggerMode.Mouse5 ? RI_MOUSE_BUTTON_5_UP : RI_MOUSE_BUTTON_4_UP;
                    if ((knappar & uppFlagga) != 0) ned = false;
                    else if ((knappar & nedFlagga) != 0) ned = true;
                }
                if (ned == null) return;

                uint tid = (uint)GetMessageTime();
                // Rådata som hör till ett tryck lyssnaren redan hanterat räknas inte: Windows lämnar rådatan efter
                // lyssnaren, och ett snabbt tryck kan vara släppt innan rådatan för trycket kommer fram.
                if (ned == false && _nere && (int)(tid - _nedTid) < 0) return;
                if (ned == true && !_nere && (int)(tid - _uppTid) <= 0) return;
                Hantera(ned.Value, tid, franKroken: false);
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }

        public void Dispose()
        {
            if (_trad != null && _tradId != 0)
            {
                PostThreadMessage(_tradId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                _trad.Join(1000);
            }
        }

        /// <summary>Ett osynligt fönster på knappens tråd som tar emot rådatan, också när en annan app har fokus.</summary>
        private sealed class RadataFonster : NativeWindow
        {
            private readonly Knappen _knappen;

            public RadataFonster(Knappen knappen)
            {
                _knappen = knappen;
                CreateHandle(new CreateParams { Parent = (IntPtr)(-3) }); // HWND_MESSAGE
                var enheter = new[]
                {
                    new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 6, dwFlags = RIDEV_INPUTSINK, hwndTarget = Handle }, // tangentbord
                    new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 2, dwFlags = RIDEV_INPUTSINK, hwndTarget = Handle }, // mus
                };
                if (!RegisterRawInputDevices(enheter, 2, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
                    _knappen.Logg?.Invoke("[KNAPP] Rådatan gick inte att slå på: " + Marshal.GetLastWin32Error());
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_INPUT)
                {
                    try { _knappen.Radata(m.LParam); }
                    catch (InvalidOperationException e) { Diktera.Karna.Logg.Fel("Rådatan från knappen", e); }
                }
                else if (m.Msg == WM_TIMER)
                {
                    _knappen.Kontrollera();
                    return;
                }
                base.WndProc(ref m);
            }
        }
    }
}

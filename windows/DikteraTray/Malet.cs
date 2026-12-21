using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>
    /// Fönstret där markören senast stod i en vanlig app. När man klickar på ikonen vid klockan blir
    /// Aktivitetsfältet och sedan menyn förgrund, så Windows egen förgrund pekar inte längre på appen man skrev i.
    /// Windows meddelar varje byte av förgrund (SetWinEventHook); Aktivitetsfältet, Start och Dikteras egna fönster
    /// räknas inte. Windows meddelar inte alla byten (i provet kom inget när man klickade i ett annat programs fönster),
    /// så förgrunden läses också fyra gånger i sekunden. En diktering ur menyn skrivs in där: fönstret tas fram igen
    /// och markören står kvar där den stod.
    /// </summary>
    // CA2216: UnhookWinEvent måste köras på tråden som satte kroken, vilket en finalizer inte kan; den försvinner med processen (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2216)
    internal sealed class Malet : IDisposable
    {
        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, WINEVENT_OUTOFCONTEXT = 0;
        private const int SW_RESTORE = 9;

        // Aktivitetsfältet, fältet vid klockan med dess överflöde, Start, sökningen och Alt+Tab
        private static readonly string[] Skal =
        {
            "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
            "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskSwitcherWnd",
            "ForegroundStaging", "Progman", "WorkerW"
        };

        private delegate void WinEventDelegate(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint tid);
        private readonly WinEventDelegate _ombud; // hålls kvar, annars städar skräpsamlaren bort det Windows anropar
        private readonly IntPtr _hook;
        private readonly int _egenPid = Environment.ProcessId;
        private readonly System.Windows.Forms.Timer _koll = new System.Windows.Forms.Timer { Interval = 250 };
        private IntPtr _sett; // förgrunden senast den lästes

        public IntPtr Fonster { get; private set; }

        /// <summary>Varje byte av förgrund: fönstret, dess klass och om det räknas (för loggen i provläget).</summary>
        public event Action<IntPtr, string, bool>? Bytt;

        /// <summary>Skapas på UI-tråden (meddelandena kommer via dess meddelandeslinga).</summary>
        public Malet()
        {
            _ombud = (_, _, hwnd, _, _, _, _) => Notera(hwnd);
            _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _ombud, 0, 0, WINEVENT_OUTOFCONTEXT);
            Notera(GetForegroundWindow());
            _koll.Tick += (_, _) => Notera(GetForegroundWindow());
            _koll.Start();
        }

        private void Notera(IntPtr hwnd)
        {
            if (hwnd == _sett) return;
            _sett = hwnd;
            var buf = new char[128];
            int langd = hwnd == IntPtr.Zero ? 0 : GetClassName(hwnd, buf, buf.Length);
            if (hwnd != IntPtr.Zero) Svar.InteNoll(langd, "GetClassName", Marshal.GetLastPInvokeError());
            string klass = new string(buf, 0, Math.Clamp(langd, 0, buf.Length));
            bool raknas = Raknas(hwnd, klass);
            if (raknas) Fonster = hwnd;
            Bytt?.Invoke(hwnd, klass, raknas);
        }

        private bool Raknas(IntPtr hwnd, string klass)
        {
            if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd)) return false;
            if (!Svar.InteNoll(GetWindowThreadProcessId(hwnd, out uint pid), "GetWindowThreadProcessId", Marshal.GetLastPInvokeError())) return false;
            if (pid == (uint)_egenPid) return false;
            return Array.IndexOf(Skal, klass) < 0;
        }

        /// <summary>Tar fram appen igen. False om fönstret är stängt.</summary>
        public bool TaFram()
        {
            var f = Fonster;
            if (f == IntPtr.Zero || !IsWindow(f)) return false;
            if (IsIconic(f)) ShowWindow(f, SW_RESTORE);
            SetForegroundWindow(f);
            return true;
        }

        /// <summary>Är appen förgrund igen (högst <paramref name="ms"/> ms väntan)?</summary>
        public bool VantaPa(int ms)
        {
            var klocka = Stopwatch.StartNew();
            while (klocka.ElapsedMilliseconds < ms)
            {
                if (GetForegroundWindow() == Fonster) return true;
                System.Threading.Thread.Sleep(15);
            }
            return GetForegroundWindow() == Fonster;
        }

        public void Dispose()
        {
            _koll.Dispose();
            if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        }

        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventDelegate ombud, uint pid, uint tid, uint flaggor);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] [DllImport("user32.dll", SetLastError = true)] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern int GetClassName(IntPtr hwnd, char[] namn, int max);
    }
}

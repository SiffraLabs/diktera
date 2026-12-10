using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DikteraTray
{
    public enum TriggerMode
    {
        Mouse5,
        Mouse4,
        RightCtrl,
        F9
    }

    public sealed class AppConfig
    {
        public string Trigger { get; set; } = "Mouse5";
        public string MicName { get; set; } = "";
        public string ServerUrl { get; set; } = "ws://127.0.0.1:8765";
        public bool VisaBaren { get; set; } = true;
        public string OrdDatum { get; set; } = "";
        public int OrdIDag { get; set; }
    }

    public sealed class TrayDictationApp : IDisposable
    {
        // --- Win32 Constants ---
        private const int WH_KEYBOARD_LL = 13;
        private const int WH_MOUSE_LL = 14;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const int WM_XBUTTONDOWN = 0x020B;
        private const int WM_XBUTTONUP = 0x020C;

        private const int VK_RCONTROL = 0xA3;
        private const int VK_F9 = 0x78;
        private const ushort VK_RETURN = 0x0D;

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;

        private const uint CALLBACK_FUNCTION = 0x00030000;
        private const uint WIM_DATA = 0x3C0;
        private const int WAVE_MAPPER = -1;
        private const int SAMPLE_RATE = 16000;
        private const int CHUNK_MS = 100;
        private const int CHUNK_BYTES = SAMPLE_RATE * 2 * CHUNK_MS / 1000;
        private const int NUM_BUFFERS = 6;

        private const string AUTOSTART_REG_PATH = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AUTOSTART_VALUE_NAME = "Diktera";

        // --- Win32 Structs ---
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x; public int y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WAVEINCAPS
        {
            public ushort wMid;
            public ushort wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szPname;
            public uint dwFormats;
            public ushort wChannels;
            public ushort wReserved1;
        }

        // --- Delegates ---
        private delegate IntPtr LowLevelHookProc(int nCode, IntPtr wParam, IntPtr lParam);
        private delegate void WaveInProc(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

        // --- P/Invoke ---
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelHookProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("winmm.dll")]
        private static extern uint waveInGetNumDevs();

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern uint waveInGetDevCaps(IntPtr uDeviceID, out WAVEINCAPS pwic, uint cbwic);

        [DllImport("winmm.dll")]
        private static extern uint waveInOpen(out IntPtr hWaveIn, int uDeviceID, ref WAVEFORMATEX lpFormat, WaveInProc dwCallback, IntPtr dwInstance, uint dwFlags);

        [DllImport("winmm.dll")]
        private static extern uint waveInPrepareHeader(IntPtr hWaveIn, IntPtr lpWaveInHdr, uint uSize);

        [DllImport("winmm.dll")]
        private static extern uint waveInUnprepareHeader(IntPtr hWaveIn, IntPtr lpWaveInHdr, uint uSize);

        [DllImport("winmm.dll")]
        private static extern uint waveInAddBuffer(IntPtr hWaveIn, IntPtr lpWaveInHdr, uint uSize);

        [DllImport("winmm.dll")]
        private static extern uint waveInStart(IntPtr hWaveIn);

        [DllImport("winmm.dll")]
        private static extern uint waveInStop(IntPtr hWaveIn);

        [DllImport("winmm.dll")]
        private static extern uint waveInReset(IntPtr hWaveIn);

        [DllImport("winmm.dll")]
        private static extern uint waveInClose(IntPtr hWaveIn);

        // --- Paths ---
        private readonly string _appDataDir;
        private readonly string _configPath;
        private readonly string _logPath;
        private readonly string _replacementsPath;
        private readonly AppConfig _config;

        // --- State ---
        private volatile TriggerMode _triggerMode = TriggerMode.Mouse5;
        private int _micDeviceId = WAVE_MAPPER;
        private string _micName = "Standardmikrofon";
        private Process? _serverProcess;

        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly ConcurrentQueue<object> _sendQueue = new ConcurrentQueue<object>();
        private readonly SemaphoreSlim _sendSignal = new SemaphoreSlim(0);
        private readonly object _logLock = new object();
        private readonly object _audioLock = new object();

        private readonly LowLevelHookProc _mouseProc;
        private readonly LowLevelHookProc _kbdProc;
        private readonly WaveInProc _waveProc;
        private IntPtr _mouseHookId = IntPtr.Zero;
        private IntPtr _kbdHookId = IntPtr.Zero;

        private volatile bool _isRecording;
        private volatile bool _isConnected;
        private IntPtr _hWaveIn = IntPtr.Zero;
        private IntPtr[]? _hdrPtrs;
        private IntPtr[]? _bufPtrs;

        // --- Tray UI ---
        private NotifyIcon? _tray;
        private ToolStripMenuItem? _statusItem;
        private ToolStripMenuItem? _micMenu;
        private readonly Dictionary<TriggerMode, ToolStripMenuItem> _triggerItems = new Dictionary<TriggerMode, ToolStripMenuItem>();
        private Icon? _iconGray;
        private Icon? _iconGreen;
        private Icon? _iconRed;
        private SynchronizationContext? _uiCtx;
        private ContextMenuStrip? _menu;
        private Cellen? _cellen;
        private Baren? _baren;
        private System.Windows.Forms.Timer? _barTimer;
        private DateTime _inspelningStart;
        private readonly float[] _nivaer = new float[Baren.Staplar];
        private readonly ConcurrentQueue<float> _nyaNivaer = new ConcurrentQueue<float>();
        private bool _forstaStart;
        private readonly bool _visaCellen;

        // Provläge: DIKTERA_LJUDFIL pekar på en wav-fil (16 kHz, mono, 16 bit) som spelas i stället för mikrofonen.
        private readonly string? _ljudfil = Environment.GetEnvironmentVariable("DIKTERA_LJUDFIL");
        private CancellationTokenSource? _filCts;

        public TrayDictationApp(bool visaCellen = false)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            _appDataDir = Path.Combine(appData, "Diktera");
            _configPath = Path.Combine(_appDataDir, "config.json");
            _logPath = Path.Combine(_appDataDir, "diktera.log");
            _replacementsPath = Path.Combine(_appDataDir, "replacements.json");

            Directory.CreateDirectory(_appDataDir);
            FlyttaFranDiktoFlow(Path.Combine(appData, "DiktoFlow"));
            _forstaStart = !File.Exists(_configPath);
            _visaCellen = visaCellen;
            try { File.WriteAllText(_logPath, "", Encoding.UTF8); } catch { }

            _config = LoadConfig();
            if (Enum.TryParse<TriggerMode>(_config.Trigger, true, out var parsedMode))
            {
                _triggerMode = parsedMode;
            }

            _mouseProc = MouseHookCallback;
            _kbdProc = KeyboardHookCallback;
            _waveProc = OnWaveInCallback;

            EnsureDefaultReplacements();
            SelectMicrophoneByName(_config.MicName);
        }

        /// <summary>Inställningar och ordlista från DiktoFlow 0.1.0 följer med till Diktera.</summary>
        private void FlyttaFranDiktoFlow(string gammal)
        {
            foreach (string fil in new[] { "config.json", "replacements.json" })
            {
                try
                {
                    string fran = Path.Combine(gammal, fil), till = Path.Combine(_appDataDir, fil);
                    if (File.Exists(fran) && !File.Exists(till)) File.Copy(fran, till);
                }
                catch { }
            }
        }

        private AppConfig LoadConfig()
        {
            try
            {
                if (File.Exists(_configPath))
                {
                    string json = File.ReadAllText(_configPath, Encoding.UTF8);
                    var cfg = JsonSerializer.Deserialize<AppConfig>(json);
                    if (cfg != null) return cfg;
                }
            }
            catch { }
            return new AppConfig();
        }

        private void SaveConfig()
        {
            try
            {
                _config.Trigger = _triggerMode.ToString();
                _config.MicName = _micDeviceId == WAVE_MAPPER ? "" : _micName;
                string json = JsonSerializer.Serialize(_config, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_configPath, json, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Log("[FEL] Kunde inte spara config.json: " + ex.Message);
            }
        }

        private void EnsureDefaultReplacements()
        {
            if (File.Exists(_replacementsPath)) return;
            try
            {
                string starter = "{\r\n  \"SAAS\": \"SaaS\",\r\n  \"Siffra Labs\": \"SiffraLabs\"\r\n}\r\n";
                File.WriteAllText(_replacementsPath, starter, Encoding.UTF8);
            }
            catch { }
        }

        private void Log(string msg)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + " " + msg;
            lock (_logLock)
            {
                try { File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8); } catch { }
            }
        }

        private void UpdateTrayState(string? statusText)
        {
            if (_uiCtx == null || _tray == null) return;
            _uiCtx.Post(_ =>
            {
                if (_tray == null) return;
                if (_isRecording)
                {
                    _tray.Icon = _iconRed;
                    _tray.Text = "Diktera: Spelar in…";
                }
                else if (_isConnected)
                {
                    _tray.Icon = _iconGreen;
                    string tip = "Diktera: Redo (" + _micName + ")";
                    _tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
                }
                else
                {
                    _tray.Icon = _iconGray;
                    _tray.Text = "Diktera: Laddar den svenska modellen…";
                }
                _cellen?.Uppdatera(CellensData());
                if (_statusItem != null && !string.IsNullOrEmpty(statusText))
                {
                    _statusItem.Text = statusText;
                }
            }, null);
        }

        private static string TangentNamn(TriggerMode m) => m switch
        {
            TriggerMode.Mouse5 => "Mus 5",
            TriggerMode.Mouse4 => "Mus 4",
            TriggerMode.RightCtrl => "Höger Ctrl",
            _ => "F9",
        };

        private CellData CellensData()
        {
            var (lage, prick) = _isRecording ? ("Spelar in", Utseende.PrickSpelar)
                : _isConnected ? ("Redo", Utseende.PrickRedo)
                : ("Laddar", Utseende.PrickLaddar);
            int ord = _config.OrdDatum == DateTime.Today.ToString("yyyy-MM-dd") ? _config.OrdIDag : 0;
            string ordText = ord.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("sv-SE")) + " ord";
            return new CellData(lage, prick, TangentNamn(_triggerMode), _micName, ordText);
        }

        private void RaknaOrd(string text)
        {
            int antal = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            if (antal == 0) return;
            string idag = DateTime.Today.ToString("yyyy-MM-dd");
            if (_config.OrdDatum != idag) { _config.OrdDatum = idag; _config.OrdIDag = 0; }
            _config.OrdIDag += antal;
        }

        private void VaxlaCellen()
        {
            if (_cellen == null) return;
            if (_cellen.Visible) { _cellen.Stang(); return; }
            // Ett klick på ikonen medan Cellen är öppen stänger den först (fokus försvinner); öppna inte igen direkt.
            if ((DateTime.UtcNow - _cellen.StangdesSenast).TotalMilliseconds < 300) return;
            _cellen.Uppdatera(CellensData());
            _cellen.Oppna();
        }

        private void OppnaOrdlista()
        {
            EnsureDefaultReplacements();
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{_replacementsPath}\"") { UseShellExecute = true });
        }

        private List<(int Id, string Name)> ListMicrophones()
        {
            var result = new List<(int, string)>();
            uint count = waveInGetNumDevs();
            uint capsSize = (uint)Marshal.SizeOf(typeof(WAVEINCAPS));
            for (int i = 0; i < (int)count; i++)
            {
                if (waveInGetDevCaps((IntPtr)i, out WAVEINCAPS caps, capsSize) == 0 && !string.IsNullOrWhiteSpace(caps.szPname))
                {
                    result.Add((i, caps.szPname.Trim()));
                }
            }
            return result;
        }

        private void SelectMicrophoneByName(string? preferredName)
        {
            if (!string.IsNullOrWhiteSpace(preferredName))
            {
                foreach (var mic in ListMicrophones())
                {
                    if (mic.Name.Equals(preferredName, StringComparison.OrdinalIgnoreCase))
                    {
                        _micDeviceId = mic.Id;
                        _micName = mic.Name;
                        return;
                    }
                }
            }
            _micDeviceId = WAVE_MAPPER;
            _micName = "Standardmikrofon";
        }

        private void PopulateMicMenu()
        {
            if (_micMenu == null) return;
            _micMenu.DropDownItems.Clear();

            var defItem = new ToolStripMenuItem("Standardmikrofon (Windows)")
            {
                Checked = (_micDeviceId == WAVE_MAPPER)
            };
            defItem.Click += (_, _) =>
            {
                _micDeviceId = WAVE_MAPPER;
                _micName = "Standardmikrofon";
                SaveConfig();
                PopulateMicMenu();
                UpdateTrayState(null);
                Log("[CFG] Mikrofon -> Standardmikrofon");
            };
            _micMenu.DropDownItems.Add(defItem);

            foreach (var mic in ListMicrophones())
            {
                int id = mic.Id;
                string name = mic.Name;
                var item = new ToolStripMenuItem(name) { Checked = (_micDeviceId == id) };
                item.Click += (_, _) =>
                {
                    _micDeviceId = id;
                    _micName = name;
                    SaveConfig();
                    PopulateMicMenu();
                    UpdateTrayState(null);
                    Log("[CFG] Mikrofon -> " + name);
                };
                _micMenu.DropDownItems.Add(item);
            }
        }

        private static bool IsPortListening(int port)
        {
            try
            {
                using var tcp = new TcpClient();
                var iar = tcp.BeginConnect("127.0.0.1", port, null, null);
                if (iar.AsyncWaitHandle.WaitOne(200, false))
                {
                    tcp.EndConnect(iar);
                    return true;
                }
            }
            catch { }
            return false;
        }

        private string? FindServerExecutable()
        {
            string exeDir = AppContext.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(exeDir, "server", "diktera-server.exe"),
                Path.Combine(exeDir, "diktera-server.exe"),
            };
            foreach (string path in candidates)
            {
                if (File.Exists(path)) return path;
            }
            return null;
        }

        private int ServerPort()
        {
            try { return new Uri(_config.ServerUrl).Port; } catch { return 8765; }
        }

        private void EnsureLocalServerStarted()
        {
            int port = ServerPort();
            if (IsPortListening(port))
            {
                Log("[SYS] Server lyssnar redan på port " + port + ".");
                return;
            }

            string? serverExe = FindServerExecutable();
            if (serverExe == null)
            {
                Log("[SYS] Hittade ingen lokal diktera-server.exe, ansluter till " + _config.ServerUrl);
                return;
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = serverExe,
                    Arguments = $"--port {port} --replacements \"{_replacementsPath}\"",
                    WorkingDirectory = Path.GetDirectoryName(serverExe) ?? AppContext.BaseDirectory,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                _serverProcess = Process.Start(psi);
                Log("[SYS] Startade lokal server: " + serverExe);
            }
            catch (Exception ex)
            {
                Log("[FEL] Kunde inte starta lokal server: " + ex.Message);
            }
        }

        private void RestartServer()
        {
            Task.Run(() =>
            {
                UpdateTrayState("Startar om server...");
                StopOwnedServer();
                Thread.Sleep(500);
                EnsureLocalServerStarted();
            });
        }

        private void StopOwnedServer()
        {
            try
            {
                if (_serverProcess != null && !_serverProcess.HasExited)
                {
                    _serverProcess.Kill(entireProcessTree: true);
                    _serverProcess.WaitForExit(2000);
                }
            }
            catch { }
            finally
            {
                _serverProcess?.Dispose();
                _serverProcess = null;
            }
        }

        private static bool IsAutostartEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(AUTOSTART_REG_PATH, false);
                return key?.GetValue(AUTOSTART_VALUE_NAME) != null;
            }
            catch { return false; }
        }

        private static void SetAutostart(bool enabled)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(AUTOSTART_REG_PATH, true);
                if (key == null) return;
                if (enabled)
                {
                    string exePath = Environment.ProcessPath ?? Application.ExecutablePath;
                    key.SetValue(AUTOSTART_VALUE_NAME, $"\"{exePath}\"");
                }
                else
                {
                    key.DeleteValue(AUTOSTART_VALUE_NAME, false);
                }
            }
            catch { }
        }

        private void SelectTrigger(TriggerMode mode)
        {
            _triggerMode = mode;
            foreach (var kv in _triggerItems)
            {
                kv.Value.Checked = (kv.Key == mode);
            }
            SaveConfig();
            UpdateTrayState(null);
            Log("[CFG] Push-to-talk -> " + mode);
        }

        public void Run()
        {
            _uiCtx = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(_uiCtx);

            var ikonStorlek = SystemInformation.SmallIconSize.Width;
            _iconGray = Utseende.Ikon("falt-laddar.ico", ikonStorlek);
            _iconGreen = Utseende.Ikon("falt-klar.ico", ikonStorlek);
            _iconRed = Utseende.Ikon("falt-spelar.ico", ikonStorlek);

            var menu = new ContextMenuStrip();
            _menu = menu;
            _statusItem = new ToolStripMenuItem("Laddar den svenska modellen…") { Enabled = false };

            _micMenu = new ToolStripMenuItem("Mikrofon");
            _micMenu.DropDownOpening += (_, _) => PopulateMicMenu();
            PopulateMicMenu();

            var triggerMenu = new ToolStripMenuItem("Push-to-talk-knapp");
            AddTriggerMenuItem(triggerMenu, TriggerMode.Mouse5, "Mus sidoknapp: Framåt (Mouse5)");
            AddTriggerMenuItem(triggerMenu, TriggerMode.Mouse4, "Mus sidoknapp: Bakåt (Mouse4)");
            AddTriggerMenuItem(triggerMenu, TriggerMode.RightCtrl, "Tangentbord: Höger Ctrl");
            AddTriggerMenuItem(triggerMenu, TriggerMode.F9, "Tangentbord: F9");

            var dictItem = new ToolStripMenuItem("Öppna ordlista (replacements.json)");
            dictItem.Click += (_, _) => OppnaOrdlista();

            var barItem = new ToolStripMenuItem("Visa baren medan du pratar")
            {
                CheckOnClick = true,
                Checked = _config.VisaBaren
            };
            barItem.Click += (_, _) =>
            {
                _config.VisaBaren = barItem.Checked;
                SaveConfig();
                Log("[CFG] Baren -> " + (_config.VisaBaren ? "på" : "av"));
            };

            var autostartItem = new ToolStripMenuItem("Starta med Windows")
            {
                CheckOnClick = true,
                Checked = IsAutostartEnabled()
            };
            autostartItem.Click += (_, _) => SetAutostart(autostartItem.Checked);

            var restartItem = new ToolStripMenuItem("Starta om server");
            restartItem.Click += (_, _) => RestartServer();

            var logItem = new ToolStripMenuItem("Visa logg");
            logItem.Click += (_, _) =>
            {
                Process.Start(new ProcessStartInfo("notepad.exe", $"\"{_logPath}\"") { UseShellExecute = true });
            };

            var aboutItem = new ToolStripMenuItem("Diktera av SiffraLabs (GitHub)");
            aboutItem.Click += (_, _) =>
            {
                Process.Start(new ProcessStartInfo("https://github.com/SiffraLabs/diktera") { UseShellExecute = true });
            };

            var exitItem = new ToolStripMenuItem("Avsluta");
            exitItem.Click += (_, _) =>
            {
                _cts.Cancel();
                Application.Exit();
            };

            menu.Items.Add(_statusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(triggerMenu);
            menu.Items.Add(_micMenu);
            menu.Items.Add(dictItem);
            menu.Items.Add(barItem);
            menu.Items.Add(autostartItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(restartItem);
            menu.Items.Add(logItem);
            menu.Items.Add(aboutItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            _tray = new NotifyIcon
            {
                Icon = _iconGray,
                Text = "Diktera: Startar…",
                ContextMenuStrip = menu,
                Visible = true
            };
            _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) VaxlaCellen(); };

            _cellen = new Cellen(CellensData());
            _cellen.OrdlistaKlickad += OppnaOrdlista;
            _cellen.InstallningarKlickad += punkt => menu.Show(punkt);
            _baren = new Baren();
            _barTimer = new System.Windows.Forms.Timer { Interval = 50 };
            _barTimer.Tick += (_, _) => RitaBaren();

            using (var curProcess = Process.GetCurrentProcess())
            using (var curModule = curProcess.MainModule)
            {
                IntPtr hMod = GetModuleHandle(curModule?.ModuleName);
                _mouseHookId = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hMod, 0);
                _kbdHookId = SetWindowsHookEx(WH_KEYBOARD_LL, _kbdProc, hMod, 0);
            }

            if (_mouseHookId == IntPtr.Zero && _kbdHookId == IntPtr.Zero)
            {
                Log("[FEL] Kunde inte installera globala hooks.");
                MessageBox.Show("Kunde inte installera globala tangent-/mushooks.", "Diktera", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            EnsureLocalServerStarted();
            Log("[SYS] Diktera startad. Trigger=" + _triggerMode + ", Mik=" + _micName + (_ljudfil != null ? ", ljudfil=" + _ljudfil : ""));
            Task.Run(() => WebSocketLoopAsync(_cts.Token));

            // Första gången: visa Cellen en gång, så att man ser var Diktera bor. Annars syns bara ikonen vid klockan.
            if (_forstaStart) SaveConfig();
            if (_forstaStart || _visaCellen) _uiCtx.Post(_ => _cellen?.Oppna(), null);

            Application.Run();
        }

        private void AddTriggerMenuItem(ToolStripMenuItem parent, TriggerMode mode, string label)
        {
            var item = new ToolStripMenuItem(label) { Checked = (_triggerMode == mode) };
            item.Click += (_, _) => SelectTrigger(mode);
            _triggerItems[mode] = item;
            parent.DropDownItems.Add(item);
        }

        private void BeginPushToTalk()
        {
            if (_isRecording) return;
            _isRecording = true;
            UpdateTrayState("Spelar in…");
            _uiCtx?.Post(_ => StartaBaren(), null);
            Task.Run(StartRecording);
        }

        private void EndPushToTalk()
        {
            if (!_isRecording) return;
            _isRecording = false;
            UpdateTrayState("Redo");
            _uiCtx?.Post(_ => StoppaBaren(), null);
            Task.Run(() =>
            {
                Thread.Sleep(180);
                StopRecording();
            });
        }

        private void StartaBaren()
        {
            if (!_config.VisaBaren || _baren == null || _barTimer == null) return;
            Array.Clear(_nivaer, 0, _nivaer.Length);
            while (_nyaNivaer.TryDequeue(out _)) { }
            _inspelningStart = DateTime.UtcNow;
            _toppDb = -30;
            RitaBaren();
            _barTimer.Start();
        }

        private void StoppaBaren()
        {
            _barTimer?.Stop();
            _baren?.Hide();
            SaveConfig(); // dagens ord
        }

        private void RitaBaren()
        {
            if (_baren == null) return;
            while (_nyaNivaer.TryDequeue(out float n))
            {
                Array.Copy(_nivaer, 1, _nivaer, 0, _nivaer.Length - 1);
                _nivaer[_nivaer.Length - 1] = n;
            }
            _baren.Visa(_nivaer, DateTime.UtcNow - _inspelningStart, TangentNamn(_triggerMode));
        }

        private double _toppDb = -30;

        /// <summary>
        /// Ljudnivån i två halvor per bit (20 per sekund). Skalan följer talets egen topp (sjunker sakta, högst −40 dB),
        /// så att vågen varierar som i skissen oavsett mikrofonens nivå: 30 dB under toppen är tyst, toppen är full höjd.
        /// </summary>
        private void MatNiva(byte[] pcm)
        {
            int prov = pcm.Length / 2;
            if (prov == 0) return;
            int halv = Math.Max(1, prov / 2);
            for (int start = 0; start < prov; start += halv)
            {
                int slut = Math.Min(prov, start + halv);
                double summa = 0;
                for (int i = start; i < slut; i++)
                {
                    double v = BitConverter.ToInt16(pcm, i * 2) / 32768.0;
                    summa += v * v;
                }
                double rms = Math.Sqrt(summa / Math.Max(1, slut - start));
                double db = 20 * Math.Log10(Math.Max(rms, 1e-6));
                _toppDb = Math.Max(Math.Max(db, _toppDb - 0.4), -40);
                double lin = Math.Clamp((db - (_toppDb - 30)) / 30, 0, 1);
                _nyaNivaer.Enqueue((float)(lin * lin));
            }
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && (_triggerMode == TriggerMode.Mouse5 || _triggerMode == TriggerMode.Mouse4))
            {
                int msg = wParam.ToInt32();
                if (msg == WM_XBUTTONDOWN || msg == WM_XBUTTONUP)
                {
                    var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    int xButton = (int)((hookStruct.mouseData >> 16) & 0xFFFF);
                    int target = _triggerMode == TriggerMode.Mouse5 ? 2 : 1;
                    if (xButton == target)
                    {
                        if (msg == WM_XBUTTONDOWN) BeginPushToTalk();
                        else EndPushToTalk();
                        return (IntPtr)1;
                    }
                }
            }
            return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && (_triggerMode == TriggerMode.RightCtrl || _triggerMode == TriggerMode.F9))
            {
                int msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN || msg == WM_KEYUP || msg == WM_SYSKEYUP)
                {
                    var kb = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    uint targetVk = _triggerMode == TriggerMode.RightCtrl ? (uint)VK_RCONTROL : (uint)VK_F9;
                    if (kb.vkCode == targetVk)
                    {
                        if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) BeginPushToTalk();
                        else EndPushToTalk();
                        return (IntPtr)1;
                    }
                }
            }
            return CallNextHookEx(_kbdHookId, nCode, wParam, lParam);
        }

        private void EnqueueControl(string json)
        {
            _sendQueue.Enqueue(json);
            _sendSignal.Release();
        }

        private void EnqueueAudio(byte[] pcm)
        {
            _sendQueue.Enqueue(pcm);
            _sendSignal.Release();
            MatNiva(pcm);
        }

        private void SpelaLjudfil(CancellationToken ct)
        {
            byte[] wav;
            try { wav = File.ReadAllBytes(_ljudfil!); }
            catch (Exception ex) { Log("[FEL] Ljudfilen: " + ex.Message); return; }
            int pos = 12, data = -1, langd = 0;
            while (pos + 8 <= wav.Length)
            {
                string id = Encoding.ASCII.GetString(wav, pos, 4);
                int storlek = BitConverter.ToInt32(wav, pos + 4);
                if (id == "data") { data = pos + 8; langd = Math.Min(storlek, wav.Length - data); break; }
                pos += 8 + storlek + (storlek & 1);
            }
            if (data < 0) { Log("[FEL] Ljudfilen saknar data"); return; }
            var klocka = Stopwatch.StartNew();
            for (int bit = 0; !ct.IsCancellationRequested; bit++)
            {
                var chunk = new byte[CHUNK_BYTES];
                int fran = bit * CHUNK_BYTES;
                if (fran < langd) Array.Copy(wav, data + fran, chunk, 0, Math.Min(CHUNK_BYTES, langd - fran));
                lock (_audioLock)
                {
                    if (ct.IsCancellationRequested) return;
                    EnqueueAudio(chunk);
                }
                int vanta = (bit + 1) * CHUNK_MS - (int)klocka.ElapsedMilliseconds;
                if (vanta > 0) { try { Task.Delay(vanta, ct).Wait(); } catch { return; } }
            }
        }

        private void StartRecording()
        {
            if (_ljudfil != null)
            {
                lock (_audioLock)
                {
                    if (_filCts != null) return;
                    _filCts = new CancellationTokenSource();
                    EnqueueControl("{\"type\":\"start\"}");
                    var token = _filCts.Token;
                    Task.Run(() => SpelaLjudfil(token));
                    Log("[MIC] Spelar upp ljudfil...");
                }
                return;
            }
            lock (_audioLock)
            {
                if (_hWaveIn != IntPtr.Zero) return;
                var fmt = new WAVEFORMATEX
                {
                    wFormatTag = 1,
                    nChannels = 1,
                    nSamplesPerSec = SAMPLE_RATE,
                    wBitsPerSample = 16,
                    nBlockAlign = 2,
                    nAvgBytesPerSec = SAMPLE_RATE * 2,
                    cbSize = 0
                };

                uint res = waveInOpen(out _hWaveIn, _micDeviceId, ref fmt, _waveProc, IntPtr.Zero, CALLBACK_FUNCTION);
                if (res != 0)
                {
                    Log("[FEL] waveInOpen kod " + res);
                    _isRecording = false;
                    UpdateTrayState("Mikrofonfel (" + res + ")");
                    return;
                }

                EnqueueControl("{\"type\":\"start\"}");
                uint hdrSize = (uint)Marshal.SizeOf(typeof(WAVEHDR));
                _hdrPtrs = new IntPtr[NUM_BUFFERS];
                _bufPtrs = new IntPtr[NUM_BUFFERS];
                for (int i = 0; i < NUM_BUFFERS; i++)
                {
                    _bufPtrs[i] = Marshal.AllocHGlobal(CHUNK_BYTES);
                    _hdrPtrs[i] = Marshal.AllocHGlobal((int)hdrSize);
                    var hdr = new WAVEHDR { lpData = _bufPtrs[i], dwBufferLength = (uint)CHUNK_BYTES };
                    Marshal.StructureToPtr(hdr, _hdrPtrs[i], false);
                    waveInPrepareHeader(_hWaveIn, _hdrPtrs[i], hdrSize);
                    waveInAddBuffer(_hWaveIn, _hdrPtrs[i], hdrSize);
                }
                waveInStart(_hWaveIn);
                Log("[MIC] Spelar in...");
            }
        }

        private void OnWaveInCallback(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2)
        {
            if (uMsg != WIM_DATA || dwParam1 == IntPtr.Zero) return;
            var hdr = Marshal.PtrToStructure<WAVEHDR>(dwParam1);
            if (hdr.dwBytesRecorded > 0)
            {
                byte[] data = new byte[hdr.dwBytesRecorded];
                Marshal.Copy(hdr.lpData, data, 0, (int)hdr.dwBytesRecorded);
                EnqueueAudio(data);
            }
            if (_isRecording && _hWaveIn != IntPtr.Zero)
            {
                uint hdrSize = (uint)Marshal.SizeOf(typeof(WAVEHDR));
                waveInAddBuffer(_hWaveIn, dwParam1, hdrSize);
            }
        }

        private void StopRecording()
        {
            lock (_audioLock)
            {
                if (_filCts != null)
                {
                    _filCts.Cancel();
                    _filCts = null;
                    EnqueueControl("{\"type\":\"stop\"}");
                    Log("[MIC] Stopp.");
                    return;
                }
                if (_hWaveIn == IntPtr.Zero) return;
                IntPtr hwi = _hWaveIn;
                _hWaveIn = IntPtr.Zero;

                waveInStop(hwi);
                waveInReset(hwi);
                uint hdrSize = (uint)Marshal.SizeOf(typeof(WAVEHDR));
                if (_hdrPtrs != null && _bufPtrs != null)
                {
                    for (int i = 0; i < _hdrPtrs.Length; i++)
                    {
                        if (_hdrPtrs[i] != IntPtr.Zero)
                        {
                            waveInUnprepareHeader(hwi, _hdrPtrs[i], hdrSize);
                            Marshal.FreeHGlobal(_hdrPtrs[i]);
                        }
                        if (_bufPtrs[i] != IntPtr.Zero)
                        {
                            Marshal.FreeHGlobal(_bufPtrs[i]);
                        }
                    }
                }
                waveInClose(hwi);
                _hdrPtrs = null;
                _bufPtrs = null;
                EnqueueControl("{\"type\":\"stop\"}");
                Log("[MIC] Stopp.");
            }
        }

        private async Task WebSocketLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                using (var ws = new ClientWebSocket())
                {
                    try
                    {
                        await ws.ConnectAsync(new Uri(_config.ServerUrl), ct);
                        _isConnected = true;
                        Log("[WS] Ansluten.");
                        UpdateTrayState("Redo");

                        var recvTask = ReceiveLoopAsync(ws, ct);
                        var sendTask = SendLoopAsync(ws, ct);
                        await Task.WhenAny(recvTask, sendTask);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        Log("[WS] Väntar på server: " + ex.Message);
                    }
                }
                _isConnected = false;
                UpdateTrayState("Laddar svensk modell...");
                if (!ct.IsCancellationRequested)
                {
                    try { await Task.Delay(1500, ct); } catch { break; }
                }
            }
        }

        private async Task SendLoopAsync(ClientWebSocket ws, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                await _sendSignal.WaitAsync(ct);
                while (_sendQueue.TryDequeue(out object? item))
                {
                    if (ws.State != WebSocketState.Open) return;
                    if (item is string text)
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes(text);
                        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
                    }
                    else if (item is byte[] pcm)
                    {
                        await ws.SendAsync(new ArraySegment<byte>(pcm), WebSocketMessageType.Binary, true, ct);
                    }
                }
            }
        }

        private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
        {
            byte[] buf = new byte[16384];
            var sb = new StringBuilder();
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                sb.Clear();
                WebSocketReceiveResult result;
                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct);
                    if (result.MessageType == WebSocketMessageType.Close) return;
                    sb.Append(Encoding.UTF8.GetString(buf, 0, result.Count));
                } while (!result.EndOfMessage);

                try
                {
                    using var doc = JsonDocument.Parse(sb.ToString());
                    if (!doc.RootElement.TryGetProperty("type", out var typeProp)) continue;
                    string? msgType = typeProp.GetString();

                    if (msgType == "commit" && doc.RootElement.TryGetProperty("text", out var textProp))
                    {
                        string? text = textProp.GetString();
                        if (!string.IsNullOrEmpty(text))
                        {
                            Log("[TXT] " + text);
                            TypeUnicode(text);
                            RaknaOrd(text);
                            UpdateTrayState(null);
                        }
                    }
                    else if (msgType == "ready")
                    {
                        string model = doc.RootElement.TryGetProperty("model", out var m) ? (m.GetString() ?? "") : "";
                        Log("[WS] Redo: " + model);
                        UpdateTrayState("Redo (" + model + ")");
                    }
                }
                catch { }
            }
        }

        private static void TypeUnicode(string text)
        {
            var inputs = new INPUT[text.Length * 2];
            int idx = 0;
            foreach (char c in text)
            {
                if (c == '\n')
                {
                    inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = VK_RETURN } } };
                    inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = VK_RETURN, dwFlags = KEYEVENTF_KEYUP } } };
                }
                else
                {
                    inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = c, dwFlags = KEYEVENTF_UNICODE } } };
                    inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = c, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } };
                }
            }
            if (idx > 0)
            {
                SendInput((uint)idx, inputs, Marshal.SizeOf(typeof(INPUT)));
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            StopRecording();
            if (_mouseHookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHookId);
                _mouseHookId = IntPtr.Zero;
            }
            if (_kbdHookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_kbdHookId);
                _kbdHookId = IntPtr.Zero;
            }
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
                _tray = null;
            }
            SaveConfig();
            StopOwnedServer();
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // Diktera.exe --bild <mapp>: ritar Cellen och Baren som bilder (för skärmbilder och prov) och avslutar.
            if (args.Length >= 2 && args[0] == "--bild")
            {
                Bilder.Skriv(args[1]);
                return;
            }

            using var mutex = new Mutex(true, "Global\\DikteraTrayApp", out bool createdNew);
            if (!createdNew) return;

            // Diktera.exe --visa: öppnar Cellen direkt när appen startat.
            using var app = new TrayDictationApp(visaCellen: Array.IndexOf(args, "--visa") >= 0);
            app.Run();
        }
    }
}

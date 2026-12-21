using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Diktera.Karna;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace DikteraTray
{
    internal sealed class TrayDictationApp : IDisposable, IAppen
    {
        // --- Win32 Constants ---
        private const ushort VK_RETURN = 0x0D;

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;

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

        // --- P/Invoke ---
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("winmm.dll")]
        private static extern uint waveInGetNumDevs();

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern uint waveInGetDevCaps(IntPtr uDeviceID, out WAVEINCAPS pwic, uint cbwic);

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

        // CA2213: bakgrundsuppgifter kan läsa den medan appen stänger, så den släpps med processen (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2213)
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly ConcurrentQueue<object> _sendQueue = new ConcurrentQueue<object>();
        // CA2213: bakgrundsuppgifter kan läsa den medan appen stänger, så den släpps med processen (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2213)
        private readonly SemaphoreSlim _sendSignal = new SemaphoreSlim(0);
        private readonly object _logLock = new object();
        private readonly object _audioLock = new object();

        private readonly Mikrofonen.WaveInProc _waveProc;
        private Omsamplare? _omsamplare;   // laptopmikrofoner som inte tar 16 kHz mono direkt (Mikrofonen.cs)
        private MikBesked _mikBesked;      // senaste felet från mikrofonen, för Baren och mikrofonsidan
        private long _ljudBytes;           // ljud till motorn i den här inspelningen (16 kHz mono), för loggen
        // Tystnadskollen: den starkaste halva biten i inspelningen, i dBFS. Under TystDb har mikrofonen
        // inte gett något som kan vara tal (motorn skriver inget under cirka −70 dBFS), så text som ändå kommer skrivs
        // inte, och en inspelning på minst TystSek som inte gav någon text får beskedet att mikrofonen verkar avstängd.
        private const double TystDb = -70, TystSek = 1.0;
        private double _toppNu = -120;
        private double _inspeladSek;
        private Knappen? _knappen;

        private volatile bool _isRecording;
        private int _inspelningNr; // ökas vid varje tryck; ett försenat stopp gäller bara sin egen inspelning
        private volatile bool _isConnected;
        private IntPtr _hWaveIn = IntPtr.Zero;
        private IntPtr[]? _hdrPtrs;
        private IntPtr[]? _bufPtrs;

        // --- Tray UI ---
        private NotifyIcon? _tray;
        private Icon? _iconGray;
        private Icon? _iconGreen;
        private Icon? _iconRed;
        private SynchronizationContext? _uiCtx;
        private Cellen? _cellen;
        private Menyn? _menyn;
        private readonly Senaste _senaste = new Senaste(); // de senaste dikteringarna i menyn
        private List<Diktering> _menySenaste = new List<Diktering>(); // listan som menyn visar just nu
        private Malet? _malet; // appen där markören stod, dit en diktering ur menyn skrivs
        private Baren? _baren;
        private Fonstret? _fonster;
        private Valkommen? _valkommen;
        private Notis? _notis;
        private System.Windows.Forms.Timer? _barTimer;
        private System.Windows.Forms.Timer? _lagesTimer;
        private DateTime _inspelningStart;
        private bool _forstaStart;
        private readonly bool _visaCellen;
        private readonly string[] _args;

        // --- Lägena ---
        private readonly Ordlista _ordlista;
        private readonly Mikrofonprov _prov = new Mikrofonprov();
        private volatile bool _provOnskas;
        private volatile bool _spelarIn;           // en inspelning pågår verkligen (knappen nere och mikrofonen öppen)
        private volatile bool _fangadTryck;        // trycket gick till inställningarna, inte till en inspelning
        private int _sessionOrd;
        private volatile string _sessionApp = "";
        private volatile bool _skriverUt;
        private DateTime _stopSkickat;
        private bool _harVaritAnsluten;
        private DateTime _bortSedan = DateTime.MinValue;
        private volatile bool _motornStartar;
        private bool _motorFel;
        private double? _hamtning;
        private string _hamtatText = "";
        private string? _nyVersion;
        private string _nyVersionSida = "https://github.com/SiffraLabs/diktera/releases/latest";
        private Release? _release;
        private double? _uppdaterar;        // 0–1 medan den nya versionen hämtas
        private readonly StringBuilder _urklipp = new StringBuilder();
        private readonly Utmatning _utmatning; // texten ett tecken i taget i takten Jämn (Utmatning.cs)
        private const long ModellBytes = 660_000_000;

        // Provläge: DIKTERA_LJUDFIL pekar på en wav-fil (16 kHz, mono, 16 bit) som spelas i stället för mikrofonen.
        private readonly string? _ljudfil = Environment.GetEnvironmentVariable("DIKTERA_LJUDFIL");
        // CA2213: uppspelningen kan läsa den efter stoppet, så den släpps med processen (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2213)
        private CancellationTokenSource? _filCts;

        public TrayDictationApp(bool visaCellen = false, string[]? args = null)
        {
            _args = args ?? Array.Empty<string>();
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            // Provläge: DIKTERA_PROV_MAPP ger en egen mapp för inställningar och logg, så att ett prov kan köras bredvid
            // den Diktera som är installerad utan att röra den (se Program.Main för den egna mutexen)
            _appDataDir = Environment.GetEnvironmentVariable("DIKTERA_PROV_MAPP") ?? Path.Combine(appData, "Diktera");
            _configPath = Path.Combine(_appDataDir, "config.json");
            _logPath = Path.Combine(_appDataDir, "diktera.log");
            _replacementsPath = Path.Combine(_appDataDir, "replacements.json");

            Directory.CreateDirectory(_appDataDir);
            FlyttaFranDiktoFlow(Path.Combine(appData, "DiktoFlow"));
            _forstaStart = !File.Exists(_configPath);
            _visaCellen = visaCellen;
            TomLoggen();
            Logg.Koppla(m => Log(m));

            _config = Installningar.Las(_configPath);
            _triggerMode = _config.Knapp;

            _waveProc = OnWaveInCallback;

            EnsureDefaultReplacements();
            _ordlista = new Ordlista(_replacementsPath);
            _utmatning = new Utmatning(SkrivEllerUrklipp);
            _prov.Logg = m => Task.Run(() => Log(m));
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
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Logg.Fel(fil + " från DiktoFlow följde inte med", e);
                }
            }
        }

        private void SaveConfig()
        {
            _config.Trigger = _triggerMode.ToString();
            _config.MicName = _micDeviceId == WAVE_MAPPER ? "" : _micName;
            Installningar.Spara(_config, _configPath);
        }

        private void EnsureDefaultReplacements()
        {
            if (File.Exists(_replacementsPath)) return;
            try
            {
                string starter = "{\r\n  \"SAAS\": \"SaaS\",\r\n  \"Siffra Labs\": \"SiffraLabs\"\r\n}\r\n";
                File.WriteAllText(_replacementsPath, starter, Encoding.UTF8);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Logg.Fel("Ordlistan att börja med gick inte att skapa", e);
            }
        }

        /// <summary>Loggen börjar tom vid varje start. Går den inte att tömma fortsätter den där den slutade.</summary>
        private void TomLoggen()
        {
            try { File.WriteAllText(_logPath, "", Encoding.UTF8); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log("[FEL] Loggen gick inte att tömma vid starten: " + e.Message);
            }
        }

        /// <summary>
        /// Skriver en rad i diktera.log. Är filen låst (någon har den öppen för att skriva) räknas raderna som inte kom
        /// med, och nästa rad som kommer fram säger hur många de var.
        /// </summary>
        private void Log(string msg, DateTime? nar = null)
        {
            string line = (nar ?? DateTime.Now).ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + msg;
            lock (_logLock)
            {
                try
                {
                    if (_loggBorta > 0)
                        line = (nar ?? DateTime.Now).ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture)
                            + $" [FEL] {_loggBorta} rader kom inte med i loggen (filen var låst)" + Environment.NewLine + line;
                    File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8);
                    _loggBorta = 0;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _loggBorta++;
                }
            }
        }

        private int _loggBorta;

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
                _fonster?.Uppdatera();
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
            int ord = _config.OrdIDagen(DateTime.Today);
            string ordText = ord.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("sv-SE")) + " ord";
            return new CellData(lage, prick, TangentNamn(_triggerMode), _micName, ordText);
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

        private MenyData MenynsData()
        {
            var c = CellensData();
            _menySenaste = _senaste.Lista();
            return new MenyData(c.Lage, c.Prick, c.Tangent, ListMicrophones(), _micDeviceId, _nyVersion, _menySenaste);
        }

        private void VaxlaMenyn(Point vid)
        {
            if (_menyn == null) return;
            _cellen?.Stang();
            if (_menyn.Oppen) { _menyn.Stang(); return; }
            if ((DateTime.UtcNow - _menyn.StangdesSenast).TotalMilliseconds < 300) return;
            _menyn.Oppna(MenynsData(), vid);
        }

        /// <summary>
        /// Provläget (DIKTERA_PROV_MAPP): menyn öppnas vid klockan som vid ett högerklick varje gång händelsen
        /// Local\DikteraProvMeny sätts, och var raden med den senaste dikteringen står skrivs i loggen, så att provet kan
        /// klicka på den med musen (docs/verktyg/diktera-0.5 i siffralabs).
        /// </summary>
        private void ProvMenyn()
        {
            // CA2000: provlägets signal lever lika länge som appen (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\DikteraProvMeny");
            var trad = new Thread(() =>
            {
                while (signal.WaitOne())
                    _uiCtx?.Post(_ =>
                    {
                        if (_menyn == null) return;
                        var yta = Skarmar.Huvud.WorkingArea;
                        if (!_menyn.Oppen) VaxlaMenyn(new Point(yta.Right - 60, yta.Bottom + 20));
                        var r = _menyn.Ruta("sen:0");
                        var s = _menyn.Ruta("sok");
                        Log("[PROV] Menyn öppen, målet " + _malet?.Fonster.ToInt64() + (r.HasValue ? $", sen:0 vid {r.Value.X} {r.Value.Y} {r.Value.Width} {r.Value.Height}" : ", ingen rad sen:0")
                            + (s.HasValue ? $", sok vid {s.Value.X} {s.Value.Y} {s.Value.Width} {s.Value.Height}" : ""));
                    }, null);
            }) { IsBackground = true, Name = "Diktera provmeny" };
            trad.Start();
        }

        private void MenyVal(string id)
        {
            Log("[MENY] " + id);
            if (id.StartsWith("mik:", StringComparison.Ordinal) && int.TryParse(id.AsSpan(4), out int mik))
            {
                string namn = mik == WAVE_MAPPER ? "" : ListMicrophones().Find(m => m.Id == mik).Name ?? "";
                ValjMik(mik, namn);
                return;
            }
            if (id.StartsWith("sen:", StringComparison.Ordinal) && int.TryParse(id.AsSpan(4), out int nr) && nr >= 0 && nr < _menySenaste.Count)
            {
                SkrivIgen(_menySenaste[nr].Text);
                return;
            }
            switch (id)
            {
                case "inst": VisaFonster(Sida.Allmant); break;
                case "ord": VisaFonster(Sida.Ordlista); break;
                case "upp": Uppdatera(); break;
                case "sok": SokNu(); break;
                case "avsluta": Avsluta(); break;
            }
        }

        /// <summary>
        /// En diktering ur menyn skrivs in igen där markören stod: appen tas fram och texten skrivs som
        /// en diktering, på en gång. Går det inte att skriva där läggs den i Urklipp och Baren säger det.
        /// </summary>
        private void SkrivIgen(string text)
        {
            var malet = _malet;
            bool framme = malet != null && malet.TaFram();
            Task.Run(() =>
            {
                bool ok = framme && malet != null && malet.VantaPa(600);
                Thread.Sleep(60); // låt appen ge markören fokus innan tangenterna kommer
                Log("[SENASTE] Skrivs in igen, " + text.Length + " tecken" + (ok ? "" : " (appen kom inte fram)"));
                if (ok) SkrivEllerUrklipp(text);
                else
                {
                    _uiCtx?.Post(_ =>
                    {
                        LaggIUrklipp(text);
                        _baren?.Byt(BarLage.Fel);
                    }, null);
                }
            });
        }

        private void VisaFonster(Sida sida)
        {
            if (_fonster == null || _fonster.IsDisposed)
            {
                _fonster = new Fonstret(this);
                _fonster.FormClosed += (_, _) => { _fonster = null; };
            }
            _ordlista.Ladda();
            _fonster.Visa(sida);
        }

        private static List<(int Id, string Name)> ListMicrophones()
        {
            var result = new List<(int, string)>();
            uint count = waveInGetNumDevs();
            uint capsSize = (uint)Marshal.SizeOf<WAVEINCAPS>();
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
            catch (SocketException e)
            {
                Logg.Skriv($"[SYS] Ingen motor svarar på port {port} ({e.SocketErrorCode})");
            }
            return false;
        }

        private static string? FindServerExecutable()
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
            try { return new Uri(_config.ServerUrl).Port; }
            catch (Exception e) when (e is UriFormatException or InvalidOperationException) { Log("[FEL] Motorns adress går inte att läsa: " + e.Message); return 8765; }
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
                // Motorns logg bredvid appens egen. Andra som startar samma motor (Anteckna, provkopior) sätter den
                // inte och skriver då i diktera-server-andra.log, så att den här står kvar.
                psi.Environment["DIKTERA_MOTORLOGG"] = Path.Combine(_appDataDir, "diktera-server.log");
                _serverProcess = Process.Start(psi);
                Log("[SYS] Startade lokal server: " + serverExe);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
            {
                Log("[FEL] Kunde inte starta lokal server: " + ex.Message);
            }
        }

        private void RestartServer()
        {
            _motornStartar = true;
            _motorFel = false;
            _bortSedan = DateTime.MinValue;
            Task.Run(() =>
            {
                UpdateTrayState(null);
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
                    if (!_serverProcess.WaitForExit(2000)) Logg.Skriv("[FEL] Motorn hade inte stängts efter 2 s");
                }
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
            {
                Logg.Fel("Motorn gick inte att stoppa", e);
            }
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
            catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException) { Logg.Fel("Autostart gick inte att läsa", e); return false; }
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
            catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
            {
                Logg.Fel("Starta med Windows gick inte att " + (enabled ? "slå på" : "stänga av"), e);
            }
        }

        private void SelectTrigger(TriggerMode mode)
        {
            _triggerMode = mode;
            if (_knappen != null) _knappen.Lage = mode;
            if (_baren != null) _baren.Tangent = TangentNamn(mode);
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

            // Ingen grå Windows-meny: vänsterklick öppnar Cellen, högerklick Dikteras egen meny (Menyn.cs)
            _tray = new NotifyIcon
            {
                Icon = _iconGray,
                Text = "Diktera: Startar…",
                Visible = true
            };
            _tray.MouseClick += (_, e) =>
            {
                if (e.Button == MouseButtons.Left) VaxlaCellen();
                else if (e.Button == MouseButtons.Right) VaxlaMenyn(Cursor.Position);
            };

            _cellen = new Cellen(CellensData());
            _malet = new Malet();
            if (Environment.GetEnvironmentVariable("DIKTERA_PROV_MAPP") != null)
                _malet.Bytt += (h, klass, raknas) => Log($"[PROV] Förgrund {h.ToInt64()} {klass}{(raknas ? "" : " (räknas inte)")}");
            _menyn = new Menyn(MenynsData());
            _menyn.Klickad += MenyVal;
            _cellen.OrdlistaKlickad += () => VisaFonster(Sida.Ordlista);
            _cellen.InstallningarKlickad += () => VisaFonster(Sida.Allmant);
            _baren = new Baren { Tangent = TangentNamn(_triggerMode) };
            _baren.Bytt += lage => Log("[BAR] " + lage + (lage == BarLage.Klart ? $" ({_baren.Ord} ord i {(_baren.App.Length > 0 ? _baren.App : "okänd app")})" : ""));
            _baren.KnappKlickad += lage =>
            {
                if (lage == BarLage.IngenMik)
                {
                    _baren.Byt(BarLage.Dold);
                    if (_baren.Besked.Fel == MikFel.Sekretess) OppnaSekretess();
                    else if (_baren.Besked.Fel == MikFel.Tystad) SlaPaMik();
                    else VisaFonster(Sida.Mikrofon);
                }
                else if (lage == BarLage.Motorn) { RestartServer(); VisaLaddar(); }
            };
            _notis = new Notis();
            _notis.Hamta += Uppdatera;
            _notis.Senare += () => { _config.SenareVersion = _nyVersion ?? ""; _config.SenareTid = DateTime.UtcNow; SaveConfig(); };
            _barTimer = new System.Windows.Forms.Timer { Interval = 200 };
            _barTimer.Tick += (_, _) =>
            {
                if (_baren == null || !_spelarIn) return;
                _baren.Tid = DateTime.UtcNow - _inspelningStart;
                _baren.Uppdatera();
            };
            _lagesTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _lagesTimer.Tick += (_, _) => KollaLaget();
            _lagesTimer.Start();

            // Knappen lyssnas på i en egen tråd, så att ett släpp inte tappas när datorn är upptagen (se Knappen.cs)
            _knappen = new Knappen(_triggerMode);
            _knappen.Ned += BeginPushToTalk;
            _knappen.Upp += EndPushToTalk;
            _knappen.Logg += text => Task.Run(() => Log(text));
            if (!_knappen.Starta())
            {
                Log("[FEL] Kunde inte installera globala hooks.");
                MessageBox.Show("Kunde inte installera globala tangent-/mushooks.", "Diktera", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            EnsureLocalServerStarted();
            Log("[SYS] Diktera startad. Trigger=" + _triggerMode + ", Mik=" + _micName + (_ljudfil != null ? ", ljudfil=" + _ljudfil : ""));
            Ljudvolym.Andrad += WindowsMuteAndrad;
            BevakaMute();
            Task.Run(() => WebSocketLoopAsync(_cts.Token));

            // Första gången: välkomstfönstret (knappen, mikrofonen, modellen); sedan Cellen, så att man ser var
            // Diktera bor. Annars syns bara ikonen vid klockan.
            if (_forstaStart) SaveConfig();
            if (_forstaStart || Array.IndexOf(_args, "--valkommen") >= 0) _uiCtx.Post(_ => VisaValkommen(), null);
            else if (_visaCellen) _uiCtx.Post(_ => _cellen?.Oppna(), null);
            int ii = Array.IndexOf(_args, "--installningar");
            if (ii >= 0)
            {
                var sida = Sida.Allmant;
                if (ii + 1 < _args.Length) Enum.TryParse(_args[ii + 1], true, out sida);
                _uiCtx.Post(_ => VisaFonster(sida), null);
            }
            if (Environment.GetEnvironmentVariable("DIKTERA_PROV_MAPP") != null) { ProvMenyn(); ProvUppdateringen(); }
            // Startad av installationen efter ett klick på Uppdatera: samma kort säger att den nya versionen är klar
            if (Array.IndexOf(_args, "--uppdaterad") >= 0)
            {
                Log("[UPP] Uppdaterad till " + Version);
                _uiCtx.Post(_ => _notis?.VisaKlar(Version), null);
            }
            SystemEvents.PowerModeChanged += (_, e) =>
            {
                if (e.Mode != PowerModes.Resume) return;
                Log("[SYS] Datorn vaknade");
                KollaSnart("datorn vaknade");
            };
            if (Array.IndexOf(_args, "--ny-version") >= 0) _uiCtx.Post(_ => { _nyVersion = "0.3.1"; _notis?.Visa("0.3.1"); }, null);
            // Diktera.exe --meny: öppnar menyn vid klockan när motorn svarat (högst 40 s), för prov och skärmbilder
            if (Array.IndexOf(_args, "--meny") >= 0)
                Task.Run(async () =>
                {
                    for (int i = 0; i < 80 && !_isConnected; i++) await Task.Delay(500);
                    await Task.Delay(300);
                    _uiCtx?.Post(_ =>
                    {
                        var yta = Skarmar.Huvud.WorkingArea;
                        VaxlaMenyn(new Point(yta.Right - 60, yta.Bottom + 20));
                    }, null);
                });
            int bi = Array.IndexOf(_args, "--bar");
            if (bi >= 0 && bi + 1 < _args.Length && Enum.TryParse<BarLage>(_args[bi + 1], true, out var bl))
                _uiCtx.Post(_ => VisaProvBar(bl), null);
            _ = Task.Run(KollaVersion);

            Application.Run();
        }

        private void BeginPushToTalk()
        {
            // Knappen tryckt medan inställningarna väljer knapp: tangenten trycks ner i fönstret, ingen inspelning
            if (RitFonster.FangarKnappar)
            {
                _fangadTryck = true;
                _uiCtx?.Post(_ => { _fonster?.TangentTryck(true, _triggerMode); _valkommen?.TangentTryck(true, _triggerMode); }, null);
                return;
            }
            if (_isRecording) return;
            var nar = DateTime.Now;
            if (!_isConnected)
            {
                Task.Run(() => Log("[KNAPP] Nedtryckt, men motorn är inte redo", nar));
                _uiCtx?.Post(_ => { if (_motorFel) VisaMotorn(); else VisaLaddar(); }, null);
                return;
            }
            _isRecording = true;
            _utmatning.Tryck();
            Interlocked.Increment(ref _inspelningNr);
            Interlocked.Exchange(ref _sessionOrd, 0);
            var fonster = GetForegroundWindow();
            Task.Run(() => { Log("[KNAPP] Nedtryckt", nar); _sessionApp = AppNamn(fonster); });
            UpdateTrayState("Spelar in…");
            _uiCtx?.Post(_ => StartaBaren(), null);
            Task.Run(() => { _prov.Stoppa(); StartRecording(); });
        }

        private void EndPushToTalk()
        {
            if (_fangadTryck)
            {
                _fangadTryck = false;
                _uiCtx?.Post(_ => { _fonster?.TangentTryck(false, _triggerMode); _valkommen?.TangentTryck(false, _triggerMode); }, null);
                return;
            }
            if (!_isRecording) return;
            _isRecording = false;
            _slapptNar = DateTime.UtcNow;
            _utmatning.Slapp();
            var nar = DateTime.Now;
            Task.Run(() => Log("[KNAPP] Släppt", nar));
            UpdateTrayState("Redo");
            _uiCtx?.Post(_ => StoppaBaren(), null);
            int nr = Volatile.Read(ref _inspelningNr);
            Task.Run(() =>
            {
                Thread.Sleep(180);
                // Trycker man igen inom 180 ms fortsätter samma inspelning: stoppet får inte stänga den nya.
                StopRecording(nr);
            });
        }

        private void StartaBaren()
        {
            if (_baren == null || _barTimer == null) return;
            _inspelningStart = DateTime.UtcNow;
            _spelarIn = true;
            _toppDb = -30;
            _baren.Tid = TimeSpan.Zero;
            _baren.Tangent = TangentNamn(_triggerMode);
            if (_config.VisaBaren) _baren.Byt(BarLage.Spelar);
            _barTimer.Start();
        }

        private void StoppaBaren()
        {
            _barTimer?.Stop();
            _spelarIn = false;
            if (_baren != null && _baren.Lage == BarLage.Spelar)
            {
                // Vågen lägger sig som prickar tills motorn skrivit ut det sista
                _skriverUt = true;
                _stopSkickat = DateTime.UtcNow;
                if (_config.VisaBaren) _baren.Byt(BarLage.Skriver);
            }
            SaveConfig(); // dagens ord
        }

        /// <summary>Mikrofonen gick inte att öppna: inspelningen avbryts och Baren säger varför, med knappen som löser det.</summary>
        private void VisaMikFel(MikBesked besked)
        {
            _mikBesked = besked;
            Log($"[MIC] Besked: {besked.Rubrik}" + (besked.Kod != 0 ? $" (kod {besked.Kod})" : ""));
            _isRecording = false;
            UpdateTrayState(null);
            _uiCtx?.Post(_ =>
            {
                _barTimer?.Stop();
                _spelarIn = false;
                if (_baren == null) return;
                _baren.Besked = besked;
                _baren.Byt(BarLage.IngenMik);
                _fonster?.Uppdatera();
            }, null);
        }

        /// <summary>Som VisaMikFel efter en inspelning: rör inte inspelningen, och ett nytt tryck går före.</summary>
        private void VisaTyst(MikBesked besked, int nr)
        {
            _uiCtx?.Post(_ =>
            {
                if (_isRecording || nr != Volatile.Read(ref _inspelningNr) || _baren == null) return;
                _mikBesked = besked;
                Log($"[MIC] Besked: {besked.Rubrik}");
                _baren.Besked = besked;
                _baren.Byt(BarLage.IngenMik);
                _fonster?.Uppdatera();
            }, null);
        }

        /// <summary>Bevakar Windows mute-läge för den valda mikrofonen (Ljudvolym.cs), utanför fönstertråden.</summary>
        private void BevakaMute()
        {
            int enhet = _micDeviceId;
            Task.Run(() =>
            {
                string? id = Ljudvolym.Bevaka(enhet);
                if (id != null) Log("[MIC] Bevakar Windows mute-läge: " + id + (Ljudvolym.Tystad(enhet) == true ? " (avstängd)" : ""));
            });
        }

        /// <summary>Windows mute-läge ändrades (mikrofontangenten eller ljudinställningarna).</summary>
        private void WindowsMuteAndrad(bool tystad)
        {
            Log("[MIC] Windows: mikrofonen " + (tystad ? "avstängd" : "påslagen"));
            if (!tystad && _provOnskas && !_isRecording) Task.Run(() => _prov.Starta(_micDeviceId));
            _uiCtx?.Post(_ =>
            {
                if (!tystad && _mikBesked.Fel is MikFel.Tystad or MikFel.Tyst)
                {
                    _mikBesked = default;
                    // Beskedet går ner av sig själv när mikrofonen slagits på
                    if (_baren != null && _baren.Lage == BarLage.IngenMik && _baren.Besked.Fel is MikFel.Tystad or MikFel.Tyst)
                        _baren.Byt(BarLage.Dold);
                }
                _fonster?.Uppdatera();
            }, null);
        }

        /// <summary>Knappen Slå på i Baren: slår på mikrofonen i Windows, som mikrofontangenten gör.</summary>
        private void SlaPaMik()
        {
            int enhet = _micDeviceId;
            Task.Run(() => Log(Ljudvolym.SattTystad(enhet, false) ? "[MIC] Slog på mikrofonen i Windows" : "[FEL] Kunde inte slå på mikrofonen i Windows"));
        }

        private static void OppnaSekretess() => Oppna("ms-settings:privacy-microphone");

        /// <summary>Öppnar en adress eller fil i Windows. Går det inte (inget program för den) säger loggen det.</summary>
        private static void Oppna(string vad, string? argument = null)
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo(vad, argument ?? "") { UseShellExecute = true });
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException)
            {
                Logg.Fel(vad + " gick inte att öppna", e);
            }
        }

        /// <summary>Motorn har skrivit ut det sista: bocken med antal ord, eller Baren ner om inget sades.</summary>
        private void SkrivetKlart()
        {
            _skriverUt = false;
            if (_baren == null) return;
            if (_baren.Lage == BarLage.Fel) return;
            int ord = Volatile.Read(ref _sessionOrd);
            if (_baren.Lage != BarLage.Skriver && _baren.Lage != BarLage.Spelar) return;
            if (_isRecording) return;
            if (ord == 0 && Volatile.Read(ref _inspeladSek) >= TystSek)
            {
                // Ingen text ur en hel inspelning: mikrofonen är tyst. Windows vet om den är avstängd där; en mute-knapp
                // på headsetet vet Windows inte om (läget läses utanför fönstertråden)
                double topp = Volatile.Read(ref _toppNu);
                int enhet = _micDeviceId, nr = Volatile.Read(ref _inspelningNr);
                Task.Run(() =>
                {
                    var b = Mikrofonen.Besked(0, enhet);
                    if (b.Fel == MikFel.Ingen) b = new MikBesked(MikFel.Tyst, 0);
                    Log($"[MIC] Ingen text, starkaste ljudet {topp:0} dBFS");
                    VisaTyst(b, nr);
                });
                return;
            }
            if (ord > 0 && _config.VisaBaren)
            {
                _baren.Ord = ord;
                _baren.App = _sessionApp;
                _baren.Byt(BarLage.Klart);
            }
            else _baren.Byt(BarLage.Dold);
        }

        private void VisaLaddar()
        {
            if (_baren == null) return;
            _baren.Framsteg = _hamtning;
            _baren.Hamtat = _hamtning.HasValue ? _hamtatText : "";
            _baren.Byt(BarLage.Laddar);
        }

        private void VisaMotorn() => _baren?.Byt(BarLage.Motorn);

        /// <summary>Diktera.exe --bar &lt;läge&gt;: visar Baren i ett läge, för skärmbilder och prov.</summary>
        private void VisaProvBar(BarLage l)
        {
            if (_baren == null) return;
            _baren.Ord = 42; _baren.App = "Outlook"; _baren.Tid = TimeSpan.FromSeconds(7);
            _baren.Framsteg = 0.47; _baren.Hamtat = "312 av 660 MB";
            _baren.Byt(l);
        }

        /// <summary>Var 0,5 s: hämtas modellen, svarar motorn, och ska Baren säga det?</summary>
        private void KollaLaget()
        {
            VisaVantandeRuta();
            if (_isConnected)
            {
                _bortSedan = DateTime.MinValue;
                bool varFel = _motorFel;
                _motorFel = false;
                _hamtning = null;
                if (_baren != null && (_baren.Lage == BarLage.Laddar || _baren.Lage == BarLage.Motorn)) _baren.Byt(BarLage.Dold);
                if (_skriverUt && (DateTime.UtcNow - _stopSkickat).TotalSeconds > 12)
                {
                    // Inget "klart" från motorn på 12 s: den har hängt sig
                    Log("[WS] Inget svar på stopp inom 12 s");
                    _skriverUt = false;
                    _motorFel = true;
                    VisaMotorn();
                }
                if (varFel) _fonster?.Uppdatera();
                return;
            }
            MatHamtning();
            if (_bortSedan == DateTime.MinValue) _bortSedan = DateTime.UtcNow;
            bool processenDog = _serverProcess != null && _serverProcess.HasExited;
            if (!_motornStartar && (processenDog || (_harVaritAnsluten && (DateTime.UtcNow - _bortSedan).TotalSeconds > 6)))
            {
                if (!_motorFel) Log("[WS] Motorn svarar inte" + (processenDog ? " (processen avslutades)" : ""));
                _motorFel = true;
            }
            bool valkommenOppen = _valkommen != null && _valkommen.Visible;
            if (_baren == null || valkommenOppen) { _fonster?.Uppdatera(); return; }
            if (_motorFel && _baren.Lage != BarLage.Motorn) VisaMotorn();
            else if (!_motorFel && _hamtning.HasValue)
            {
                _baren.Framsteg = _hamtning;
                _baren.Hamtat = _hamtatText;
                if (_baren.Lage != BarLage.Laddar) _baren.Byt(BarLage.Laddar); else _baren.Uppdatera();
            }
            _fonster?.Uppdatera();
        }

        /// <summary>Hur mycket av modellen som hämtats: Hugging Face lägger filerna i användarens .cache.</summary>
        private void MatHamtning()
        {
            try
            {
                string lokal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string klar = Path.Combine(lokal, "Diktera", "models", "KlangAI__pianissimo-sv-onnx-int8");
                if (Mappstorlek(klar) > ModellBytes * 0.9) { _hamtning = null; return; }
                string hf = Environment.GetEnvironmentVariable("HF_HOME")
                    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "huggingface");
                string mapp = Path.Combine(hf, "hub", "models--KlangAI--pianissimo-sv-onnx");
                long storlek = Mappstorlek(mapp);
                if (storlek <= 0) { _hamtning = null; return; }
                _hamtning = Math.Clamp((double)storlek / ModellBytes, 0, 0.99);
                _hamtatText = $"{storlek / 1_000_000} av {ModellBytes / 1_000_000} MB";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
            {
                Logg.Upprepat("Hämtningen av modellen gick inte att mäta", e.Message);
                _hamtning = null;
            }
        }

        private static long Mappstorlek(string mapp)
        {
            if (!Directory.Exists(mapp)) return 0;
            long n = 0;
            foreach (var f in new DirectoryInfo(mapp).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                if ((f.Attributes & FileAttributes.ReparsePoint) != 0) continue; // länkarna i snapshots pekar på blobs
                n += f.Length;
            }
            return n;
        }

        private void VisaValkommen()
        {
            if (_valkommen != null && !_valkommen.IsDisposed) { _valkommen.Activate(); return; }
            _valkommen = new Valkommen(this);
            _valkommen.Klar += () => { _valkommen = null; _cellen?.Uppdatera(CellensData()); _cellen?.Oppna(); };
            _valkommen.Visa();
        }

        // --- Ny version (GitHubs senaste release) ---

        /// <summary>
        /// Hur ofta Diktera ser efter en ny version medan den kör: varje timme (förut var fjärde). Frågan är en liten
        /// läsning hos GitHub i bakgrunden; GitHub tillåter 60 i timmen per adress utan inloggning.
        /// </summary>
        private static TimeSpan KollaVar => TimeSpan.FromSeconds(
            int.TryParse(Environment.GetEnvironmentVariable("DIKTERA_KOLLA_SEK"), out int sek) && sek > 0 ? sek : 3600);
        /// <summary>Så länge efter att knappen släppts väntar rutan, så att den inte kommer mitt i en diktering.</summary>
        private static readonly TimeSpan RutanVantar = TimeSpan.FromSeconds(3);
        private DateTime _slapptNar = DateTime.MinValue;
        private bool _rutanVantar;   // en ny version hittades under en diktering: rutan visas när den är klar
        private int _soker;          // 1 medan Sök efter ny version väntar på GitHub
        /// <summary>Efter Senare frågar rutan om samma version igen tidigast nästa dag.</summary>
        // CA2213: bakgrundsuppgifter kan läsa den medan appen stänger, så den släpps med processen (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2213)
        private readonly SemaphoreSlim _kollaNu = new SemaphoreSlim(0, 1);
        private string _kollaOrsak = "";
        private DateTime _senastKollad = DateTime.MinValue;

        /// <summary>Ser efter en ny version strax (när datorn vaknat, efter 30 s så att nätet hunnit tillbaka).</summary>
        private void KollaSnart(string orsak)
        {
            _kollaOrsak = orsak;
            try { _kollaNu.Release(); }
            catch (SemaphoreFullException) { Log($"[SYS] Ser redan efter en ny version, också för: {orsak}"); }
        }

        /// <summary>
        /// Ser efter en ny version 20 s efter start, sedan varje timme och när datorn vaknat. Tiden räknas på
        /// klockan, så att en dator som sovit ser efter direkt när den vaknar. Finns en ny version säger rutan vid klockan
        /// till, men aldrig medan man dikterar; ingenting hämtas eller installeras förrän man klickar på Uppdatera.
        /// </summary>
        private async Task KollaVersion()
        {
            try { await Task.Delay(TimeSpan.FromSeconds(Environment.GetEnvironmentVariable("DIKTERA_UPPDATERING_URL") != null ? 3 : 20), _cts.Token); } catch (OperationCanceledException) { return; }
            string orsak = "start";
            while (!_cts.IsCancellationRequested)
            {
                _senastKollad = DateTime.UtcNow;
                await KollaEnGang(orsak);
                while (true)
                {
                    var kvar = KollaVar - (DateTime.UtcNow - _senastKollad);
                    if (kvar <= TimeSpan.Zero) { orsak = "var " + Tid(KollaVar); break; }
                    bool signal;
                    try { signal = await _kollaNu.WaitAsync(kvar < TimeSpan.FromMinutes(5) ? kvar : TimeSpan.FromMinutes(5), _cts.Token); }
                    catch (OperationCanceledException) { return; }
                    if (!signal) continue;
                    orsak = _kollaOrsak;
                    try { await Task.Delay(TimeSpan.FromSeconds(Environment.GetEnvironmentVariable("DIKTERA_UPPDATERING_URL") != null ? 2 : 30), _cts.Token); } catch (OperationCanceledException) { return; }
                    break;
                }
            }
        }

        private static string Tid(TimeSpan t) => t.TotalHours >= 1 ? $"{t.TotalHours:0.#} h" : $"{t.TotalSeconds:0} s";

        private async Task KollaEnGang(string orsak)
        {
            try
            {
                var r = await Uppdatering.Hamta(Version, _cts.Token);
                if (r != null && Utgavor.ArNyare(Version, r))
                {
                    LoggaNy(r, orsak);
                    _uiCtx?.Post(_ => NyVersionFunnen(r, manuell: false), null);
                }
                else Log($"[SYS] Ingen ny version (sett efter: {orsak})");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { Log($"[SYS] Kunde inte se efter ny version ({orsak}): " + ex.Message); }
        }

        private void LoggaNy(Release r, string orsak) =>
            Log($"[SYS] Ny version finns: {r.Version.ToString(3)} (sett efter: {orsak})" + (r.FilUrl != null ? ", installationsfil " + r.FilUrl : ", utan installationsfil")
                + (r.Nytt != null ? $", nytt: {r.Nytt}" : ", ingen text om vad som är nytt"));

        /// <summary>
        /// En nyare version finns (i fönstertråden): menyn och Om Diktera får raden Uppdatera, och rutan visas med vad
        /// versionen gör. Efter Senare frågar den om samma version tidigast nästa dag, utom när man själv sökt.
        /// Pågår en diktering, eller släpptes knappen nyss, väntar rutan tills dikteringen är klar.
        /// </summary>
        private void NyVersionFunnen(Release r, bool manuell)
        {
            string nyText = r.Version.ToString(3);
            _nyVersion = nyText;
            _release = r;
            if (r.Sida.Length > 0) _nyVersionSida = r.Sida;
            _fonster?.Uppdatera();
            if (_uppdaterar != null) return;
            if (manuell) { _notis?.Visa(nyText, r.Nytt); return; }
            bool senare = Utgavor.SagtSenare(nyText, _config.SenareVersion, _config.SenareTid, DateTime.UtcNow);
            if (senare || _notis?.Visar == nyText) return;
            if (Dikterar)
            {
                if (!_rutanVantar) Log("[SYS] Rutan väntar tills dikteringen är klar");
                _rutanVantar = true;
                return;
            }
            _notis?.Visa(nyText, r.Nytt);
        }

        /// <summary>Knappen är nere, motorn skriver ut det sista eller knappen släpptes för mindre än 3 s sedan.</summary>
        private bool Dikterar => _isRecording || _skriverUt || DateTime.UtcNow - _slapptNar < RutanVantar;

        /// <summary>Rutan som väntade på en diktering visas när den är klar (KollaLaget, två gånger i sekunden).</summary>
        private void VisaVantandeRuta()
        {
            if (!_rutanVantar || Dikterar) return;
            _rutanVantar = false;
            var r = _release;
            if (r == null || _uppdaterar != null || _notis?.Visar != null || _notis?.Soker == true) return;
            Log("[SYS] Dikteringen klar, rutan visas");
            _notis?.Visa(r.Version.ToString(3), r.Nytt);
        }

        /// <summary>
        /// Sök efter ny version i menyn: frågar GitHub direkt. Kortet nere till höger säger Söker, sedan antingen
        /// frågan med Uppdatera och Senare (också efter Senare, eftersom man bett om den) eller att den senaste redan
        /// finns. Går GitHub inte att nå säger kortet det. Inget hämtas förrän man klickar på Uppdatera.
        /// </summary>
        private void SokNu()
        {
            if (_uppdaterar != null) { _notis?.Framsteg(_uppdaterar.Value); return; }
            if (Interlocked.Exchange(ref _soker, 1) == 1) return;
            _notis?.VisaLage(Notis.Lage.Soker, Version);
            var klocka = Stopwatch.StartNew();
            Task.Run(async () =>
            {
                Release? r = null;
                string? fel = null;
                try { r = await Uppdatering.Hamta(Version, _cts.Token); }
                catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { fel = ex.Message; }
                // Söker står kvar minst 0,6 s, så att kortet inte blinkar förbi när GitHub svarar fort
                if (klocka.ElapsedMilliseconds < 600) await Task.Delay(600 - (int)klocka.ElapsedMilliseconds);
                bool ny = fel == null && Utgavor.ArNyare(Version, r);
                if (fel != null) Log("[SYS] Kunde inte se efter ny version (menyn): " + fel);
                else if (ny && r != null) LoggaNy(r, "menyn");
                else Log($"[SYS] Ingen ny version (sett efter: menyn), {Version} är den senaste");
                _uiCtx?.Post(_ =>
                {
                    Interlocked.Exchange(ref _soker, 0);
                    if (fel != null || r == null) _notis?.VisaLage(Notis.Lage.Fel, Version);
                    else if (ny) NyVersionFunnen(r, manuell: true);
                    else _notis?.VisaLage(Notis.Lage.Senaste, Version);
                }, null);
            });
        }

        /// <summary>
        /// Provläget: Local\DikteraProvUppdatera gör samma sak som ett klick på Uppdatera, Local\DikteraProvVaknade
        /// samma sak som när datorn vaknar och Local\DikteraProvSok samma sak som Sök efter ny version i menyn, så att
        /// provet (docs/verktyg/diktera-0.6 i siffralabs) inte behöver musen.
        /// </summary>
        private void ProvUppdateringen()
        {
            // CA2000: provlägets signal lever lika länge som appen (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
            var uppdatera = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\DikteraProvUppdatera");
            // CA2000: provlägets signal lever lika länge som appen (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
            var vaknade = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\DikteraProvVaknade");
            // CA2000: provlägets signal lever lika länge som appen (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
            var sok = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\DikteraProvSok");
            new Thread(() =>
            {
                var h = new WaitHandle[] { uppdatera, vaknade, sok };
                while (true)
                {
                    int i = WaitHandle.WaitAny(h);
                    if (i == 0) { Log("[PROV] Uppdatera"); _uiCtx?.Post(_ => Uppdatera(), null); }
                    else if (i == 2) { Log("[PROV] Sök efter ny version"); _uiCtx?.Post(_ => MenyVal("sok"), null); }
                    else { Log("[PROV] Datorn vaknade"); KollaSnart("datorn vaknade"); }
                }
            }) { IsBackground = true, Name = "Diktera provuppdatering" }.Start();
        }

        /// <summary>
        /// Uppdatera: hämtar installationsfilen, kontrollerar den och kör den tyst; Diktera avslutas och startas igen av
        /// installationen. Går det inte (zip-versionen, ingen fil, nätet) öppnas releasens sida som förut.
        /// </summary>
        private void Uppdatera()
        {
            var r = _release;
            if (_uppdaterar != null) return;
            if (r == null || r.FilUrl == null || !Uppdatering.Installerad)
            {
                Log("[UPP] Öppnar sidan i stället" + (r?.FilUrl == null ? " (ingen installationsfil)" : " (inte installerad i Programs\\Diktera)"));
                OppnaSidan();
                return;
            }
            _uppdaterar = 0;
            _notis?.Framsteg(0, r.Version.ToString(3), r.Nytt);
            _fonster?.Uppdatera();
            Task.Run(async () =>
            {
                try
                {
                    // Rutan kan ha visats för flera timmar sedan, och en nyare version kan ha kommit sedan dess. GitHub
                    // tillfrågas igen vid klicket, så att den senaste installeras direkt och inte en version i taget.
                    Release? farsk = null;
                    try { farsk = await Uppdatering.Hamta(Version, _cts.Token); }
                    catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { Log("[UPP] Kunde inte se efter en nyare version, tar " + r.Version.ToString(3) + ": " + ex.Message); }
                    var vald = Utgavor.Valj(r, farsk);
                    if (vald != r)
                    {
                        Log($"[UPP] {vald.Version.ToString(3)} har kommit sedan rutan visade {r.Version.ToString(3)}, tar den");
                        r = vald;
                        _uiCtx?.Post(_ =>
                        {
                            _release = vald;
                            _nyVersion = vald.Version.ToString(3);
                            _notis?.Framsteg(_uppdaterar ?? 0, _nyVersion, vald.Nytt);
                            _fonster?.Uppdatera();
                        }, null);
                    }
                    Log("[UPP] Hämtar " + r.FilUrl);
                    double senast = -1;
                    string fil = await Uppdatering.HamtaFil(r, p =>
                    {
                        if (p - senast < 0.01 && p < 1) return;
                        senast = p;
                        _uiCtx?.Post(_ => { _uppdaterar = p; _notis?.Framsteg(p); _fonster?.Uppdatera(); }, null);
                    }, m => Log(m), _cts.Token);
                    // Rutan säger "Installerar, Diktera startar om" medan Windows startar installationsfilen (den läses
                    // igenom först och kan ta några sekunder), sedan tonas den ut och Diktera stänger sig. Installationen
                    // väntar på att Diktera stängt sig (Diktera.iss). Går starten inte kastas felet till catch nedan.
                    _uiCtx?.Post(_ => { _uppdaterar = 1; _notis?.Framsteg(1); _fonster?.Uppdatera(); }, null);
                    var klocka = Stopwatch.StartNew();
                    Uppdatering.Installera(fil);
                    Log($"[UPP] Installationen startade efter {klocka.ElapsedMilliseconds} ms, Diktera stänger sig");
                    if (klocka.ElapsedMilliseconds < 900) await Task.Delay(900 - (int)klocka.ElapsedMilliseconds);
                    _uiCtx?.Post(_ =>
                    {
                        _notis?.Stang();
                        var t = new System.Windows.Forms.Timer { Interval = 450 };
                        t.Tick += (_, _) => { t.Stop(); t.Dispose(); Avsluta(); };
                        t.Start();
                    }, null);
                }
                // CA1031: vad som än går fel i hämtningen ska rutan stängas och sidan öppnas, annars står den kvar på Hämtar (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1031)
                catch (Exception ex)
                {
                    Log("[UPP] Gick inte: " + ex.Message);
                    _uiCtx?.Post(_ => { _uppdaterar = null; _notis?.Stang(); _fonster?.Uppdatera(); OppnaSidan(); }, null);
                }
            });
        }

        private void OppnaSidan()
        {
            Oppna(_nyVersionSida);
        }

        // --- IAppen: det fönstren behöver ---

        public TriggerMode Knapp => _triggerMode;
        public void ValjKnapp(TriggerMode m) => SelectTrigger(m);
        public List<(int Id, string Namn)> Mikrofoner() => ListMicrophones();
        public int MikId => _micDeviceId;
        public void ValjMik(int id, string namn)
        {
            _micDeviceId = id;
            _micName = id == WAVE_MAPPER ? "Standardmikrofon" : namn;
            SaveConfig();
            UpdateTrayState(null);
            Log("[CFG] Mikrofon -> " + _micName);
            _mikBesked = default;
            BevakaMute();
            if (_provOnskas && !_isRecording) Task.Run(() => _prov.Starta(_micDeviceId));
        }
        public bool VisaBaren => _config.VisaBaren;
        public void SattVisaBaren(bool pa) { _config.VisaBaren = pa; SaveConfig(); Log("[CFG] Baren -> " + (pa ? "på" : "av")); }
        public bool Autostart => IsAutostartEnabled();
        public void SattAutostart(bool pa) => SetAutostart(pa);
        public string Status => _isRecording ? "Spelar in" : _isConnected ? "Redo" : _motorFel ? "Svarar inte" : "Laddar";
        public Color StatusFarg => _isRecording ? Utseende.PrickSpelar : _isConnected ? Utseende.PrickRedo : _motorFel ? Utseende.Fel : Utseende.PrickLaddar;
        public string Version
        {
            get
            {
                var v = typeof(TrayDictationApp).Assembly.GetName().Version;
                return v == null ? "0.3.0" : $"{v.Major}.{v.Minor}.{v.Build}";
            }
        }
        public string? NyVersion => _nyVersion;
        public void HamtaNyVersion() => Uppdatera();
        public double? Uppdaterar => _uppdaterar;
        public void StartaOmMotorn() => RestartServer();
        public bool MotornStartar => _motornStartar;
        public void VisaLogg()
        {
            Oppna("notepad.exe", $"\"{_logPath}\"");
        }
        public void OppnaGithub()
        {
            Oppna("https://github.com/SiffraLabs/diktera");
        }
        public void Avsluta()
        {
            _cts.Cancel();
            Application.Exit();
        }
        public Ordlista Ordlista => _ordlista;
        public double? Hamtning => _hamtning;
        public string HamtatText => _hamtatText;
        public bool Redo => _isConnected;
        public float MikNiva => _prov.Niva;
        public string? MikFelText => _prov.Besked.Fel != MikFel.Ingen ? _prov.Besked.Mening
            : _mikBesked.Fel != MikFel.Ingen ? _mikBesked.Mening : null;
        public void ProvaMik(bool pa)
        {
            _provOnskas = pa;
            int enhet = _micDeviceId;
            Task.Run(() => { if (pa && !_isRecording) _prov.Starta(enhet); else if (!pa) _prov.Stoppa(); });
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
                if (db > _toppNu) Volatile.Write(ref _toppNu, db);
                _toppDb = Math.Max(Math.Max(db, _toppDb - 0.4), -40);
                double lin = Math.Clamp((db - (_toppDb - 30)) / 30, 0, 1);
                _baren?.NyNiva((float)(lin * lin));
            }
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
            if (_ljudfil == null) return;
            byte[] wav;
            try { wav = File.ReadAllBytes(_ljudfil); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or SecurityException) { Log("[FEL] Ljudfilen: " + ex.Message); return; }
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
                    Interlocked.Add(ref _ljudBytes, chunk.Length);
                }
                int vanta = (bit + 1) * CHUNK_MS - (int)klocka.ElapsedMilliseconds;
                if (vanta > 0 && ct.WaitHandle.WaitOne(vanta)) return;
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
                    Interlocked.Exchange(ref _ljudBytes, 0);
                    Volatile.Write(ref _toppNu, -120);
                    EnqueueControl("{\"type\":\"start\"}");
                    var token = _filCts.Token;
                    Task.Run(() => SpelaLjudfil(token));
                    Log("[MIC] Spelar upp ljudfil...");
                }
                return;
            }
            // Ingen mikrofon, eller Windows har stängt av den: Baren säger det och erbjuder det som löser det
            // (kontrollen görs här, inte på knappens tråd)
            var fore = Mikrofonen.Besked(0, _micDeviceId);
            if (Ljudvolym.Bevaka(_micDeviceId) is string bid) Log("[MIC] Bevakar Windows mute-läge: " + bid);
            if (fore.Fel != MikFel.Ingen)
            {
                Log("[KNAPP] Nedtryckt, men " + (fore.Fel == MikFel.IngenMik ? "ingen mikrofon finns"
                    : fore.Fel == MikFel.Tystad ? "mikrofonen är avstängd i Windows (mute)" : "Windows stänger av mikrofonen (Sekretess)"));
                VisaMikFel(fore);
                return;
            }
            lock (_audioLock)
            {
                if (_hWaveIn != IntPtr.Zero) return;
                var oppnad = Mikrofonen.Oppna(_micDeviceId, _waveProc, m => Log(m), out uint res);
                if (oppnad == null)
                {
                    VisaMikFel(Mikrofonen.Besked(res));
                    return;
                }
                _hWaveIn = oppnad.H;
                _omsamplare = oppnad.Direkt ? null : new Omsamplare(oppnad.Hz, oppnad.Kanaler);
                _mikBesked = default;
                Interlocked.Exchange(ref _ljudBytes, 0);
                // Ny inspelning (inte ett nytt tryck inom 180 ms, som fortsätter den förra): tystnadskollen börjar om
                Volatile.Write(ref _toppNu, -120);
                int bitBytes = oppnad.Bytes(CHUNK_MS);

                EnqueueControl("{\"type\":\"start\"}");
                uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
                _hdrPtrs = new IntPtr[NUM_BUFFERS];
                _bufPtrs = new IntPtr[NUM_BUFFERS];
                int koade = 0;
                uint fel = 0;
                for (int i = 0; i < NUM_BUFFERS; i++)
                {
                    _bufPtrs[i] = Marshal.AllocHGlobal(bitBytes);
                    _hdrPtrs[i] = Marshal.AllocHGlobal((int)hdrSize);
                    var hdr = new WAVEHDR { lpData = _bufPtrs[i], dwBufferLength = (uint)bitBytes };
                    Marshal.StructureToPtr(hdr, _hdrPtrs[i], false);
                    uint svar = waveInPrepareHeader(_hWaveIn, _hdrPtrs[i], hdrSize);
                    if (Svar.Mm(svar, "waveInPrepareHeader") && Svar.Mm(svar = waveInAddBuffer(_hWaveIn, _hdrPtrs[i], hdrSize), "waveInAddBuffer")) koade++;
                    else fel = svar;
                }
                if (koade == 0 || !Svar.Mm(fel = waveInStart(_hWaveIn), "waveInStart"))
                {
                    Log("[FEL] Mikrofonen öppnades men gick inte att starta, inspelningen stoppas");
                    StopRecording();
                    VisaMikFel(Mikrofonen.Besked(fel));
                    return;
                }
                Log("[MIC] Spelar in" + (koade < NUM_BUFFERS ? $" med {koade} av {NUM_BUFFERS} buffertar..." : "..."));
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
                var om = _omsamplare;
                if (om != null) data = om.Till16k(data, data.Length);
                if (data.Length > 0) { EnqueueAudio(data); Interlocked.Add(ref _ljudBytes, data.Length); }
            }
            if (_isRecording && _hWaveIn != IntPtr.Zero)
            {
                uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
                Svar.Mm(waveInAddBuffer(_hWaveIn, dwParam1, hdrSize), "waveInAddBuffer under inspelningen");
            }
        }

        private void StopRecording(int? nr = null)
        {
            lock (_audioLock)
            {
                if (nr.HasValue && nr.Value != Volatile.Read(ref _inspelningNr)) return;
                if (_filCts != null)
                {
                    _filCts.Cancel();
                    _filCts = null;
                    Volatile.Write(ref _inspeladSek, Interlocked.Read(ref _ljudBytes) / 32000.0);
                    EnqueueControl("{\"type\":\"stop\"}");
                    Log("[MIC] Stopp.");
                    return;
                }
                if (_hWaveIn == IntPtr.Zero) return;
                IntPtr hwi = _hWaveIn;
                _hWaveIn = IntPtr.Zero;

                Svar.Mm(waveInStop(hwi), "waveInStop");
                Svar.Mm(waveInReset(hwi), "waveInReset");
                uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
                if (_hdrPtrs != null && _bufPtrs != null)
                {
                    for (int i = 0; i < _hdrPtrs.Length; i++)
                    {
                        if (_hdrPtrs[i] != IntPtr.Zero)
                        {
                            Svar.Mm(waveInUnprepareHeader(hwi, _hdrPtrs[i], hdrSize), "waveInUnprepareHeader");
                            Marshal.FreeHGlobal(_hdrPtrs[i]);
                        }
                        if (_bufPtrs[i] != IntPtr.Zero)
                        {
                            Marshal.FreeHGlobal(_bufPtrs[i]);
                        }
                    }
                }
                Svar.Mm(waveInClose(hwi), "waveInClose");
                _hdrPtrs = null;
                _bufPtrs = null;
                _omsamplare = null;
                EnqueueControl("{\"type\":\"stop\"}");
                long b = Interlocked.Read(ref _ljudBytes);
                Volatile.Write(ref _inspeladSek, b / 32000.0);
                Log($"[MIC] Stopp. {b / 32000.0:0.0} s ljud i 16 kHz mono till motorn.");
            }
            if (_provOnskas && !_isRecording) _prov.Starta(_micDeviceId);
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
                        _harVaritAnsluten = true;
                        _motornStartar = false;
                        Log("[WS] Ansluten.");
                        UpdateTrayState("Redo");

                        await KorForbindelsen(ws, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    // CA1031: förbindelsen till motorn ska försöka igen vad som än gick fel, annars slutar dikteringen tills appen startas om (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1031)
                    catch (Exception ex)
                    {
                        Log("[WS] Väntar på server: " + ex.Message);
                        if (_motornStartar && _serverProcess != null && _serverProcess.HasExited) _motornStartar = false;
                    }
                }
                _isConnected = false;
                UpdateTrayState("Laddar svensk modell...");
                if (!ct.IsCancellationRequested)
                {
                    try { await Task.Delay(1500, ct); } catch (OperationCanceledException) { break; }
                }
            }
        }

        /// <summary>
        /// Tar emot och skickar tills någon av slingorna slutar, stoppar då den andra och väntar in båda, så att ingen
        /// gammal sändslinga tar ljud ur kön när nästa förbindelse öppnas.
        /// </summary>
        private async Task KorForbindelsen(ClientWebSocket ws, CancellationToken hela)
        {
            using var forbindelsen = CancellationTokenSource.CreateLinkedTokenSource(hela);
            var ct = forbindelsen.Token;
            var recvTask = ReceiveLoopAsync(ws, ct);
            var sendTask = SendLoopAsync(ws, ct);
            await Task.WhenAny(recvTask, sendTask);
            await forbindelsen.CancelAsync();
            try { await Task.WhenAll(recvTask, sendTask); }
            catch (OperationCanceledException) when (!hela.IsCancellationRequested) { Log("[WS] Förbindelsen stängdes."); }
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

                var svar = Motorsvar.Tolka(sb.ToString());
                if (svar?.Typ == Motorsvarstyp.Text)
                {
                    string text = svar.Text;
                    double topp = Volatile.Read(ref _toppNu);
                    if (text.Length > 0 && topp < TystDb)
                        Log($"[TXT] Struken, mikrofonen gav nästan inget ljud ({topp:0} dBFS), {text.Length} tecken");
                    else if (text.Length > 0)
                    {
                        Log($"[TXT] {text.Length} tecken"); // aldrig själva texten i loggen
                        _utmatning.Lagg(text);
                        _senaste.Lagg(text);
                        _config.RaknaOrd(text, DateTime.Today);
                        Interlocked.Add(ref _sessionOrd, Installningar.AntalOrd(text));
                        UpdateTrayState(null);
                    }
                }
                else if (svar?.Typ == Motorsvarstyp.Klar)
                {
                    _senaste.Klar(DateTime.Now);
                    // Bocken först när sista tecknet är skrivet
                    _utmatning.NarTom(() => _uiCtx?.Post(_ => SkrivetKlart(), null));
                }
                else if (svar?.Typ == Motorsvarstyp.Redo)
                {
                    Log("[WS] Redo: " + svar.Text);
                    UpdateTrayState("Redo (" + svar.Text + ")");
                }
            }
        }

        /// <summary>
        /// Skriver texten där markören står. Kör appen i förgrunden som administratör tar Windows inte emot den från
        /// Diktera; då läggs texten i Urklipp och Baren säger det (Fel: Texten ligger i Urklipp, Ctrl+V).
        /// </summary>
        private bool SkrivEllerUrklipp(string text)
        {
            var fonster = GetForegroundWindow();
            bool ok = !ArSkyddad(fonster) && TypeUnicode(text);
            if (ok) { lock (_urklipp) _urklipp.Clear(); return true; }
            string allt;
            lock (_urklipp) { _urklipp.Append(text); allt = _urklipp.ToString(); }
            Log("[FEL] Texten gick inte att skriva, lagd i Urklipp");
            _uiCtx?.Post(_ =>
            {
                LaggIUrklipp(allt);
                _baren?.Byt(BarLage.Fel);
            }, null);
            return false;
        }

        /// <summary>Lägger texten i Urklipp. Håller en annan app Urklipp just då säger loggen det.</summary>
        private static void LaggIUrklipp(string text)
        {
            try { Clipboard.SetText(text); }
            catch (ExternalException e) { Logg.Fel("Texten gick inte att lägga i Urklipp", e); }
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] [DllImport("user32.dll", SetLastError = true)] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(IntPtr token, int klass, out int info, int len, out int retur);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();

        private static bool Upphojd(IntPtr process)
        {
            if (!OpenProcessToken(process, 0x0008, out IntPtr token)) return true; // går inte att läsa: räkna som skyddad
            try { return GetTokenInformation(token, 20, out int upp, 4, out _) && upp != 0; }
            finally { CloseHandle(token); }
        }

        private static readonly bool _jagUpphojd = Upphojd(GetCurrentProcess());

        /// <summary>Kör fönstret som administratör när Diktera inte gör det? Då stoppar Windows tangenterna.</summary>
        private static bool ArSkyddad(IntPtr fonster)
        {
            if (_jagUpphojd || fonster == IntPtr.Zero) return false;
            if (!Fonstrets(fonster, out uint pid)) return false;
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return false;
            try { return Upphojd(h); }
            finally { CloseHandle(h); }
        }

        /// <summary>Processen som äger fönstret. False när fönstret inte finns längre (stängt under tiden), som loggen säger.</summary>
        private static bool Fonstrets(IntPtr fonster, out uint pid) =>
            Svar.InteNoll(GetWindowThreadProcessId(fonster, out pid), "GetWindowThreadProcessId", Marshal.GetLastWin32Error());

        /// <summary>Appens namn för Klart-raden ("i Outlook"): filens beskrivning utan "Microsoft".</summary>
        private static string AppNamn(IntPtr fonster)
        {
            try
            {
                if (fonster == IntPtr.Zero || !Fonstrets(fonster, out uint pid)) return "";
                if (pid == (uint)Environment.ProcessId) return "";
                using var p = Process.GetProcessById((int)pid);
                return Appnamn.Stada(Beskrivning(p), p.ProcessName);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                Logg.Fel("Appens namn för Klart-raden", e);
                return "";
            }
        }

        /// <summary>Filens beskrivning ("Microsoft Outlook"). Tom när Windows inte låter Diktera läsa den (en app som körs som administratör).</summary>
        private static string Beskrivning(Process p)
        {
            try { return p.MainModule?.FileVersionInfo.FileDescription ?? ""; }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
            {
                Logg.Fel("Appens beskrivning gick inte att läsa (" + p.ProcessName + ")", e);
                return "";
            }
        }

        private static bool TypeUnicode(string text)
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
            if (idx == 0) return true;
            return SendInput((uint)idx, inputs, Marshal.SizeOf<INPUT>()) == idx;
        }

        public void Dispose()
        {
            _cts.Cancel();
            StopRecording();
            _utmatning.Dispose();
            _prov.Dispose();
            _knappen?.Dispose();
            _knappen = null;
            _malet?.Dispose();
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
                _tray = null;
            }
            _barTimer?.Dispose();
            _lagesTimer?.Dispose();
            _cellen?.Dispose();
            _menyn?.Dispose();
            _baren?.Dispose();
            _fonster?.Dispose();
            _valkommen?.Dispose();
            _notis?.Dispose();
            _iconGray?.Dispose();
            _iconGreen?.Dispose();
            _iconRed?.Dispose();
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
            // Diktera.exe --film <mapp>: rörelserna bildruta för bildruta (se Bilder.cs)
            if (args.Length >= 2 && args[0] == "--film")
            {
                Bilder.Film(args[1]);
                return;
            }

            bool prov = Environment.GetEnvironmentVariable("DIKTERA_PROV_MAPP") != null;
            using var mutex = new Mutex(true, prov ? "Global\\DikteraTrayAppProv" : "Global\\DikteraTrayApp", out bool createdNew);
            if (!createdNew) return;

            // Diktera.exe --visa: öppnar Cellen direkt när appen startat.
            using var app = new TrayDictationApp(visaCellen: Array.IndexOf(args, "--visa") >= 0, args: args);
            app.Run();
        }
    }
}

using System;
using System.Runtime.InteropServices;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>
    /// Windows eget mute-läge för mikrofonen (Core Audio, IAudioEndpointVolume). En mikrofon som är
    /// avstängd i Windows ger bara tystnad till appar; Diktera läser läget när knappen trycks och säger det i Baren
    /// i stället för att spela in, och får besked från Windows när läget ändras.
    /// waveIn-enhetens nummer görs om till Windows id för mikrofonen med DRV_QUERYFUNCTIONINSTANCEID; standard-
    /// mikrofonen (WAVE_MAPPER) är Windows standardmikrofon för inspelning.
    /// Allt här anropas utanför appens fönstertråd (COM i MTA).
    /// </summary>
    internal static class Ljudvolym
    {
        private const uint DRV_QUERYFUNCTIONINSTANCEID = 0x0811, DRV_QUERYFUNCTIONINSTANCEIDSIZE = 0x0812;
        private const int eCapture = 1, eConsole = 0, CLSCTX_ALL = 0x17;

        [DllImport("winmm.dll")] private static extern uint waveInMessage(IntPtr dev, uint msg, IntPtr dw1, IntPtr dw2);

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int access, out IntPtr props);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback client);
            [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback client);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolumeCallback
        {
            [PreserveSig] int OnNotify(IntPtr data);
        }

        /// <summary>Tar emot Windows besked när volym eller mute ändras; bara mute går vidare, och bara när det ändrats.</summary>
        [ComVisible(true)]
        private sealed class Lyssnare : IAudioEndpointVolumeCallback
        {
            private int _senast = -1;
            public int OnNotify(IntPtr data)
            {
                try
                {
                    // AUDIO_VOLUME_NOTIFICATION_DATA: guidEventContext (16 byte), bMuted (BOOL), fMasterVolume, …
                    bool tystad = Marshal.ReadInt32(data, 16) != 0;
                    if (System.Threading.Interlocked.Exchange(ref _senast, tystad ? 1 : 0) != (tystad ? 1 : 0)) Andrad?.Invoke(tystad);
                }
                catch (InvalidOperationException e) { Logg.Fel("Beskedet om mikrofonens mute-läge", e); }
                return 0;
            }
        }

        private static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        private static readonly object _las = new object();
        private static IAudioEndpointVolume? _bevakad;
        private static string? _bevakadId;
        private static Lyssnare? _lyssnare;

        /// <summary>Mute-läget ändrades för den bevakade mikrofonen (true: avstängd). Anropas på Windows egen tråd.</summary>
        public static event Action<bool>? Andrad;

        /// <summary>Windows id för en waveIn-enhet (null om Windows inte svarar).</summary>
        private static string? EnhetsId(int enhet)
        {
            IntPtr storlek = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(storlek, IntPtr.Zero);
                if (waveInMessage((IntPtr)enhet, DRV_QUERYFUNCTIONINSTANCEIDSIZE, storlek, IntPtr.Zero) != 0) return null;
                int bytes = (int)Marshal.ReadIntPtr(storlek);
                if (bytes <= 2) return null;
                IntPtr buf = Marshal.AllocHGlobal(bytes);
                try
                {
                    if (waveInMessage((IntPtr)enhet, DRV_QUERYFUNCTIONINSTANCEID, buf, (IntPtr)bytes) != 0) return null;
                    return Marshal.PtrToStringUni(buf);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            finally { Marshal.FreeHGlobal(storlek); }
        }

        private static (IAudioEndpointVolume Vol, string Id)? Hamta(int enhet)
        {
            var lista = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            IMMDevice? enh = null;
            if (enhet != Mikrofonen.StandardEnhet)
            {
                string? id = EnhetsId(enhet);
                if (id != null && lista.GetDevice(id, out var d) == 0) enh = d;
            }
            if (enh == null && lista.GetDefaultAudioEndpoint(eCapture, eConsole, out var std) == 0) enh = std;
            if (enh == null) return null;
            enh.GetId(out string eid);
            var iid = IID_IAudioEndpointVolume;
            if (enh.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object o) != 0) return null;
            return ((IAudioEndpointVolume)o, eid ?? "");
        }

        /// <summary>
        /// Är mikrofonen avstängd i Windows? null när det inte går att läsa (då gäller tystnadskollen som reserv).
        /// DIKTERA_PROV_TYSTAD=1 låtsas att den är avstängd, för prov på datorer där mikrofonen inte får röras.
        /// </summary>
        public static bool? Tystad(int enhet)
        {
            if (Environment.GetEnvironmentVariable("DIKTERA_PROV_TYSTAD") == "1") return true;
            try
            {
                var h = Hamta(enhet);
                if (h == null) return null;
                return h.Value.Vol.GetMute(out bool m) == 0 ? m : null;
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { Logg.Upprepat("Mikrofonens läge i Windows gick inte att läsa", e.Message); return null; }
        }

        /// <summary>Slår på (eller av) mikrofonen i Windows, som mikrofonknappen gör. Sant när Windows tog emot det.</summary>
        public static bool SattTystad(int enhet, bool tystad)
        {
            try
            {
                var h = Hamta(enhet);
                if (h == null) return false;
                var ctx = Guid.Empty;
                return h.Value.Vol.SetMute(tystad, ref ctx) == 0;
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { Logg.Fel("Mikrofonen gick inte att slå på i Windows", e); return false; }
        }

        /// <summary>
        /// Bevakar mute-läget för den här mikrofonen (Andrad). Samma mikrofon som redan bevakas gör inget, så det går
        /// att anropa vid varje tryck: då följer bevakningen också med när Windows standardmikrofon byts.
        /// </summary>
        public static string? Bevaka(int enhet)
        {
            try
            {
                var h = Hamta(enhet);
                if (h == null) return null;
                lock (_las)
                {
                    if (_bevakadId == h.Value.Id) return null;
                    if (_bevakad != null && _lyssnare != null)
                    {
                        try { Svar.Hr(_bevakad.UnregisterControlChangeNotify(_lyssnare), "UnregisterControlChangeNotify"); }
                        catch (COMException e) { Logg.Fel("Bevakningen av förra mikrofonen gick inte att stänga", e); }
                    }
                    _lyssnare = new Lyssnare();
                    _bevakad = h.Value.Vol;
                    _bevakadId = h.Value.Id;
                    _bevakad.RegisterControlChangeNotify(_lyssnare);
                    return h.Value.Id;
                }
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { Logg.Fel("Mikrofonens läge i Windows gick inte att bevaka", e); return null; }
        }
    }
}

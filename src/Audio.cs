using System;
using System.Runtime.InteropServices;

namespace CrystalUI
{
    internal sealed class Audio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback cb);
            [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback cb);
            [PreserveSig] int GetChannelCount(out uint n);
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
        public interface IAudioEndpointVolumeCallback
        {
            [PreserveSig] int OnNotify(IntPtr data);
        }

        [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMMNotificationClient
        {
            [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
            [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, Native.PROPERTYKEY key);
        }

        [ComVisible(true)]
        class Callbacks : IAudioEndpointVolumeCallback, IMMNotificationClient
        {
            readonly Audio owner;
            public Callbacks(Audio o) { owner = o; }
            public int OnNotify(IntPtr data) { owner.RaiseChanged(false); return 0; }
            public int OnDeviceStateChanged(string id, int state) { return 0; }
            public int OnDeviceAdded(string id) { return 0; }
            public int OnDeviceRemoved(string id) { return 0; }
            public int OnDefaultDeviceChanged(int flow, int role, string id) { if (flow == 0 && role == 0) owner.RaiseChanged(true); return 0; }
            public int OnPropertyValueChanged(string id, Native.PROPERTYKEY key) { return 0; }
        }

        IMMDeviceEnumerator enumerator;
        IAudioEndpointVolume endpoint;
        readonly Callbacks callbacks;
        Guid ctx = Guid.Empty;

        public event Action<bool> Changed;

        public Audio()
        {
            callbacks = new Callbacks(this);
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                enumerator.RegisterEndpointNotificationCallback(callbacks);
                Bind();
            }
            catch (Exception ex) { Log.Write("audio: " + ex.Message); }
        }

        void RaiseChanged(bool device)
        {
            var h = Changed;
            if (h != null) h(device);
        }

        public void Bind()
        {
            try
            {
                if (endpoint != null)
                {
                    endpoint.UnregisterControlChangeNotify(callbacks);
                    Marshal.ReleaseComObject(endpoint);
                    endpoint = null;
                }
                if (enumerator == null) return;
                IMMDevice dev;
                if (enumerator.GetDefaultAudioEndpoint(0, 0, out dev) != 0 || dev == null) return; // eRender, eConsole
                var iid = typeof(IAudioEndpointVolume).GUID;
                object o;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out o) == 0) // CLSCTX_ALL
                {
                    endpoint = (IAudioEndpointVolume)o;
                    endpoint.RegisterControlChangeNotify(callbacks);
                }
                Marshal.ReleaseComObject(dev);
            }
            catch (Exception ex) { Log.Write("audio bind: " + ex.Message); endpoint = null; }
        }

        public bool Available { get { return endpoint != null; } }

        public float Volume
        {
            get { float v = 0; if (endpoint != null) endpoint.GetMasterVolumeLevelScalar(out v); return v; }
            set { if (endpoint != null) endpoint.SetMasterVolumeLevelScalar(Math.Max(0f, Math.Min(1f, value)), ref ctx); }
        }

        public bool Muted
        {
            get { bool m = false; if (endpoint != null) endpoint.GetMute(out m); return m; }
            set { if (endpoint != null) endpoint.SetMute(value, ref ctx); }
        }
    }
}

// Slate stage two: the things that live at the end of the Windows taskbar, for when the taskbar is hidden.
//   Audio     reads and sets the main volume and mute of the default speakers
//   Network   says whether there is a connection, what kind, and its name
//   Power     battery level, where there is a battery
//   Keys      presses Windows shortcuts that open Windows' own panels (quick settings, notifications and calendar)
// Other programs' tray icons cannot be hosted by another app on Windows 11, so those are reached by "peeking" the
// real taskbar for a few seconds (TaskbarControl.Peek).
using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Slate
{
    public static class Audio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int context, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        }

        // Only the methods up to GetMute are declared; they must stay in exactly this order.
        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out int count);
            [PreserveSig] int SetMasterVolumeLevel(float decibels, ref Guid context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
            [PreserveSig] int GetMasterVolumeLevel(out float decibels);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(int channel, float decibels, ref Guid context);
            [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, ref Guid context);
            [PreserveSig] int GetChannelVolumeLevel(int channel, out float decibels);
            [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        // The default speakers can change at any time (headphones plugged in), so they are looked up afresh for each call.
        static bool With(Action<IAudioEndpointVolume> use)
        {
            object enumerator = null, endpoint = null;
            IMMDevice device = null;
            try
            {
                enumerator = new DeviceEnumerator();
                if (((IMMDeviceEnumerator)enumerator).GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null) return false; // playback, multimedia
                var iid = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out endpoint) != 0 || endpoint == null) return false;
                use((IAudioEndpointVolume)endpoint);
                return true;
            }
            catch { return false; }
            finally
            {
                if (endpoint != null) Marshal.ReleaseComObject(endpoint);
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        // level is 0..100. Returns false when there is no sound device.
        public static bool Get(out int level, out bool muted)
        {
            float l = 0; bool m = false; bool ok = false;
            bool found = With(v => { ok = v.GetMasterVolumeLevelScalar(out l) == 0 && v.GetMute(out m) == 0; });
            level = (int)Math.Round(l * 100);
            muted = m;
            return found && ok;
        }

        public static void SetLevel(int level)
        {
            var none = Guid.Empty;
            With(v => v.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(100, level)) / 100f, ref none));
        }

        public static void SetMuted(bool muted)
        {
            var none = Guid.Empty;
            With(v => v.SetMute(muted, ref none));
        }
    }

    public class NetworkState
    {
        public bool Online;      // can reach the internet
        public bool Wireless;
        public bool Connected;   // attached to some network, with or without internet
        public string Name = "";
    }

    public static class Network
    {
        public static NetworkState Read()
        {
            var s = new NetworkState();
            try
            {
                var live = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .Where(n => { try { return n.GetIPProperties().GatewayAddresses.Count > 0; } catch { return false; } })
                    .ToList();
                s.Connected = live.Count > 0;
                s.Wireless = live.Count > 0 && live.All(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) || (live.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) && !live.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet));
            }
            catch { }
            object manager = null;
            try
            {
                // Windows' own view of the connection: is the internet reachable, and what the network is called.
                manager = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")));
                dynamic m = manager;
                s.Online = (bool)m.IsConnectedToInternet;
                if (!s.Connected) s.Connected = (bool)m.IsConnected;
                foreach (dynamic net in m.GetNetworks(1)) // connected networks
                {
                    string name = net.GetName();
                    if (!string.IsNullOrWhiteSpace(name)) { s.Name = name; break; }
                }
            }
            catch { s.Online = s.Connected; }
            finally { if (manager != null) Marshal.ReleaseComObject(manager); }
            return s;
        }
    }

    public static class Power
    {
        // Returns false on a PC with no battery.
        public static bool Battery(out int percent, out bool charging)
        {
            percent = 0; charging = false;
            try
            {
                var p = System.Windows.Forms.SystemInformation.PowerStatus;
                if (p.BatteryChargeStatus == System.Windows.Forms.BatteryChargeStatus.NoSystemBattery || p.BatteryLifePercent > 1.0f) return false;
                percent = (int)Math.Round(p.BatteryLifePercent * 100);
                charging = p.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
                return true;
            }
            catch { return false; }
        }
    }

    public static class Keys
    {
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);

        // Presses the Windows key together with a letter, the way the keyboard would.
        public static void Win(char letter)
        {
            byte vk = (byte)char.ToUpperInvariant(letter);
            keybd_event(0x5B, 0, 0, IntPtr.Zero);
            keybd_event(vk, 0, 0, IntPtr.Zero);
            keybd_event(vk, 0, 2, IntPtr.Zero);
            keybd_event(0x5B, 0, 2, IntPtr.Zero);
        }

        public static void QuickSettings() { Win('A'); }        // Windows' own panel: Wi-Fi, Bluetooth, brightness, output device
        public static void NotificationsAndCalendar() { Win('N'); }
    }
}

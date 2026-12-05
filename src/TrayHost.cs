// Slate: other apps' tray icons in the panel (feature 2, experimental, off unless Settings.TrayIcons is on).
// Slate owns a hidden, top-most window of the taskbar's class "Shell_TrayWnd". Windows sends every app's
// Shell_NotifyIcon call to the first window of that class, so Slate reads the icons, tooltips and callback messages,
// draws them under the clock, and sends clicks back to the owning app. Every message is ALSO passed on to Explorer's
// own (hidden) tray, so Explorer's tray stays complete: the Peek button, a Slate exit and a Slate crash all leave it whole.
// Not provided: Windows 11's own network, volume and battery icons (Explorer draws those itself and never sends them),
// and balloons (Explorer still gets them, and turns them into toasts).
// The host window lives on its own thread with its own message loop: while it exists every app's tray call and every
// appbar call on the PC waits on it, and Slate's UI thread sometimes does slow work.
// Shutdown is safe from any thread and more than once (Slate also calls it from its last-chance crash handler, before
// the taskbar is handed back).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Slate
{
    public class TrayIcon
    {
        public IntPtr Owner;            // the app's window that receives the icon's mouse messages
        public uint Id;
        public Guid Guid;
        public uint CallbackMessage;
        public uint Version;
        public string Tip = "";
        public ImageSource Image;
        public bool Hidden;
        public string Key = "";         // the GUID, or the owner window and id: how Windows tells icons apart

        public TrayIcon Copy() { return (TrayIcon)MemberwiseClone(); }
    }

    public static class TrayHost
    {
        public static bool Active { get; private set; }
        public static readonly List<TrayIcon> Icons = new List<TrayIcon>(); // UI thread only: what the panel shows
        public static event Action Changed;                                // on the UI thread, after Icons changed

        /* ---- the wire format (undocumented; from ManagedShell and ReactOS). Handles travel as 32 bits whatever the sender's
           bitness. 956 and 964 bytes by arithmetic, not measured on this build: so cbData and the signature are checked. ---- */
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NidWire
        {
            public int cbSize; public uint hWnd, uID, uFlags, uCallbackMessage, hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public int dwState, dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uVersion; // also uTimeout
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags; public Guid guidItem; public uint hBalloonIcon;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct ShellTrayData { public int Signature; public uint Message; public NidWire Nid; }
        [StructLayout(LayoutKind.Sequential)] struct IconIdentifier { public int dwMagic, dwMessage, cbSize, dwPadding; public uint hWnd, uID; public Guid guidItem; }
        [StructLayout(LayoutKind.Sequential)] struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WNDCLASSEX { public int cbSize, style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra; public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string lpszMenuName, lpszClassName; public IntPtr hIconSm; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

        delegate IntPtr WndProcFn(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ushort RegisterClassExW(ref WNDCLASSEX c);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool UnregisterClassW(string cls, IntPtr inst);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowExW(int ex, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);
        [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string name);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SendNotifyMessageW(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, int flags, int timeout, out IntPtr result);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint pid);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern uint GetDoubleClickTime();
        [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint msg, int action, IntPtr info);

        const int Signature = 0x34753423;
        const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
        const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_STATE = 0x8, NIF_GUID = 0x20;
        const uint WM_COPYDATA = 0x4A, WM_ACTIVATEAPP = 0x1C, WM_COMMAND = 0x111, WM_USER = 0x400, WM_WINDOWPOSCHANGED = 0x47;
        const uint NIN_SELECT = 0x400, NIN_KEYSELECT = 0x401, NIN_POPUPOPEN = 0x406, NIN_POPUPCLOSE = 0x407, WM_CONTEXTMENU = 0x7B;
        const int SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_BOTTOM = new IntPtr(1), HWND_BROADCAST = new IntPtr(0xFFFF);
        static readonly uint OwnPid = (uint)Process.GetCurrentProcess().Id;

        /* ---- the icon list itself: pure, so the self-test can drive it ---- */
        sealed class Model
        {
            public readonly Dictionary<string, TrayIcon> ByKey = new Dictionary<string, TrayIcon>();
            public readonly List<string> Order = new List<string>();

            // True when the message was taken in. NIM_MODIFY of an icon not seen yet adds it (it was added before Slate listened).
            public bool Take(uint message, NidWire nid, Func<IntPtr, bool> ours, Func<IntPtr, ImageSource> image)
            {
                var owner = Handle(nid.hWnd);
                bool byGuid = (nid.uFlags & NIF_GUID) != 0 && nid.guidItem != Guid.Empty;
                var key = KeyOf(byGuid ? nid.guidItem : Guid.Empty, owner, nid.uID);
                if (ours(owner)) return false; // Slate's own icon: Explorer has it, the panel does not need it
                TrayIcon ic;
                ByKey.TryGetValue(key, out ic);
                if (message == NIM_DELETE) { if (ic == null) return false; Remove(key); return true; }
                if (message == NIM_SETVERSION) { if (ic == null) return false; ic.Version = nid.uVersion; return true; }
                if (message != NIM_ADD && message != NIM_MODIFY) return false; // NIM_SETFOCUS and anything unknown: Explorer's business
                if (ic == null) { ic = new TrayIcon { Key = key, Guid = byGuid ? nid.guidItem : Guid.Empty }; ByKey[key] = ic; Order.Add(key); }
                ic.Owner = owner; ic.Id = nid.uID; // a GUID icon keeps its key when its app restarts with a new window
                if ((nid.uFlags & NIF_MESSAGE) != 0) ic.CallbackMessage = nid.uCallbackMessage;
                if ((nid.uFlags & NIF_ICON) != 0) ic.Image = image(Handle(nid.hIcon));
                if ((nid.uFlags & NIF_TIP) != 0) ic.Tip = nid.szTip ?? "";
                if ((nid.uFlags & NIF_STATE) != 0 && (nid.dwStateMask == 0 || (nid.dwStateMask & 1) != 0)) ic.Hidden = (nid.dwState & 1) != 0; // NIS_HIDDEN
                return true;
            }

            public void Remove(string key) { ByKey.Remove(key); Order.Remove(key); }
            public void Clear() { ByKey.Clear(); Order.Clear(); }

            public TrayIcon Find(Guid guid, IntPtr owner, uint id)
            {
                TrayIcon ic;
                if (guid != Guid.Empty && ByKey.TryGetValue(KeyOf(guid, IntPtr.Zero, 0), out ic)) return ic;
                if (ByKey.TryGetValue(KeyOf(Guid.Empty, owner, id), out ic)) return ic;
                return ByKey.Values.FirstOrDefault(i => i.Owner == owner && i.Id == id);
            }
        }

        // 32-bit handles are sign-extended, as Windows does when it hands them to 64-bit code.
        static IntPtr Handle(uint h) { return new IntPtr(unchecked((int)h)); }
        static string KeyOf(Guid guid, IntPtr owner, uint id) { return guid != Guid.Empty ? "g:" + guid.ToString("N") : "w:" + owner.ToInt64().ToString("X") + ":" + id; }
        static int MakeLParam(int lo, int hi) { return unchecked((int)((uint)(ushort)lo | ((uint)(ushort)hi << 16))); }

        static bool TryParse(byte[] data, int cbData, out uint message, out NidWire nid)
        {
            message = 0; nid = default(NidWire);
            if (data == null || cbData < Marshal.SizeOf(typeof(ShellTrayData)) || data.Length < cbData) return false;
            var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var d = (ShellTrayData)Marshal.PtrToStructure(pin.AddrOfPinnedObject(), typeof(ShellTrayData));
                if (d.Signature != Signature) return false;
                message = d.Message; nid = d.Nid;
                return true;
            }
            finally { pin.Free(); }
        }

        static ImageSource ToImage(IntPtr hIcon)
        {
            if (hIcon == IntPtr.Zero) return null;
            try { var s = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); s.Freeze(); return s; }
            catch { return null; } // the app freed it already, or it is not an icon
        }

        // A mouse message for an icon, packed the way its version expects (version 4: the anchor point, and the id beside the message).
        public static void PackCallback(uint version, uint id, uint msg, int x, int y, out IntPtr wParam, out IntPtr lParam)
        {
            if (version > 3) { wParam = new IntPtr(MakeLParam(x, y)); lParam = new IntPtr(unchecked((int)((msg & 0xFFFF) | (id << 16)))); }
            else { wParam = new IntPtr(unchecked((int)id)); lParam = new IntPtr(unchecked((int)msg)); }
        }

        /* ---- the host: its own thread, window and message loop ---- */
        static readonly object gate = new object();       // guards model and rects (the host thread writes, the UI thread reads)
        static readonly Model model = new Model();
        static readonly Dictionary<string, Rect> rects = new Dictionary<string, Rect>(); // screen pixels of buttons on show
        static WndProcFn proc;                             // kept alive for the life of the process
        static Dispatcher hostDisp, uiDisp;
        static volatile IntPtr own;
        static IntPtr notifyChild, explorer;
        static uint taskbarCreated;
        static DateTime ownBroadcastUntil;
        static volatile bool sawIcons;
        static DispatcherTimer watchdog, rebroadcast;      // host thread, one-shot each
        static int publishQueued, explorerPid;
        static bool loggedAppbar, loggedBlocked, rowAdded;

        public static void Init()
        {
            if (!rowAdded)
            {
                rowAdded = true;
                Ext.AddSettingsRow("prefs", 130, w => SettingsWindow.SetRow(null, "Tray icons in the panel (experimental)",
                    "Other apps' tray icons show under the clock, whenever the clock shows. Windows keeps its own network, volume and battery icons to itself, and the tray button still brings up the full tray."
                    + (Store.Current.Settings.TrayIcons && ClockInPanel() && !Active ? " Not available on this PC right now." : ""),
                    SettingsWindow.Switch(Store.Current.Settings.TrayIcons, v => w.SaveSettings(x => x.TrayIcons = v))));
            }
            // The host runs only while the icons can be seen, so start and stop it as the status rows come and go.
            var sb = SlateApp.Sidebar;
            if (sb != null && onStatusFollow == null) { onStatusFollow = shown => Apply(Store.Current.Settings.TrayIcons); sb.StatusShownChanged += onStatusFollow; }
            Apply(Store.Current.Settings.TrayIcons);
        }

        static Action<bool> onStatusFollow;

        // The status rows (and so the strip) show only with the taskbar hidden or the clock kept in the panel. While they
        // cannot show, the host stays off: first in line for every app's tray calls, it would make each of them wait on Slate for nothing.
        static bool ClockInPanel() { var st = Store.Current.Settings; return st.HideTaskbar || st.ShowStatusAlways; }

        public static void Shutdown()
        {
            var sb = SlateApp.Sidebar;
            if (sb != null && onStatusFollow != null) sb.StatusShownChanged -= onStatusFollow; // nothing may start the host again on the way out
            onStatusFollow = null;
            Stop();
        }

        public static void Apply(bool on)
        {
            if (Paths.TestMode || !on || !ClockInPanel()) { Stop(); return; }
            if (Active) return;
            uiDisp = Dispatcher.CurrentDispatcher;
            string why = Start();
            if (why != null) { Log.Write("tray host refused: " + why); Stop(); Toast(); return; }
            Active = true;
            var sb = SlateApp.Sidebar;
            if (sb != null) { sb.StatusShownChanged += OnStatusShown; sb.OpenChanged += OnPanelOpen; }
            Log.Write("tray host on");
        }

        // Starts the thread and waits for its window. Null when it runs, otherwise why it did not.
        static string Start()
        {
            var sync = new object();
            bool done = false, abandoned = false;
            string why = null;
            Dispatcher disp = null;
            var ready = new ManualResetEvent(false);
            var t = new Thread(() =>
            {
                string w;
                try { w = Create(); } catch (Exception ex) { w = ex.Message; }
                lock (sync)
                {
                    // Too late (Slate stopped waiting), or refused: take down whatever was made, on this thread, and end.
                    if (abandoned || w != null) { TearDown(); if (!abandoned) { why = w; done = true; ready.Set(); } return; }
                    why = null; disp = Dispatcher.CurrentDispatcher; done = true; ready.Set();
                }
                Dispatcher.Run(); // pumps the window's messages until Stop shuts it down
            }) { IsBackground = true, Name = "Slate tray host" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            ready.WaitOne(5000);
            lock (sync)
            {
                if (!done) { abandoned = true; return "the host did not start within 5 s"; }
                if (why == null) hostDisp = disp;
                return why;
            }
        }

        // Host thread.
        static string Create()
        {
            // Another tray replacement (a top-most Shell_TrayWnd that is not Explorer's) already takes the traffic: leave it be.
            // Checked before Slate's own window exists, since that one is made top-most and would be in front at once.
            for (var w = FindWindowExW(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null); w != IntPtr.Zero; w = FindWindowExW(IntPtr.Zero, w, "Shell_TrayWnd", null))
            {
                uint pid;
                GetWindowThreadProcessId(w, out pid);
                if (pid != OwnPid && (GetWindowLongW(w, -20) & 0x8) != 0 && !IsExplorer(w)) return "another program already hosts the tray"; // GWL_EXSTYLE, WS_EX_TOPMOST
            }
            var inst = GetModuleHandleW(null);
            if (proc == null) proc = WndProc;
            foreach (var cls in new[] { "Shell_TrayWnd", "TrayNotifyWnd" })
            {
                var wc = new WNDCLASSEX { cbSize = Marshal.SizeOf(typeof(WNDCLASSEX)), style = 0x8, lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc), hInstance = inst, lpszClassName = cls }; // CS_DBLCLKS
                if (RegisterClassExW(ref wc) == 0)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != 1410) return "could not register the " + cls + " class (" + err + ")"; // 1410: still registered from an earlier turn on
                }
            }
            taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
            // Top-most tool window; popup, clip children and siblings. Never shown.
            var h = CreateWindowExW(0x8 | 0x80, "Shell_TrayWnd", "", unchecked((int)0x80000000) | 0x02000000 | 0x04000000, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
            if (h == IntPtr.Zero) return "could not create the window (" + Marshal.GetLastWin32Error() + ")";
            own = h;
            notifyChild = CreateWindowExW(0, "TrayNotifyWnd", null, 0x40000000, 0, 0, 0, 0, h, IntPtr.Zero, inst, IntPtr.Zero);
            // Explorer's tray takes tray calls from sandboxed and low-integrity apps; without this Windows would drop theirs at Slate's door.
            ChangeWindowMessageFilterEx(h, WM_COPYDATA, 1, IntPtr.Zero);
            Raise();
            // And once more after raising ours: one that is still in front of it wins, so leave it be.
            for (var w = FindWindowExW(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null); w != IntPtr.Zero && w != h; w = FindWindowExW(IntPtr.Zero, w, "Shell_TrayWnd", null))
                if (!IsExplorer(w)) return "another program already hosts the tray";
            // Apps add their icons again on this, so the ones registered before Slate started arrive too.
            ownBroadcastUntil = DateTime.UtcNow.AddSeconds(2);
            SendNotifyMessageW(HWND_BROADCAST, taskbarCreated, IntPtr.Zero, IntPtr.Zero);
            watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            watchdog.Tick += (s, e) =>
            {
                watchdog.Stop();
                if (!sawIcons) OnUi(() => Fallback("no tray icons arrived within 5 s"));
            };
            watchdog.Start();
            return null;
        }

        // Host thread: everything Create made goes again.
        static void TearDown()
        {
            if (watchdog != null) { watchdog.Stop(); watchdog = null; }
            if (rebroadcast != null) { rebroadcast.Stop(); rebroadcast = null; }
            var h = own;
            own = IntPtr.Zero;
            if (notifyChild != IntPtr.Zero) { DestroyWindow(notifyChild); notifyChild = IntPtr.Zero; }
            if (h != IntPtr.Zero) DestroyWindow(h);
            var inst = GetModuleHandleW(null);
            UnregisterClassW("TrayNotifyWnd", inst);
            UnregisterClassW("Shell_TrayWnd", inst);
        }

        // First in z-order among Shell_TrayWnd windows is how Windows picks where tray calls go.
        // Explorer's bar is left where it is, so Peek still shows it.
        static void Raise() { var h = own; if (h != IntPtr.Zero) SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); }

        static void Stop()
        {
            bool was = Active;
            Active = false;
            var d = Interlocked.Exchange(ref hostDisp, null);
            if (d != null)
            {
                try { d.Invoke(DispatcherPriority.Send, TimeSpan.FromSeconds(3), new Action(TearDown)); } catch (Exception ex) { Log.Write("tray host stop: " + ex.Message); }
                try { d.BeginInvokeShutdown(DispatcherPriority.Send); } catch { }
                // No TaskbarCreated on the way out: Explorer heard every icon change, so it already has them all.
            }
            lock (gate) { model.Clear(); rects.Clear(); }
            sawIcons = false;
            explorer = IntPtr.Zero;
            OnUi(() =>
            {
                var sb = SlateApp.Sidebar;
                if (sb != null) { sb.StatusShownChanged -= OnStatusShown; sb.OpenChanged -= OnPanelOpen; }
                bool had = Icons.Count > 0;
                Icons.Clear();
                ClearStrip();
                if (had) RaiseChanged();
            });
            if (was) Log.Write("tray host off");
        }

        static void Fallback(string why)
        {
            if (!Active) return;
            Log.Write("tray host gave up: " + why);
            Stop();
            Toast();
        }

        static void Toast()
        {
            var sb = SlateApp.Sidebar;
            if (sb != null) sb.ShowToast("Tray icons are not available here, the tray button still works", false);
        }

        // Runs on the UI thread: now if this is it, otherwise queued. Nothing on the host thread ever waits for the UI.
        static void OnUi(Action a)
        {
            var d = uiDisp ?? (Application.Current != null ? Application.Current.Dispatcher : null);
            if (d == null) return;
            if (d.CheckAccess()) Ext.Safely("tray host", a);
            else try { d.BeginInvoke(new Action(() => Ext.Safely("tray host", a))); } catch { }
        }

        static bool IsExplorer(IntPtr hwnd)
        {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0 || pid == OwnPid) return false;
            if (pid == explorerPid) return true;
            try
            {
                using (var p = Process.GetProcessById((int)pid))
                    if (string.Equals(p.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase)) { explorerPid = (int)pid; return true; }
            }
            catch { }
            return false;
        }

        static IntPtr Explorer()
        {
            if (explorer == IntPtr.Zero || !IsWindow(explorer)) explorer = TaskbarControl.ExplorerTray();
            return explorer;
        }

        // Explorer's answer to the same message. WM_USER+372 is posted, as Explorer's own callers do.
        static IntPtr Forward(uint msg, IntPtr w, IntPtr l)
        {
            var ex = Explorer();
            if (ex == IntPtr.Zero) return IntPtr.Zero;
            if (msg == WM_USER + 372) { PostMessageW(ex, msg, w, l); return IntPtr.Zero; }
            IntPtr r;
            return SendMessageTimeoutW(ex, msg, w, l, 0x2, 2000, out r) == IntPtr.Zero ? IntPtr.Zero : r; // SMTO_ABORTIFHUNG
        }

        // Host thread. Never throws: an exception here would cross into Windows.
        static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l)
        {
            try
            {
                if (hwnd == IntPtr.Zero || hwnd != own) return DefWindowProcW(hwnd, msg, w, l); // the TrayNotifyWnd child, or not ours yet
                if (msg == WM_COPYDATA) return CopyData(w, l);
                if (msg == WM_WINDOWPOSCHANGED)
                {
                    // Never shown, whoever asks (some apps "show the taskbar" when they mean to restore it).
                    int flags = Marshal.ReadInt32(l, IntPtr.Size * 2 + 16); // WINDOWPOS.flags
                    if ((flags & SWP_SHOWWINDOW) != 0) SetWindowLongW(hwnd, -16, GetWindowLongW(hwnd, -16) & ~0x10000000);
                    return DefWindowProcW(hwnd, msg, w, l);
                }
                if (msg == taskbarCreated && taskbarCreated != 0)
                {
                    if (DateTime.UtcNow < ownBroadcastUntil) return IntPtr.Zero; // our own
                    // Explorer restarted: get back in front, then ask again, since quick apps may have re-added to Explorer first.
                    Raise();
                    explorer = IntPtr.Zero;
                    if (rebroadcast == null)
                    {
                        rebroadcast = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                        rebroadcast.Tick += (s, e) =>
                        {
                            rebroadcast.Stop();
                            if (own == IntPtr.Zero) return;
                            Raise();
                            ownBroadcastUntil = DateTime.UtcNow.AddSeconds(2);
                            SendNotifyMessageW(HWND_BROADCAST, taskbarCreated, IntPtr.Zero, IntPtr.Zero);
                        };
                    }
                    rebroadcast.Stop();
                    rebroadcast.Start();
                    return IntPtr.Zero;
                }
                // Registered messages (0xC000 and up) are broadcasts that Explorer gets itself: passing them on would double them.
                if (msg == WM_ACTIVATEAPP || msg == WM_COMMAND || (msg >= WM_USER && msg < 0xC000)) return Forward(msg, w, l);
                return DefWindowProcW(hwnd, msg, w, l);
            }
            catch (Exception ex)
            {
                try { Log.Write("tray host message " + msg + " failed: " + ex.Message); } catch { }
                return IntPtr.Zero;
            }
        }

        static IntPtr CopyData(IntPtr w, IntPtr l)
        {
            var cds = (COPYDATASTRUCT)Marshal.PtrToStructure(l, typeof(COPYDATASTRUCT));
            long kind = cds.dwData.ToInt64();
            if (kind == 1 && cds.lpData != IntPtr.Zero && cds.cbData > 0 && cds.cbData <= 65536)
            {
                var buf = new byte[cds.cbData];
                Marshal.Copy(cds.lpData, buf, 0, cds.cbData);
                uint message; NidWire nid;
                bool took = false;
                if (TryParse(buf, cds.cbData, out message, out nid))
                {
                    if (message == NIM_ADD || message == NIM_MODIFY) sawIcons = true; // the channel works, even if the only icon is Slate's own
                    // The picture is converted here and now, before the app can free its icon.
                    lock (gate) took = model.Take(message, nid, h => { uint pid; GetWindowThreadProcessId(h, out pid); return pid == OwnPid; }, ToImage);
                    if (took) QueuePublish();
                }
                var r = Forward(WM_COPYDATA, w, l); // always: Explorer's hidden tray stays complete
                return took ? new IntPtr(1) : r;
            }
            if (kind == 3 && cds.lpData != IntPtr.Zero && cds.cbData >= Marshal.SizeOf(typeof(IconIdentifier)))
            {
                // Shell_NotifyIconGetRect: an app placing its flyout next to its icon. Answered only while the icon is on show.
                var id = (IconIdentifier)Marshal.PtrToStructure(cds.lpData, typeof(IconIdentifier));
                Rect rc = Rect.Empty;
                lock (gate)
                {
                    var ic = model.Find(id.guidItem, Handle(id.hWnd), id.uID);
                    if (ic != null && rects.ContainsKey(ic.Key)) rc = rects[ic.Key];
                }
                if (!rc.IsEmpty)
                    return id.dwMessage == 1 ? new IntPtr(MakeLParam((int)rc.Left, (int)rc.Top)) : new IntPtr(MakeLParam((int)rc.Width, (int)rc.Height));
                return Forward(WM_COPYDATA, w, l);
            }
            // Appbar messages (0) and anything else go to Explorer unchanged. Logged once, for the by-hand check of appbar calls.
            var res = Forward(WM_COPYDATA, w, l);
            if (kind == 0 && !loggedAppbar) { loggedAppbar = true; Log.Write("tray host: first appbar message from another app passed to Explorer, " + cds.cbData + " bytes, answer " + res.ToInt64()); }
            return res;
        }

        static void QueuePublish()
        {
            if (Interlocked.Exchange(ref publishQueued, 1) == 0) OnUi(Publish);
        }

        /* ---- from here on, the UI thread (TaskbarControl's calls included) ---- */
        static void Publish()
        {
            Interlocked.Exchange(ref publishQueued, 0);
            List<TrayIcon> now;
            lock (gate) now = model.Order.Select(k => model.ByKey[k].Copy()).ToList();
            if (!Active) now.Clear();
            Icons.Clear();
            Icons.AddRange(now);
            ShowStrip();
            RaiseChanged();
        }

        static void RaiseChanged() { var h = Changed; if (h != null) Ext.Safely("tray icons changed handler", () => h()); }

        // From TaskbarControl.Enforce, about once a second: puts the host back in front when Explorer got there first.
        public static void KeepFirst()
        {
            var h = own;
            if (!Active || h == IntPtr.Zero) return;
            var first = FindWindowW("Shell_TrayWnd", null);
            if (first == h || first == IntPtr.Zero) return;
            if (!IsExplorer(first)) { Fallback("another program took over the tray"); return; }
            var d = hostDisp;
            if (d != null) try { d.BeginInvoke(new Action(Raise)); } catch { }
        }

        // Runs one of Slate's own appbar calls with the host out of the way, so Windows delivers it straight to Explorer.
        // (shell32 sends appbar calls to the first Shell_TrayWnd, and its shared memory passed on through Slate is unverified.)
        public static T Bypass<T>(Func<T> call)
        {
            var h = own;
            if (!Active || h == IntPtr.Zero) return call();
            SetWindowPos(h, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            try { return call(); }
            finally { if (own == h) SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); }
        }

        /* ---- the strip of icons in the panel ---- */
        static WrapPanel strip;
        static readonly Dictionary<string, Button> buttons = new Dictionary<string, Button>();
        static bool stripStale;
        static string lastDownKey;
        static DateTime lastDownAt;

        static void OnStatusShown(bool shown) { if (shown && stripStale) Publish(); }
        static void OnPanelOpen(bool open) { if (open && Sweep()) Publish(); }

        // Icons whose app went away without saying so (it crashed, say). True when any went.
        static bool Sweep()
        {
            bool any = false;
            lock (gate)
                foreach (var k in model.Order.ToList())
                    if (!IsWindow(model.ByKey[k].Owner)) { model.Remove(k); rects.Remove(k); any = true; }
            return any;
        }

        static void ClearStrip()
        {
            buttons.Clear();
            if (strip == null) return;
            var parent = strip.Parent as Panel;
            if (parent != null) parent.Children.Remove(strip);
            strip = null;
        }

        static void ShowStrip()
        {
            var sb = SlateApp.Sidebar;
            if (sb == null || sb.TraySlot == null) return;
            if (!Active) { ClearStrip(); return; }
            if (!sb.StatusShown) { stripStale = true; return; } // drawn when the status rows come into view
            stripStale = false;
            if (strip == null)
            {
                strip = new WrapPanel { Width = 280, Margin = new Thickness(10, 0, 10, 2), HorizontalAlignment = HorizontalAlignment.Left };
                strip.IsVisibleChanged += (s, e) => { if (!(bool)e.NewValue) lock (gate) rects.Clear(); }; // GetRect answers only while on show
                sb.TraySlot.Children.Add(strip);
            }
            var shown = Icons.Where(i => !i.Hidden).ToList();
            foreach (var k in buttons.Keys.Where(k => !shown.Any(i => i.Key == k)).ToList()) buttons.Remove(k);
            foreach (var ic in shown)
            {
                Button b;
                if (!buttons.TryGetValue(ic.Key, out b)) buttons[ic.Key] = b = MakeButton(ic.Key);
                var g = (Grid)b.Content;
                var img = (Image)g.Children[0];
                if (img.Source != ic.Image) img.Source = ic.Image;
                g.Children[1].Visibility = ic.Image == null ? Visibility.Visible : Visibility.Collapsed;
                object tip = string.IsNullOrWhiteSpace(ic.Tip) ? null : ic.Tip;
                if (!Equals(b.ToolTip, tip)) b.ToolTip = tip;
            }
            // The children change only when the set or order did: taking out the button under the pointer would end its hover.
            var want = shown.Select(i => buttons[i.Key]).ToList();
            if (!want.SequenceEqual(strip.Children.OfType<Button>()))
            {
                strip.Children.Clear();
                foreach (var b in want) strip.Children.Add(b);
            }
            strip.Visibility = want.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        static Button MakeButton(string key)
        {
            // 20 DIPs: tray pictures are drawn for 16, so 24 would blur most of them.
            var img = new Image { Width = 20, Height = 20, Stretch = Stretch.Uniform, FlowDirection = FlowDirection.LeftToRight }; // WPF flips an Image under a mirrored (right-edge) panel
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var g = new Grid();
            g.Children.Add(img);
            g.Children.Add(Ui.Icon("", 14, "Ink2")); // until the app sends a picture
            var b = new Button { Style = Ui.Style("IconButton"), Content = g, Tag = key };
            // Reachable from the keyboard: the spoken name is the icon's own tooltip, Enter or Space is its click and the
            // menu key its right-click, sent the way the icon's version expects keyboard use (NIN_KEYSELECT, WM_CONTEXTMENU),
            // aimed at the button's middle rather than wherever the pointer happens to be.
            A11y.NameFromTip(b);
            A11y.Help(b, "Notification area icon. Enter opens it, the menu key opens its menu.");
            b.Focusable = true;
            b.PreviewKeyDown += (s, e) =>
            {
                bool select = e.Key == Key.Enter || e.Key == Key.Space;
                bool menu = A11y.IsMenuKey(e.Key, e.SystemKey, Keyboard.Modifiers);
                if (!select && !menu) return;
                e.Handled = true;
                Remember(b, key);
                var ic = Icons.FirstOrDefault(i => i.Key == key);
                if (ic == null) return;
                POINT mid;
                try { var c = b.PointToScreen(new Point(b.ActualWidth / 2, b.ActualHeight / 2)); mid = new POINT { X = (int)c.X, Y = (int)c.Y }; }
                catch { GetCursorPos(out mid); }
                if (select) { if (ic.Version >= 3) Send(key, NIN_KEYSELECT, false, mid); else { Send(key, 0x201, false, mid); Send(key, 0x202, false, mid); } }
                else { if (ic.Version >= 3) Send(key, WM_CONTEXTMENU, false, mid); else { Send(key, 0x204, false, mid); Send(key, 0x205, false, mid); } }
            };
            b.MouseEnter += (s, e) => { Remember(b, key); Send(key, 0x200, true); }; // WM_MOUSEMOVE (+ NIN_POPUPOPEN)
            b.MouseLeave += (s, e) => Send(key, NIN_POPUPCLOSE, false);
            b.PreviewMouseDown += (s, e) =>
            {
                Remember(b, key);
                if (e.ChangedButton == MouseButton.Left)
                {
                    bool dbl = lastDownKey == key && (DateTime.UtcNow - lastDownAt).TotalMilliseconds <= GetDoubleClickTime();
                    lastDownKey = dbl ? null : key;
                    lastDownAt = DateTime.UtcNow;
                    Send(key, dbl ? 0x203u : 0x201u, false);
                }
                else if (e.ChangedButton == MouseButton.Right) Send(key, 0x204, false);
                else if (e.ChangedButton == MouseButton.Middle) Send(key, 0x207, false);
            };
            b.PreviewMouseUp += (s, e) =>
            {
                if (e.ChangedButton == MouseButton.Left) Send(key, 0x202, false);
                else if (e.ChangedButton == MouseButton.Right) { Send(key, 0x205, false); e.Handled = true; } // the app's menu, not the panel's
                else if (e.ChangedButton == MouseButton.Middle) Send(key, 0x208, false);
            };
            return b;
        }

        // The button's place on screen, for Shell_NotifyIconGetRect, taken whenever the pointer reaches it.
        static void Remember(Button b, string key)
        {
            try
            {
                var a = b.PointToScreen(new Point(0, 0));
                var z = b.PointToScreen(new Point(b.ActualWidth, b.ActualHeight));
                lock (gate) rects[key] = new Rect(a, z);
            }
            catch { }
        }

        // One mouse message to the icon's app, then what its version expects after it.
        static void Send(string key, uint msg, bool hover) { Send(key, msg, hover, null); }

        static void Send(string key, uint msg, bool hover, POINT? at)
        {
            var ic = Icons.FirstOrDefault(i => i.Key == key);
            if (ic == null) return;
            if (!IsWindow(ic.Owner))
            {
                lock (gate) { model.Remove(key); rects.Remove(key); }
                Publish();
                return;
            }
            if (ic.CallbackMessage == 0) return; // the app asked for no messages
            if (msg == NIN_POPUPCLOSE && ic.Version <= 3) return;
            POINT p;
            if (at.HasValue) p = at.Value; else GetCursorPos(out p);
            if (msg == 0x201 || msg == 0x203 || msg == 0x204 || msg == 0x207 || msg == NIN_KEYSELECT || (msg == WM_CONTEXTMENU && at.HasValue))
            {
                uint pid;
                GetWindowThreadProcessId(ic.Owner, out pid);
                AllowSetForegroundWindow(pid); // so the app's menu or window can come to the front, and close again properly
            }
            var then = new List<uint> { msg };
            if (msg == 0x202 && ic.Version >= 3) then.Add(NIN_SELECT);
            if (msg == 0x205 && ic.Version >= 3) then.Add(WM_CONTEXTMENU);
            if (hover && ic.Version > 3) then.Add(NIN_POPUPOPEN);
            foreach (var m in then)
            {
                IntPtr wp, lp;
                PackCallback(ic.Version, ic.Id, m, p.X, p.Y, out wp, out lp);
                if (!SendNotifyMessageW(ic.Owner, ic.CallbackMessage, wp, lp) && !loggedBlocked)
                {
                    loggedBlocked = true; // most likely an app running as administrator, which Windows shields from Slate
                    Log.Write("tray click not delivered (" + Marshal.GetLastWin32Error() + ")");
                }
            }
        }

        public static void SelfTest(Action<bool, string> check, string root)
        {
            check(Marshal.SizeOf(typeof(NidWire)) == 956 && Marshal.SizeOf(typeof(ShellTrayData)) == 964,
                "tray host: the wire NOTIFYICONDATA is 956 bytes and SHELLTRAYDATA 964 (" + Marshal.SizeOf(typeof(NidWire)) + ", " + Marshal.SizeOf(typeof(ShellTrayData)) + ")");

            Func<uint, NidWire, int, byte[]> wire = (message, nid, sig) =>
            {
                var d = new ShellTrayData { Signature = sig, Message = message, Nid = nid };
                var buf = new byte[Marshal.SizeOf(typeof(ShellTrayData))];
                var pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
                try { Marshal.StructureToPtr(d, pin.AddrOfPinnedObject(), false); } finally { pin.Free(); }
                return buf;
            };
            Func<NidWire> blank = () => new NidWire { cbSize = 956, szTip = "", szInfo = "", szInfoTitle = "" };
            Func<IntPtr, bool> notOurs = h => false;

            var add = blank(); add.hWnd = 0x1234; add.uID = 7; add.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP; add.uCallbackMessage = 0x8001; add.hIcon = 0; add.szTip = "Hello";
            var bytes = wire(NIM_ADD, add, Signature);
            uint msg; NidWire got;
            bool parsed = TryParse(bytes, bytes.Length, out msg, out got);
            var m = new Model();
            bool took = parsed && m.Take(msg, got, notOurs, ToImage);
            var ic = m.ByKey.Values.FirstOrDefault();
            check(parsed && took && ic != null && m.ByKey.Count == 1 && ic.Id == 7 && ic.Owner == new IntPtr(0x1234) && ic.Tip == "Hello" && ic.CallbackMessage == 0x8001 && ic.Image == null && !ic.Hidden && ic.Key == "w:1234:7",
                "tray host: an added icon is read from the wire (id, window, tip, callback), and an empty icon handle gives no picture");

            check(!TryParse(wire(NIM_ADD, add, 0x12345678), 964, out msg, out got), "tray host: a message with the wrong signature is refused");
            check(!TryParse(bytes, 900, out msg, out got) && !TryParse(new byte[10], 10, out msg, out got), "tray host: a message shorter than SHELLTRAYDATA is refused");

            if (ic != null)
            {
                var mod = blank(); mod.hWnd = 0x1234; mod.uID = 7; mod.uFlags = NIF_STATE; mod.dwState = 1; mod.dwStateMask = 1;
                m.Take(NIM_MODIFY, mod, notOurs, ToImage);
                var ver = blank(); ver.hWnd = 0x1234; ver.uID = 7; ver.uVersion = 4;
                m.Take(NIM_SETVERSION, ver, notOurs, ToImage);
                check(m.ByKey.Count == 1 && ic.Hidden && ic.Version == 4 && ic.Tip == "Hello", "tray host: a modify hides the icon (NIS_HIDDEN), set version records 4, and untouched fields stay");
            }

            var late = blank(); late.hWnd = 0x2000; late.uID = 1; late.uFlags = NIF_TIP; late.szTip = "Late";
            check(m.Take(NIM_MODIFY, late, notOurs, ToImage) && m.ByKey.Count == 2, "tray host: a modify for an icon not seen yet adds it");
            check(m.Take(NIM_DELETE, late, notOurs, ToImage) && m.ByKey.Count == 1 && m.Order.Count == 1 && !m.Take(NIM_DELETE, late, notOurs, ToImage), "tray host: delete removes the icon, and a second delete is not taken");

            var g = Guid.NewGuid();
            var gid = blank(); gid.hWnd = 0x3000; gid.uID = 9; gid.uFlags = NIF_GUID | NIF_TIP; gid.guidItem = g; gid.szTip = "Guid";
            m.Take(NIM_ADD, gid, notOurs, ToImage);
            var again = gid; again.hWnd = 0x3100; again.szTip = "Again";
            m.Take(NIM_ADD, again, notOurs, ToImage); // the app restarted and added it again from a new window
            TrayIcon gi;
            check(m.ByKey.TryGetValue("g:" + g.ToString("N"), out gi) && m.ByKey.Count == 2 && gi.Owner == new IntPtr(0x3100) && gi.Tip == "Again" && m.Find(g, IntPtr.Zero, 0) == gi,
                "tray host: an icon with NIF_GUID is keyed by its GUID, and adding it again updates it rather than doubling it");

            var mine = blank(); mine.hWnd = 0x4000; mine.uID = 1; mine.uFlags = NIF_TIP;
            check(!m.Take(NIM_ADD, mine, h => h == new IntPtr(0x4000), ToImage) && m.ByKey.Count == 2, "tray host: Slate's own icon is left out");
            check(Handle(0xFFFF1234) == new IntPtr(unchecked((int)0xFFFF1234)) && Handle(0xFFFF1234).ToInt64() < 0, "tray host: 32-bit handles are sign-extended, as Windows does");

            IntPtr wp, lp;
            PackCallback(4, 7, 0x201, 100, 200, out wp, out lp);
            bool v4 = wp == new IntPtr(100 | (200 << 16)) && lp == new IntPtr(0x201 | (7 << 16));
            PackCallback(4, 7, 0x201, -5, 10, out wp, out lp);
            bool v4neg = (wp.ToInt64() & 0xFFFF) == 0xFFFB && ((wp.ToInt64() >> 16) & 0xFFFF) == 10;
            PackCallback(0, 7, 0x201, 100, 200, out wp, out lp);
            bool v0 = wp == new IntPtr(7) && lp == new IntPtr(0x201);
            check(v4 && v4neg && v0, "tray host: clicks are packed as point, then message and id, for version 4, and as id, then message, before that");

            Apply(true);
            check(Paths.TestMode && !Active && own == IntPtr.Zero && hostDisp == null, "tray host: turning it on in test mode leaves it off (no window of the taskbar's class)");
            check(Bypass(() => 41 + 1) == 42, "tray host: with the host off, Slate's appbar calls run straight through");
            Shutdown(); Shutdown();
            check(!Active && Icons.Count == 0, "tray host: Shutdown can be called twice");
        }
    }
}

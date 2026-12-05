// Slate stage two: standing in for the Windows taskbar.
//   OpenWindows     lists the windows the taskbar would show, and switches to, minimises or closes them.
//   TaskbarControl  hides the Windows taskbar (and gives its space back to apps), and puts it back exactly as it was.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Slate
{
    public class OpenWindow
    {
        public IntPtr Hwnd;
        public string Title = "";
        public string Exe = "";
        public string AppId = "";   // the identity Windows groups taskbar buttons by, when the window declares one
        public uint Pid;
        public bool Minimized;
    }

    public static class OpenWindows
    {
        delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr hwnd, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr hwnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, int msg, IntPtr w, IntPtr l, int flags, int timeout, out IntPtr result);
        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] static extern IntPtr GetClassLongPtr(IntPtr hwnd, int index);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, StringBuilder sb, ref int size);

        static readonly uint OwnPid = (uint)Process.GetCurrentProcess().Id;
        static readonly Dictionary<IntPtr, string> exeByWindow = new Dictionary<IntPtr, string>();
        static readonly Dictionary<IntPtr, string> appIdByWindow = new Dictionary<IntPtr, string>();
        static readonly Dictionary<string, ImageSource> iconByExe = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        public static bool IsOurs(IntPtr hwnd)
        {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            return pid == OwnPid;
        }

        public static IntPtr Foreground() { return GetForegroundWindow(); }

        // The same rule of thumb the taskbar and Alt+Tab use: visible, has a title, is not a tool window,
        // and is either unowned or explicitly marked as an app window. Windows hidden by the system ("cloaked") are skipped.
        static bool IsTaskWindow(IntPtr hwnd)
        {
            if (!IsWindowVisible(hwnd)) return false;
            long ex = GetWindowLongPtr(hwnd, -20).ToInt64();
            bool tool = (ex & 0x80) != 0, app = (ex & 0x40000) != 0;
            if (tool && !app) return false;
            if (GetWindow(hwnd, 4) != IntPtr.Zero && !app) return false; // has an owner (a dialog of another window)
            int cloaked;
            if (DwmGetWindowAttribute(hwnd, 14, out cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
            return true;
        }

        static string ExeOf(IntPtr hwnd)
        {
            string exe;
            if (exeByWindow.TryGetValue(hwnd, out exe)) return exe;
            exe = "";
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            var h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (h != IntPtr.Zero)
            {
                try
                {
                    var sb = new StringBuilder(1024);
                    int n = sb.Capacity;
                    if (QueryFullProcessImageNameW(h, 0, sb, ref n)) exe = sb.ToString();
                }
                finally { CloseHandle(h); }
            }
            exeByWindow[hwnd] = exe;
            return exe;
        }

        static readonly Dictionary<IntPtr, long> firstSeen = new Dictionary<IntPtr, long>();
        static long seenCounter;

        static readonly Dictionary<IntPtr, long> askedAt = new Dictionary<IntPtr, long>();
        static readonly Dictionary<IntPtr, int> askCount = new Dictionary<IntPtr, int>();
        static long pass;
        static long AskedAt(IntPtr hwnd) { long at; return askedAt.TryGetValue(hwnd, out at) ? at : -100; }

        // frontToBack: most recently used first (for the switcher). Otherwise a steady order, the order windows were first seen.
        public static List<OpenWindow> Snapshot(bool frontToBack = false)
        {
            pass++;
            var list = new List<OpenWindow>();
            var sb = new StringBuilder(512);
            EnumWindows((hwnd, l) =>
            {
                try
                {
                    if (!IsTaskWindow(hwnd)) return true;
                    uint pid;
                    GetWindowThreadProcessId(hwnd, out pid);
                    if (pid == OwnPid) return true;
                    sb.Clear();
                    GetWindowTextW(hwnd, sb, sb.Capacity);
                    var title = sb.ToString().Trim();
                    if (title.Length == 0) return true;
                    sb.Clear();
                    GetClassNameW(hwnd, sb, sb.Capacity);
                    var cls = sb.ToString();
                    if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return true;
                    string appId;
                    // Most windows never declare an identity, and asking is not free. A window with none is asked again a few
                    // times over its first twenty seconds (enough to catch one that declares it shortly after appearing), then left alone.
                    int asks;
                    askCount.TryGetValue(hwnd, out asks);
                    if (!appIdByWindow.TryGetValue(hwnd, out appId) || (appId.Length == 0 && asks < 4 && (pass - AskedAt(hwnd)) >= 5))
                    {
                        appId = AppIdentity.OfWindow(hwnd);
                        appIdByWindow[hwnd] = appId;
                        askedAt[hwnd] = pass;
                        askCount[hwnd] = asks + 1;
                    }
                    list.Add(new OpenWindow { Hwnd = hwnd, Title = title, Exe = ExeOf(hwnd), AppId = appId, Pid = pid, Minimized = IsIconic(hwnd) });
                }
                catch { }
                return true;
            }, IntPtr.Zero);
            foreach (var w in list) if (!firstSeen.ContainsKey(w.Hwnd)) firstSeen[w.Hwnd] = ++seenCounter;
            if (!frontToBack) list.Sort((a, b) => firstSeen[a.Hwnd].CompareTo(firstSeen[b.Hwnd]));
            // Forget windows that have gone, so handles that get reused are looked up afresh.
            if (exeByWindow.Count > list.Count || appIdByWindow.Count > list.Count || firstSeen.Count > list.Count)
            {
                var alive = new HashSet<IntPtr>();
                foreach (var w in list) alive.Add(w.Hwnd);
                foreach (var k in new List<IntPtr>(exeByWindow.Keys)) if (!alive.Contains(k)) { exeByWindow.Remove(k); appIdByWindow.Remove(k); firstSeen.Remove(k); askedAt.Remove(k); askCount.Remove(k); }
            }
            return list;
        }

        public static void Activate(IntPtr hwnd)
        {
            if (!IsWindow(hwnd)) return;
            if (IsIconic(hwnd)) ShowWindow(hwnd, 9); // restore
            SetForegroundWindow(hwnd);
        }

        public static void Minimize(IntPtr hwnd) { if (IsWindow(hwnd)) ShowWindow(hwnd, 6); }
        public static void Close(IntPtr hwnd) { if (IsWindow(hwnd)) PostMessageW(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero); } // WM_CLOSE: the app can still ask to save

        public static ImageSource IconFor(OpenWindow w)
        {
            // Store apps all run inside one host program, so the program's own icon would be wrong: ask the window instead.
            bool hosted = w.Exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);
            if (!hosted && w.Exe.Length > 0)
            {
                ImageSource cached;
                if (iconByExe.TryGetValue(w.Exe, out cached)) return cached;
                var img = Shell.ItemImage(w.Exe, 64);
                if (img != null) { iconByExe[w.Exe] = img; return img; }
            }
            try
            {
                IntPtr icon;
                SendMessageTimeoutW(w.Hwnd, 0x007F, (IntPtr)1, IntPtr.Zero, 0x2, 60, out icon); // WM_GETICON, big, abort if hung
                if (icon == IntPtr.Zero) icon = GetClassLongPtr(w.Hwnd, -14);                      // GCLP_HICON
                if (icon == IntPtr.Zero) return null;
                var src = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            catch { return null; }
        }
    }

    // Works out which panel entry an open window belongs to, the way the Windows taskbar groups buttons:
    // by the app identity the window declares where there is one, otherwise by the program it runs from.
    public static class AppIdentity
    {
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PROPERTYKEY { public Guid fmtid; public uint pid; }
        [StructLayout(LayoutKind.Explicit, Size = 24)] struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr p; }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
            [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
            [PreserveSig] int Commit();
        }
        [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bindContext, int flags, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT value);

        static string ReadAppId(IPropertyStore store)
        {
            var key = new PROPERTYKEY { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 }; // System.AppUserModel.ID
            PROPVARIANT v;
            if (store.GetValue(ref key, out v) != 0) return "";
            try { return v.vt == 31 && v.p != IntPtr.Zero ? Marshal.PtrToStringUni(v.p) ?? "" : ""; } // 31 = a text value
            finally { PropVariantClear(ref v); }
        }

        public static string OfWindow(IntPtr hwnd)
        {
            IPropertyStore store = null;
            try
            {
                var iid = typeof(IPropertyStore).GUID;
                if (SHGetPropertyStoreForWindow(hwnd, ref iid, out store) != 0 || store == null) return "";
                return ReadAppId(store);
            }
            catch { return ""; }
            finally { if (store != null) Marshal.ReleaseComObject(store); }
        }

        public static string OfShortcut(string path)
        {
            IPropertyStore store = null;
            try
            {
                var iid = typeof(IPropertyStore).GUID;
                if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out store) != 0 || store == null) return "";
                return ReadAppId(store);
            }
            catch { return ""; }
            finally { if (store != null) Marshal.ReleaseComObject(store); }
        }

        class Key { public string Exe = "", AppId = "", WebAppId = "", Args = ""; }
        static readonly Dictionary<string, Key> keys = new Dictionary<string, Key>();

        static Key KeyFor(AppEntry app)
        {
            Key k;
            var cacheKey = app.Id + "|" + app.Target;
            if (keys.TryGetValue(cacheKey, out k)) return k;
            k = new Key();
            try
            {
                if (app.Kind == "aumid") k.AppId = app.Target;
                else if (app.Kind == "file") k.Exe = app.Target;
                else
                {
                    var link = Shell.ResolveLink(app.Target);
                    k.Exe = link.Target ?? "";
                    k.Args = (link.Args ?? "").Trim();
                    k.AppId = OfShortcut(app.Target);
                    // A website installed as an app (Chrome, Edge): its shortcut starts the browser with an app id.
                    var m = System.Text.RegularExpressions.Regex.Match(link.Args ?? "", "--app-id=([A-Za-z0-9]+)");
                    if (m.Success) k.WebAppId = m.Groups[1].Value;
                }
            }
            catch { }
            keys[cacheKey] = k;
            return k;
        }

        // How a program was started, used to tell two shortcuts to the same program apart. Looked up once per process.
        static readonly Dictionary<uint, string> commandLines = new Dictionary<uint, string>();
        static string CommandLineOf(uint pid)
        {
            string line;
            if (commandLines.TryGetValue(pid, out line)) return line;
            line = "";
            try
            {
                using (var search = new System.Management.ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId = " + pid))
                    foreach (System.Management.ManagementObject o in search.Get()) { line = o["CommandLine"] as string ?? ""; o.Dispose(); break; }
            }
            catch { }
            if (commandLines.Count > 300) commandLines.Clear();
            commandLines[pid] = line;
            return line;
        }

        static string Squash(string s) { return System.Text.RegularExpressions.Regex.Replace(s ?? "", "[\\s\"]+", " ").Trim().ToLowerInvariant(); }

        // The panel entry a window belongs to. When several entries point at the same program (two shortcuts with
        // different options, say), the one whose options the program was actually started with wins; failing that,
        // the one whose name appears in the window's title; failing that, the plain shortcut with no options.
        public static AppEntry BestOwner(IList<AppEntry> apps, OpenWindow w)
        {
            AppEntry first = null;
            List<AppEntry> several = null;
            foreach (var a in apps)
            {
                if (!Owns(a, w)) continue;
                if (first == null) { first = a; continue; }
                if (several == null) several = new List<AppEntry> { first };
                several.Add(a);
            }
            if (several == null) return first;
            string started = null;
            AppEntry best = first;
            double bestScore = double.MinValue;
            foreach (var a in several)
            {
                var k = KeyFor(a);
                double score = 0;
                if (k.AppId.Length > 0 && w.AppId.Length > 0 && string.Equals(k.AppId, w.AppId, StringComparison.OrdinalIgnoreCase)) score += 5; // the window names this exact shortcut's app
                if (k.Args.Length > 0)
                {
                    if (started == null) started = Squash(CommandLineOf(w.Pid));
                    score += (" " + started + " ").Contains(" " + Squash(k.Args) + " ") ? 3 : -1; // whole words, so "-P Home" does not match "-P Homework"
                }
                else score += 0.5;
                if (a.Name.Length > 2 && w.Title.IndexOf(a.Name, StringComparison.CurrentCultureIgnoreCase) >= 0) score += 1;
                if (score > bestScore) { bestScore = score; best = a; }
            }
            return best;
        }

        public static bool Owns(AppEntry app, OpenWindow w)
        {
            var k = KeyFor(app);
            if (k.AppId.Length > 0 && w.AppId.Length > 0 && string.Equals(k.AppId, w.AppId, StringComparison.OrdinalIgnoreCase)) return true;
            bool webAppWindow = w.AppId.IndexOf("_crx_", StringComparison.OrdinalIgnoreCase) >= 0 || w.AppId.IndexOf("_pwa_", StringComparison.OrdinalIgnoreCase) >= 0;
            if (k.WebAppId.Length > 0)
            {
                // Browsers build the window's identity from the app id, sometimes with separators added or the end cut off.
                var flat = w.AppId.Replace("_", "").Replace(".", "");
                return webAppWindow && (flat.IndexOf(k.WebAppId, StringComparison.OrdinalIgnoreCase) >= 0
                    || (k.WebAppId.Length >= 20 && flat.IndexOf(k.WebAppId.Substring(0, 20), StringComparison.OrdinalIgnoreCase) >= 0));
            }
            if (webAppWindow) return false; // a web app's window does not belong to the plain browser entry
            return k.Exe.Length > 0 && w.Exe.Length > 0 && string.Equals(k.Exe, w.Exe, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static class TaskbarControl
    {
        [StructLayout(LayoutKind.Sequential)]
        struct APPBARDATA { public int cbSize; public IntPtr hWnd; public int uCallbackMessage, uEdge; public int l, t, r, b; public IntPtr lParam; }
        [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(int msg, ref APPBARDATA data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);

        public static bool Hidden { get; private set; }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        static DateTime peekUntil = DateTime.MinValue;

        // Other programs' tray icons cannot be moved into Slate, so this brings the real taskbar up for a few seconds
        // with its tray focused. It stays for as long as the pointer is on it, then hides itself again.
        public static void Peek()
        {
            if (Paths.TestMode) return;
            if (!Hidden) { Keys.Win('B'); return; } // the taskbar is already showing: just put the keyboard on the tray
            peekUntil = DateTime.UtcNow.AddSeconds(7);
            foreach (var b in Bars()) ShowWindow(b, 8);
            Keys.Win('B'); // Windows' own shortcut: show the taskbar and put the keyboard on the tray
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr hwnd, System.Text.StringBuilder sb, int max);

        static bool TrayInUse()
        {
            var front = GetForegroundWindow();
            if (front == IntPtr.Zero) return false;
            var sb = new System.Text.StringBuilder(128);
            GetClassNameW(front, sb, sb.Capacity);
            var cls = sb.ToString();
            return cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd" || cls == "TopLevelWindowForOverflowXamlIsland" || cls == "NotifyIconOverflowWindow"
                || cls == "#32768" || cls == "Xaml_WindowedPopupClass"; // the tray, its overflow, or a menu opened from it
        }

        static bool Peeking()
        {
            if (DateTime.UtcNow < peekUntil)
            {
                if (TrayInUse()) peekUntil = DateTime.UtcNow.AddSeconds(3);
                POINT p;
                if (GetCursorPos(out p))
                    foreach (var b in Bars())
                    {
                        RECT r;
                        if (GetWindowRect(b, out r) && p.X >= r.L && p.X <= r.R && p.Y >= r.T - 4 && p.Y <= r.B) { peekUntil = DateTime.UtcNow.AddSeconds(3); break; } // still in use
                    }
                return true;
            }
            return false;
        }

        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        static readonly uint OwnPid = (uint)Process.GetCurrentProcess().Id;

        // Explorer's taskbar. Not FindWindow("Shell_TrayWnd"): with tray icons in the panel on, the first window of that
        // class is Slate's own hidden tray host, and hiding or restoring that would leave Explorer's bar as it was.
        internal static IntPtr ExplorerTray()
        {
            var w = IntPtr.Zero;
            while ((w = FindWindowExW(IntPtr.Zero, w, "Shell_TrayWnd", null)) != IntPtr.Zero)
            {
                uint pid;
                GetWindowThreadProcessId(w, out pid);
                if (pid != OwnPid) return w;
            }
            return IntPtr.Zero;
        }

        static List<IntPtr> Bars()
        {
            var list = new List<IntPtr>();
            var main = ExplorerTray();
            if (main != IntPtr.Zero) list.Add(main);
            var next = IntPtr.Zero;
            while ((next = FindWindowExW(IntPtr.Zero, next, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) list.Add(next); // other monitors
            return list;
        }

        // Windows sends appbar calls to the first Shell_TrayWnd; the tray host steps aside for them so they reach Explorer directly.
        static int GetState()
        {
            var d = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = ExplorerTray() };
            return TrayHost.Bypass(() => SHAppBarMessage(4, ref d).ToInt32()); // ABM_GETSTATE
        }

        static void SetState(int state)
        {
            var d = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = ExplorerTray(), lParam = (IntPtr)state };
            TrayHost.Bypass(() => SHAppBarMessage(10, ref d)); // ABM_SETSTATE
        }

        // Hide: the taskbar is switched to auto-hide (so apps get its space) and its windows are hidden (so it never slides
        // back in). The auto-hide setting it had before is remembered in Slate's settings so Restore can put it back.
        public static void Hide()
        {
            if (Paths.TestMode) return;
            try
            {
                var s = Store.Current.Settings;
                // No taskbar to talk to yet (Explorer still starting, or restarting): change nothing, record nothing, try again next tick.
                if (ExplorerTray() == IntPtr.Zero) return;
                if (!Hidden && s.TaskbarStateBefore < 0)
                {
                    s.TaskbarStateBefore = GetState() & 1; // 1 = it was already on auto-hide
                    // The original setting must be safely written down before anything is changed.
                    try { Store.Save(); }
                    catch (Exception ex) { s.TaskbarStateBefore = -1; Log.Write("hide taskbar: could not save the original setting, so nothing was changed: " + ex.Message); return; }
                }
                if ((GetState() & 1) == 0) SetState(1);
                foreach (var b in Bars()) if (IsWindowVisible(b)) ShowWindow(b, 0);
                Hidden = true;
            }
            catch (Exception ex) { Log.Write("hide taskbar failed: " + ex.Message); }
        }

        public static void Restore()
        {
            if (Paths.TestMode) return;
            try
            {
                var s = Store.Current.Settings;
                foreach (var b in Bars()) ShowWindow(b, 8); // show, without activating
                if (s.TaskbarStateBefore == 0) SetState(0);  // it was not on auto-hide before Slate changed it
                Hidden = false;
                // Forget the saved setting only once it has really been put back. If Explorer is not there to hear it
                // (sign-out, Explorer restarting), keep it: the next start of Slate finishes the job.
                bool barThere = ExplorerTray() != IntPtr.Zero;
                if (barThere && (s.TaskbarStateBefore != 0 || (GetState() & 1) == 0))
                {
                    s.TaskbarStateBefore = -1;
                    try { Store.Save(); } catch { }
                }
            }
            catch (Exception ex) { Log.Write("restore taskbar failed: " + ex.Message); }
        }

        // Explorer sometimes brings the taskbar back (a restart of Explorer, a display change). Called about once a second.
        public static void Enforce(bool wanted)
        {
            if (Paths.TestMode) return;
            TrayHost.KeepFirst(); // the tray host (when on) back in front of Explorer's bar, checked on this existing tick rather than a timer of its own
            if (wanted)
            {
                if (!Hidden) { Hide(); return; }
                if (Peeking()) return; // the tray is being used: leave the taskbar up for now
                var bars = Bars();
                foreach (var b in bars) if (IsWindowVisible(b)) ShowWindow(b, 0);
                // Explorer restarted, or auto-hide was switched off elsewhere: reclaim the space again. With the tray host on,
                // each check makes the host step aside (Bypass), and tray calls landing then reach only Explorer, so it is
                // checked when Explorer's bar is a new window (a restart) and otherwise only every StateEvery ticks.
                var main = ExplorerTray();
                if (bars.Count > 0 && (!TrayHost.Active || main != checkedBar || ++stateTicks >= StateEvery))
                {
                    checkedBar = main; stateTicks = 0;
                    if ((GetState() & 1) == 0) SetState(1);
                }
            }
            else if (Hidden || Store.Current.Settings.TaskbarStateBefore >= 0) { checkedBar = IntPtr.Zero; Restore(); } // also heals a previous run that ended badly
        }
        static IntPtr checkedBar; // Explorer's bar as of the last auto-hide check
        static int stateTicks;
        const int StateEvery = 60; // about a minute

        // With no taskbar there is no Start button: this presses the Windows key.
        public static void OpenStartMenu()
        {
            keybd_event(0x5B, 0, 0, IntPtr.Zero);
            keybd_event(0x5B, 0, 2, IntPtr.Zero);
        }
    }
}

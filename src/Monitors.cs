// Slate: the displays on this PC, and saving or restoring where a window sits. Shared by window actions, group
// launch and the panel's choice of display.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;

namespace Slate
{
    // One display, in physical pixels.
    public class MonitorInfo
    {
        public IntPtr Handle;
        public string Device = "";   // \\.\DISPLAY2: stays the same while the display stays connected to the same port
        public bool Primary;
        public int Dpi = 96;
        public int L, T, R, B;
        public int WorkL, WorkT, WorkR, WorkB;
        public string Label = "";    // "Display 2", "Display 1 (main)"
    }

    public static class Monitors
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFOEX { public int cbSize; public RECT Monitor, Work; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
        delegate bool EnumProc(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, EnumProc proc, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFOEX info);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
        static readonly IntPtr PerMonitor = (IntPtr)(-4);

        // Runs work in real screen pixels, whatever each display's scaling, then puts the thread back as it was.
        public static T InPhysicalPixels<T>(Func<T> work)
        {
            IntPtr old = IntPtr.Zero;
            try { old = SetThreadDpiAwarenessContext(PerMonitor); } catch (EntryPointNotFoundException) { }
            try { return work(); }
            finally { if (old != IntPtr.Zero) try { SetThreadDpiAwarenessContext(old); } catch { } }
        }

        static List<MonitorInfo> Enumerate(bool physical)
        {
            var list = new List<MonitorInfo>();
            EnumProc proc = (IntPtr h, IntPtr dc, ref RECT r, IntPtr d) =>
            {
                var mi = Read(h, physical);
                if (mi != null) list.Add(mi);
                return true;
            };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);
            GC.KeepAlive(proc);
            list = list.OrderBy(m => m.L).ThenBy(m => m.T).ToList();
            for (int i = 0; i < list.Count; i++) list[i].Label = "Display " + (i + 1) + (list[i].Primary ? " (main)" : "");
            return list;
        }

        static MonitorInfo Read(IntPtr h, bool physical)
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
            if (h == IntPtr.Zero || !GetMonitorInfoW(h, ref info)) return null;
            var m = new MonitorInfo
            {
                Handle = h, Device = info.Device ?? "", Primary = (info.Flags & 1) != 0,
                L = info.Monitor.L, T = info.Monitor.T, R = info.Monitor.R, B = info.Monitor.B,
                WorkL = info.Work.L, WorkT = info.Work.T, WorkR = info.Work.R, WorkB = info.Work.B,
            };
            if (physical)
            {
                try { uint x, y; if (GetDpiForMonitor(h, 0, out x, out y) == 0 && x > 0) m.Dpi = (int)x; } catch { }
            }
            return m;
        }

        // Every display, left to right, in physical pixels.
        public static List<MonitorInfo> All()
        {
            try { return InPhysicalPixels(() => Enumerate(true)); }
            catch (Exception ex) { Log.Write("listing displays failed: " + ex.Message); return new List<MonitorInfo>(); }
        }

        // The display a window is (mostly) on, in physical pixels.
        public static MonitorInfo OfWindow(IntPtr hwnd)
        {
            try
            {
                return InPhysicalPixels(() =>
                {
                    var h = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
                    var all = Enumerate(true);
                    return all.FirstOrDefault(m => m.Handle == h) ?? Read(h, true);
                });
            }
            catch { return null; }
        }

        // null when that display is not connected now.
        public static MonitorInfo Find(string device)
        {
            if (string.IsNullOrEmpty(device)) return null;
            return All().FirstOrDefault(m => string.Equals(m.Device, device, StringComparison.OrdinalIgnoreCase));
        }

        /* Where the panel may sit on a display, in WPF units. Slate is system-DPI aware, so it asks in its own context and
           divides by the system scale: the scale of the panel's window when it exists, else the system DPI (never a flat
           96, which is wrong on a scaled main display). An empty or unknown device is the main display's work area. */
        public static Rect WorkAreaDips(string device)
        {
            if (string.IsNullOrEmpty(device)) return SystemParameters.WorkArea;
            try
            {
                var m = Enumerate(false).FirstOrDefault(x => string.Equals(x.Device, device, StringComparison.OrdinalIgnoreCase));
                if (m == null) return SystemParameters.WorkArea;
                double scale = SystemScale();
                return new Rect(m.WorkL / scale, m.WorkT / scale, (m.WorkR - m.WorkL) / scale, (m.WorkB - m.WorkT) / scale);
            }
            catch (Exception ex) { Log.Write("work area for " + device + " failed: " + ex.Message); return SystemParameters.WorkArea; }
        }

        // The whole display (not just its work area) in WPF units, the same way. Empty or unknown: the main display.
        public static Rect BoundsDips(string device)
        {
            var primary = new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
            if (string.IsNullOrEmpty(device)) return primary;
            try
            {
                var m = Enumerate(false).FirstOrDefault(x => string.Equals(x.Device, device, StringComparison.OrdinalIgnoreCase));
                if (m == null) return primary;
                double scale = SystemScale();
                return new Rect(m.L / scale, m.T / scale, (m.R - m.L) / scale, (m.B - m.T) / scale);
            }
            catch { return primary; }
        }

        public static double SystemScale()
        {
            try
            {
                var w = SlateApp.Sidebar;
                var src = w == null ? null : PresentationSource.FromVisual(w);
                if (src != null && src.CompositionTarget != null && src.CompositionTarget.TransformToDevice.M11 > 0) return src.CompositionTarget.TransformToDevice.M11;
            }
            catch { }
            try { uint dpi = GetDpiForSystem(); if (dpi > 0) return dpi / 96.0; } catch { }
            return 1.0;
        }
    }

    // A window's restored position (WINDOWPLACEMENT.rcNormalPosition, workspace coordinates) and whether it was
    // minimised or maximised. Read and written in physical pixels, so a capture and a restore agree on every display.
    public static class Placement
    {
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT min, max; public RECT normal; }
        [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT wp);
        [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT wp);
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr hwnd);

        // A window whose app has not answered messages for a while. Calls that wait on its thread are skipped for it.
        public static bool Hung(IntPtr hwnd) { try { return hwnd != IntPtr.Zero && IsHungAppWindow(hwnd); } catch { return false; } }

        public static bool Get(IntPtr hwnd, out WindowSpot spot)
        {
            spot = null;
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                WindowSpot got = null;
                bool ok = Monitors.InPhysicalPixels(() =>
                {
                    var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf(typeof(WINDOWPLACEMENT)) };
                    if (!GetWindowPlacement(hwnd, ref wp)) return false;
                    got = new WindowSpot { ShowCmd = wp.showCmd, Left = wp.normal.L, Top = wp.normal.T, Right = wp.normal.R, Bottom = wp.normal.B };
                    return true;
                });
                if (!ok) return false;
                var m = Monitors.OfWindow(hwnd);
                if (m != null) { got.Monitor = m.Device; got.Dpi = m.Dpi; }
                spot = got;
                return true;
            }
            catch (Exception ex) { Log.Write("reading a window's place failed: " + ex.Message); return false; }
        }

        // False (never an exception) when Windows says no, for example for a window of an app running as administrator.
        public static bool Set(IntPtr hwnd, WindowSpot spot)
        {
            if (hwnd == IntPtr.Zero || spot == null) return false;
            try
            {
                return Monitors.InPhysicalPixels(() =>
                {
                    var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf(typeof(WINDOWPLACEMENT)) };
                    if (!GetWindowPlacement(hwnd, ref wp)) return false;
                    // WPF_ASYNCWINDOWPLACEMENT: posted to the window's own thread, so an app still busy starting (or hung)
                    // cannot hold up Slate's UI thread, and with it the panel and the Alt+Tab hook. Nothing after this waits on the result.
                    wp.flags = 0x4;
                    wp.showCmd = spot.ShowCmd == 0 ? 1 : spot.ShowCmd;
                    wp.normal = new RECT { L = spot.Left, T = spot.Top, R = spot.Right, B = spot.Bottom };
                    return SetWindowPlacement(hwnd, ref wp);
                });
            }
            catch (Exception ex) { Log.Write("placing a window failed: " + ex.Message); return false; }
        }
    }
}

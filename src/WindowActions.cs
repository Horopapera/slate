// Slate: window actions and live previews in the Open list (feature 8).
//   A window's menu gets Maximise or Restore and, with more than one display, "Move to"; an app's menu gets "Move to"
//   for all of its windows. Resting the pointer on a tile of the Open pop-out shows a live picture of that window.
// The picture is a DWM thumbnail drawn into a small native popup of our own. Slate's WPF windows are layered and its
// glass carrier has no redirection surface, and nobody documents whether a thumbnail draws on either, so the popup
// is an ordinary, non-layered window. It exists only from the first preview on, and nothing here runs while idle.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Slate
{
    public static class WindowActions
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int W, H; }
        [StructLayout(LayoutKind.Sequential)]
        struct DWM_THUMBNAIL_PROPERTIES { public int dwFlags; public RECT rcDestination, rcSource; public byte opacity; public int fVisible, fSourceClientAreaOnly; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WNDCLASSEX
        {
            public int cbSize, style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string lpszMenuName, lpszClassName; public IntPtr hIconSm;
        }
        delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);

        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ushort RegisterClassExW(ref WNDCLASSEX c);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool UnregisterClassW(string cls, IntPtr inst);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateWindowExW(int ex, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        [DllImport("gdi32.dll")] static extern IntPtr CreateSolidBrush(int color);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
        [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
        [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);
        [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);

        const int SwHide = 0, SwMaximize = 3, SwRestore = 9;
        const int SwpNoZOrder = 0x4, SwpNoActivate = 0x10, SwpShowWindow = 0x40;
        static readonly IntPtr Topmost = (IntPtr)(-1);
        const string GlyphMaximise = "", GlyphRestore = "", GlyphDisplay = "";

        static bool started;
        static Func<SettingsWindow, UIElement> row;
        static readonly Action<ContextMenu, OpenWindow> windowMenu = OnWindowMenu;
        static readonly Action<ContextMenu, AppEntry, List<OpenWindow>> appMenu = OnAppMenu;
        static readonly Action<Button, OpenWindow> windowCell = OnWindowCell;
        static readonly Action<Settings> settingsChanged = s => { if (!s.WindowPreviews) { if (hoverTimer != null) hoverTimer.Stop(); hoverCell = null; HidePreview(); } };

        public static void Init()
        {
            if (started) return;
            started = true;
            Ext.WindowMenu.Add(windowMenu);
            Ext.AppMenu.Add(appMenu);
            Ext.WindowCell.Add(windowCell);
            Ext.SettingsChanged.Add(settingsChanged);
            row = w => SettingsWindow.SetRow(null, "Window previews", "Rest the pointer on a window in the Open pop-out to see a live picture of it.",
                SettingsWindow.Switch(Store.Current.Settings.WindowPreviews, v => w.SaveSettings(x => x.WindowPreviews = v)));
            Ext.AddSettingsRow("prefs", 140, row);
        }

        public static void Shutdown()
        {
            if (!started) return;
            started = false;
            Ext.WindowMenu.Remove(windowMenu);
            Ext.AppMenu.Remove(appMenu);
            Ext.WindowCell.Remove(windowCell);
            Ext.SettingsChanged.Remove(settingsChanged);
            Ext.SettingsRows.RemoveAll(r => r.Build == row);
            if (hoverTimer != null) { hoverTimer.Stop(); hoverTimer = null; }
            hoverCell = null;
            HidePreview();
            DestroyPopup();
        }

        /* ---- menus ---- */

        static void OnWindowMenu(ContextMenu menu, OpenWindow win)
        {
            var h = win.Hwnd;
            bool zoomed = IsZoomed(h);
            // Async: a plain ShowWindow on another app's window waits for that app, and a hung one would freeze the panel.
            menu.Items.Add(Ui.MenuItem(zoomed ? GlyphRestore : GlyphMaximise, zoomed ? "Restore" : "Maximise", () => { if (IsWindow(h) && !Placement.Hung(h)) ShowWindowAsync(h, zoomed ? SwRestore : SwMaximize); }));
            var sub = MoveMenu(new List<IntPtr> { h });
            if (sub != null) menu.Items.Add(sub);
        }

        static void OnAppMenu(ContextMenu menu, AppEntry app, List<OpenWindow> wins)
        {
            if (wins == null || wins.Count == 0) return;
            var sub = MoveMenu(wins.Select(w => w.Hwnd).ToList());
            if (sub != null) menu.Items.Add(sub);
        }

        // "Move to" with one entry per display, leaving out the one the window(s) already sit on. Null with one display.
        static MenuItem MoveMenu(List<IntPtr> hwnds)
        {
            var all = Monitors.All();
            if (all.Count < 2) return null;
            var on = hwnds.Select(Monitors.OfWindow).Where(m => m != null).Select(m => m.Device).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var sub = new MenuItem { Header = "Move to", Icon = Ui.Icon(GlyphDisplay, 15, "Ink2") };
            foreach (var m in all)
            {
                if (on.Count == 1 && string.Equals(on[0], m.Device, StringComparison.OrdinalIgnoreCase)) continue;
                var target = m;
                sub.Items.Add(Ui.MenuItem(GlyphDisplay, m.Label, () => Move(hwnds, target)));
            }
            return sub.Items.Count == 0 ? null : sub;
        }

        // One toast for the lot, however many windows Windows refused.
        static void Move(List<IntPtr> hwnds, MonitorInfo target)
        {
            bool ok = true;
            foreach (var h in hwnds) ok &= TryMove(h, target);
            if (!ok) Refused();
        }

        static void Refused()
        {
            var sb = SlateApp.Sidebar;
            if (sb != null) sb.ShowToast("Windows did not let Slate move that window", true);
        }

        /* ---- moving ---- */

        // Moves a window to another display, keeping its relative place (and keeping it maximised if it was).
        public static void MoveToMonitor(IntPtr hwnd, MonitorInfo target)
        {
            if (!TryMove(hwnd, target)) Refused();
        }

        /* False when Windows refused (a window of an app running as administrator) or the window is gone. Works in
           physical pixels so a move between displays of different scaling lands where it should. A minimised window
           is restored first: it has no place on screen to keep. The app may still resize itself for the new scaling. */
        public static bool TryMove(IntPtr hwnd, MonitorInfo target)
        {
            if (hwnd == IntPtr.Zero || target == null || !IsWindow(hwnd)) return false;
            // The steps below wait on the window's own thread (each reads what the one before did), so a hung app is left alone.
            if (Placement.Hung(hwnd)) return false;
            var from = Monitors.OfWindow(hwnd);
            if (from == null) return false;
            if (string.Equals(from.Device, target.Device, StringComparison.OrdinalIgnoreCase)) return true;
            try
            {
                return Monitors.InPhysicalPixels(() =>
                {
                    if (IsIconic(hwnd)) ShowWindow(hwnd, SwRestore);
                    bool zoomed = IsZoomed(hwnd);
                    if (zoomed) ShowWindow(hwnd, SwRestore);
                    RECT r;
                    bool moved = false;
                    if (GetWindowRect(hwnd, out r))
                    {
                        var to = MoveRect(new Rectangle(r.L, r.T, r.R - r.L, r.B - r.T),
                            new Rectangle(from.WorkL, from.WorkT, from.WorkR - from.WorkL, from.WorkB - from.WorkT),
                            new Rectangle(target.WorkL, target.WorkT, target.WorkR - target.WorkL, target.WorkB - target.WorkT));
                        moved = SetWindowPos(hwnd, IntPtr.Zero, to.X, to.Y, to.Width, to.Height, SwpNoZOrder | SwpNoActivate);
                    }
                    if (zoomed) ShowWindow(hwnd, SwMaximize); // maximises on whichever display it now sits on
                    return moved;
                });
            }
            catch (Exception ex) { Log.Write("moving a window failed: " + ex.Message); return false; }
        }

        /* Where a window goes on the new work area: the same share of the free space to its left and above (so a window
           against the right edge stays against it, a centred one stays centred), its size cut down to fit. A window as
           wide or tall as its old work area (snapped to full height, say) starts at the new one's top or left edge.
           Pure, so the self-test can check it. */
        public static Rectangle MoveRect(Rectangle rect, Rectangle fromWork, Rectangle toWork)
        {
            int w = Math.Max(1, Math.Min(rect.Width, toWork.Width)), h = Math.Max(1, Math.Min(rect.Height, toWork.Height));
            return new Rectangle(Place(rect.X, rect.Width, fromWork.X, fromWork.Width, toWork.X, toWork.Width, w),
                                 Place(rect.Y, rect.Height, fromWork.Y, fromWork.Height, toWork.Y, toWork.Height, h), w, h);
        }

        // One axis of MoveRect.
        static int Place(int pos, int size, int fromStart, int fromSize, int toStart, int toSize, int newSize)
        {
            double share = fromSize > size ? (pos - fromStart) / (double)(fromSize - size) : 0;
            share = Math.Max(0, Math.Min(1, share));
            return toStart + (int)Math.Round(share * Math.Max(0, toSize - newSize));
        }

        /* ---- live preview ---- */

        static DispatcherTimer hoverTimer;     // made on first hover, stopped whenever the pointer leaves
        static FrameworkElement hoverCell, shownCell;
        static IntPtr hoverHwnd;
        static IntPtr popup, thumb, brush;
        static bool classRegistered;
        static WndProc proc;                   // kept alive while the class exists
        const string PopupClass = "SlatePreview";

        static void OnWindowCell(Button b, OpenWindow w)
        {
            var hwnd = w.Hwnd;
            b.MouseEnter += (s, e) =>
            {
                if (!Store.Current.Settings.WindowPreviews) return;
                if (hoverTimer == null)
                {
                    hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                    hoverTimer.Tick += (o, a) => { hoverTimer.Stop(); var c = hoverCell; if (c != null && c.IsMouseOver && c.IsVisible) ShowPreview(c, hoverHwnd); };
                }
                hoverCell = b; hoverHwnd = hwnd;
                hoverTimer.Stop(); hoverTimer.Start();
            };
            b.MouseLeave += (s, e) => Leave(b);
            b.PreviewMouseDown += (s, e) => Leave(b);
            b.ContextMenuOpening += (s, e) => Leave(b);
            b.Unloaded += (s, e) => Leave(b);
            b.IsVisibleChanged += (s, e) => { if (!b.IsVisible) Leave(b); }; // the pop-out hid under the pointer
        }

        static void Leave(FrameworkElement cell)
        {
            if (hoverCell == cell) { if (hoverTimer != null) hoverTimer.Stop(); hoverCell = null; }
            if (shownCell == cell) HidePreview();
        }

        static IntPtr PopupProc(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            if (m == 0x84) return (IntPtr)(-1); // WM_NCHITTEST: the pointer goes straight through to the tiles beneath
            if (m == 0x21) return (IntPtr)3;    // WM_MOUSEACTIVATE: never take focus
            return DefWindowProcW(h, m, w, l);
        }

        // Created in the per-monitor context (the caller runs in physical pixels), so it is sized in real pixels everywhere.
        static IntPtr EnsurePopup()
        {
            if (popup != IntPtr.Zero) return popup;
            var inst = GetModuleHandleW(null);
            if (!classRegistered)
            {
                proc = PopupProc;
                brush = CreateSolidBrush(0x221714); // a dark slate edge around the picture
                var wc = new WNDCLASSEX { cbSize = Marshal.SizeOf(typeof(WNDCLASSEX)), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc), hInstance = inst, hbrBackground = brush, lpszClassName = PopupClass };
                if (RegisterClassExW(ref wc) == 0 && Marshal.GetLastWin32Error() != 1410) { Log.Write("preview window class refused"); return IntPtr.Zero; } // 1410: already there
                classRegistered = true;
            }
            popup = CreateWindowExW(GlassNative.ExToolWindow | GlassNative.ExNoActivate | GlassNative.ExTopmost | GlassNative.ExTransparent, PopupClass, "", GlassNative.Popup, 0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
            if (popup != IntPtr.Zero) { int round = 2; DwmSetWindowAttribute(popup, 33, ref round, 4); } // DWMWA_WINDOW_CORNER_PREFERENCE = round
            return popup;
        }

        static void DestroyPopup()
        {
            if (popup != IntPtr.Zero) { DestroyWindow(popup); popup = IntPtr.Zero; }
            if (classRegistered) { UnregisterClassW(PopupClass, GetModuleHandleW(null)); classRegistered = false; }
            if (brush != IntPtr.Zero) { DeleteObject(brush); brush = IntPtr.Zero; }
        }

        static void ShowPreview(FrameworkElement cell, IntPtr target)
        {
            HidePreview();
            // A minimised window has no current picture in DWM (the last one, or none): the tile's icon and title stand in.
            if (target == IntPtr.Zero || !IsWindow(target) || IsIconic(target)) return;
            var win = Window.GetWindow(cell);
            if (win == null || win.ActualWidth <= 0) return;
            var owner = new WindowInteropHelper(win).Handle;
            if (owner == IntPtr.Zero) return;
            Rect cellBox;
            try { cellBox = cell.TransformToAncestor(win).TransformBounds(new Rect(0, 0, cell.ActualWidth, cell.ActualHeight)); }
            catch (InvalidOperationException) { return; }
            var mon = Monitors.OfWindow(owner);
            if (mon == null) return;
            var sb = SlateApp.Sidebar;
            var panel = sb != null ? new WindowInteropHelper(sb).Handle : IntPtr.Zero;
            try
            {
                Monitors.InPhysicalPixels(() =>
                {
                    if (EnsurePopup() == IntPtr.Zero) return false;
                    if (DwmRegisterThumbnail(popup, target, out thumb) != 0) { thumb = IntPtr.Zero; return false; }
                    SIZE src;
                    if (DwmQueryThumbnailSourceSize(thumb, out src) != 0 || src.W <= 0 || src.H <= 0) { HidePreview(); return false; }
                    RECT fr;
                    if (!GetWindowRect(owner, out fr)) { HidePreview(); return false; }
                    double k = Math.Max(1, mon.Dpi) / 96.0, toPx = (fr.R - fr.L) / win.ActualWidth;
                    double fit = Math.Min(1, Math.Min(320 * k / src.W, 200 * k / src.H));
                    int tw = Math.Max(1, (int)Math.Round(src.W * fit)), th = Math.Max(1, (int)Math.Round(src.H * fit));
                    int pad = (int)Math.Round(8 * k), gap = (int)Math.Round(6 * k);
                    int pw = tw + 2 * pad, ph = th + 2 * pad;
                    // Beside the pop-out the cell sits in, on the side away from the panel, level with the cell, and wholly inside
                    // the display's work area. The side comes from where the windows are, not Settings.Side: widget mode and a
                    // cramped screen both flip the pop-out to the panel's other side.
                    RECT pr;
                    bool towardsRight = panel != IntPtr.Zero && panel != owner && GetWindowRect(panel, out pr)
                        ? fr.L + fr.R > pr.L + pr.R
                        : Store.Current.Settings.Side != "right";
                    int right = fr.R + gap, left = fr.L - gap - pw;
                    if (towardsRight && right + pw > mon.WorkR && left >= mon.WorkL) towardsRight = false; // no room: the other side, not on top of the pop-out
                    else if (!towardsRight && left < mon.WorkL && right + pw <= mon.WorkR) towardsRight = true;
                    int x = towardsRight ? right : left;
                    int y = fr.T + (int)Math.Round((cellBox.Top + cellBox.Height / 2) * toPx) - ph / 2;
                    x = Math.Max(mon.WorkL, Math.Min(x, mon.WorkR - pw));
                    y = Math.Max(mon.WorkT, Math.Min(y, mon.WorkB - ph));
                    var p = new DWM_THUMBNAIL_PROPERTIES
                    {
                        dwFlags = 0x1 | 0x4 | 0x8 | 0x10, // RECTDESTINATION | OPACITY | VISIBLE | SOURCECLIENTAREAONLY (off: the whole window)
                        rcDestination = new RECT { L = pad, T = pad, R = pad + tw, B = pad + th },
                        opacity = 255, fVisible = 1, fSourceClientAreaOnly = 0,
                    };
                    if (DwmUpdateThumbnailProperties(thumb, ref p) != 0) { HidePreview(); return false; }
                    SetWindowPos(popup, Topmost, x, y, pw, ph, SwpShowWindow | SwpNoActivate);
                    shownCell = cell;
                    return true;
                });
            }
            catch (Exception ex) { Log.Write("window preview failed: " + ex.Message); HidePreview(); }
        }

        static void HidePreview()
        {
            shownCell = null;
            if (thumb != IntPtr.Zero) { try { DwmUnregisterThumbnail(thumb); } catch { } thumb = IntPtr.Zero; }
            if (popup != IntPtr.Zero) ShowWindow(popup, SwHide);
        }

        /* ---- self-test ---- */

        public static void SelfTest(Action<bool, string> check, string root)
        {
            var from = new Rectangle(0, 0, 1920, 1040);
            var centred = MoveRect(new Rectangle(480, 260, 960, 520), from, new Rectangle(1920, 0, 2560, 1400));
            check(centred == new Rectangle(1920 + 800, 440, 960, 520), "moving a window to a bigger display keeps it centred and its size (" + centred + ")");
            var docked = MoveRect(new Rectangle(960, 0, 960, 1040), from, new Rectangle(1920, 0, 2560, 1400));
            check(docked.Right == 1920 + 2560 && docked.Top == 0, "a window against the right edge stays against it on the other display");
            var small = new Rectangle(-1280, 0, 1280, 984);
            var clamped = MoveRect(new Rectangle(100, 100, 1600, 900), from, small);
            check(clamped.Width == 1280 && clamped.Height == 900 && clamped.Left >= small.Left && clamped.Right <= small.Right && clamped.Top >= small.Top && clamped.Bottom <= small.Bottom && clamped.Top == 60,
                "moving to a smaller display shrinks the window to fit and keeps its relative place (" + clamped + ")");
            check(MoveRect(from, from, small) == small, "a window filling its work area fills the smaller one exactly");
        }
    }
}

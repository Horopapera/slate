// Slate switcher: a small glass list of every open window that appears at the pointer, on whichever monitor you are on.
// One key brings it up (see Settings.SwitcherHotkey). Windows are listed most recently used first, with the previous
// window already selected, so "key, Enter" flips back and forth like Alt+Tab. Type to filter, arrows (or the same key
// again) to move, Enter or a click to switch, Escape or a click elsewhere to dismiss.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Slate
{
    public class SwitcherWindow : Window
    {
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT Monitor, Work; public int Flags; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, int flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);
        static readonly IntPtr PerMonitor = (IntPtr)(-4); // work in real screen pixels, whatever each monitor's scaling
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

        /* ---- hold and release, like Alt+Tab ----
           When the shortcut includes held keys (Ctrl, Alt, Shift, Win: a Hyper or Meh key is several of those at once),
           keeping them down while the list is up makes it behave like Alt+Tab: tap the key again to step down, let go to
           switch to the highlighted window. A quick tap and release instead leaves the list open for typing or clicking. */
        public string Shortcut = "";
        readonly DispatcherTimer holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        DateTime summonedAt;
        bool stepped;
        // Set by the Alt+Tab hook after it summons the list: there a quick tap and release switches straight back to the
        // previous window, as Windows' own Alt+Tab does, instead of leaving the list open. Cleared on every fresh summon.
        public bool QuickTapChooses;
        static readonly TimeSpan QuickTap = TimeSpan.FromMilliseconds(350);

        static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        // True while every held key of the shortcut is still down.
        bool ShortcutHeld()
        {
            var s = Shortcut ?? "";
            bool any = false, all = true;
            if (s.IndexOf("Ctrl", StringComparison.OrdinalIgnoreCase) >= 0) { any = true; all &= Down(0x11); }
            if (s.IndexOf("Alt", StringComparison.OrdinalIgnoreCase) >= 0) { any = true; all &= Down(0x12); }
            if (s.IndexOf("Shift", StringComparison.OrdinalIgnoreCase) >= 0) { any = true; all &= Down(0x10); }
            if (s.IndexOf("Win", StringComparison.OrdinalIgnoreCase) >= 0) { any = true; all &= Down(0x5B) || Down(0x5C); }
            return any && all;
        }

        void HoldTick()
        {
            if (!IsVisible) { holdTimer.Stop(); return; }
            if (ShortcutHeld()) return;
            holdTimer.Stop();
            // Let go: if you held it to look or step, that is your choice made. A quick tap just opened the list.
            bool chose = QuickTapChooses || stepped || DateTime.UtcNow - summonedAt >= QuickTap;
            if (chose && selected >= 0 && selected < shown.Count) Go(shown[selected]);
        }
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);

        const double PanelWidth = 440, Edge = 10;
        readonly Border panel;
        readonly TextBox box;
        readonly StackPanel list;
        readonly ScrollViewer scroll;
        readonly TextBlock empty, announcer;
        readonly TextBlock hint;                           // filled in by Summon, once the shortcut that called the list is known
        readonly List<Button> rows = new List<Button>();
        List<OpenWindow> all = new List<OpenWindow>();
        List<OpenWindow> shown = new List<OpenWindow>();
        int selected = -1;
        IntPtr carrier;
        GlassNative.Sheet sheet;
        bool glassTried;
        IntPtr previous;                                    // the window that had focus when the switcher was called
        readonly Dictionary<IntPtr, ImageSource> icons = new Dictionary<IntPtr, ImageSource>(); // fetched once per call, not once per keystroke

        public SwitcherWindow()
        {
            Title = "Slate switcher";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            Width = PanelWidth + Edge * 2;
            FontFamily = (FontFamily)Ui.Res("Body");
            FontSize = 13.5;
            Foreground = Ui.Brush("Ink");
            UseLayoutRounding = true;
            Tag = "open"; // rows use the full-width hover of an opened panel

            box = new TextBox { Style = Ui.Style("Box"), Tag = "Switch to a window", Margin = new Thickness(12, 12, 12, 8), Height = 38 };
            list = new StackPanel();
            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Focusable = false, MaxHeight = 48 * 9 + 8 };
            empty = new TextBlock { Text = "No window matches that.", Foreground = Ui.Brush("Ink3"), Margin = new Thickness(22, 10, 0, 14), Visibility = Visibility.Collapsed };
            hint = new TextBlock { Text = "", Foreground = Ui.Brush("Ink3"), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 10) };
            var stack = new StackPanel();
            stack.Children.Add(box);
            stack.Children.Add(scroll);
            stack.Children.Add(empty);
            stack.Children.Add(hint);
            // The keyboard stays in the box while the arrows move the highlight, so the highlighted window is spoken
            // through a hidden live line ("Inbox, Outlook, 2 of 7").
            announcer = A11y.LiveText();
            stack.Children.Add(announcer);
            AutomationProperties.SetName(box, "Switch to a window");
            A11y.Help(box, "Type to filter. Up and Down move, Enter switches, Escape goes back.");
            AutomationProperties.SetName(list, "Open windows");
            var rim = new LinearGradientBrush(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), 60);
            panel = new Border { CornerRadius = new CornerRadius(22), BorderBrush = rim, BorderThickness = new Thickness(1.2), Margin = new Thickness(Edge), Child = stack,
                Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x14, 0x17, 0x22)) }; // solid until the real glass is in place
            Content = panel;

            box.TextChanged += (s, e) => Fill(true);
            holdTimer.Tick += (s, e) => HoldTick();
            PreviewKeyDown += OnKey;
            Deactivated += (s, e) => Dismiss();
            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80); // not in Alt+Tab, not in its own list
            };
            SizeChanged += (s, e) => PlaceGlass();
            LocationChanged += (s, e) => PlaceGlass();
        }

        /* ---- showing and hiding ---- */
        public void Summon()
        {
            if (IsVisible)
            {
                if (!IsActive) { Activate(); box.Focus(); } // it is up but another app kept the keyboard: take it now
                else { stepped = true; Move(1); }           // the key again steps down the list
                return;
            }
            previous = OpenWindows.Foreground();
            summonedAt = DateTime.UtcNow;
            stepped = false;
            QuickTapChooses = false;
            hint.Text = HintFor(Shortcut);
            if (ShortcutHeld()) holdTimer.Start(); else holdTimer.Stop();
            all = OpenWindows.Snapshot(true);
            icons.Clear();
            if (box.Text.Length > 0) box.Text = ""; else Fill(false);
            // If the window you were in is first in the list, the one before it is the likely target ("key, Enter" flips back).
            // If you were on the desktop or in Slate itself, the first entry already is the window you last used.
            Select(shown.Count > 1 && shown[0].Hwnd == previous ? 1 : (shown.Count > 0 ? 0 : -1));

            // Centre on the pointer, kept inside the monitor it is on. This is done in real screen pixels: with monitors
            // at different scalings, the scaled coordinates Windows otherwise hands this app can be ambiguous between screens.
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            double guessHeight = 38 + 20 + Math.Min(shown.Count, 9) * 48 + 60 + Edge * 2;
            var before = SetThreadDpiAwarenessContext(PerMonitor);
            try
            {
                POINT p;
                if (GetCursorPos(out p))
                {
                    var monitor = MonitorFromPoint(p, 2);
                    var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                    uint dpiX = 96, dpiY = 96;
                    try { GetDpiForMonitor(monitor, 0, out dpiX, out dpiY); } catch { }
                    double m = Math.Max(0.5, dpiX / 96.0); // this monitor's own scaling: the window is drawn at this size on it
                    int w = (int)Math.Round(Width * m), h = (int)Math.Round(guessHeight * m);
                    if (GetMonitorInfoW(monitor, ref info))
                    {
                        int x = Math.Max(info.Work.L, Math.Min(p.X - w / 2, info.Work.R - w));
                        int y = Math.Max(info.Work.T, Math.Min(p.Y - (int)Math.Round(80 * m), info.Work.B - h));
                        SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x1 | 0x4 | 0x10); // move only
                    }
                }
            }
            catch (Exception ex) { Log.Write("switcher placement: " + ex.Message); }
            finally { if (before != IntPtr.Zero) SetThreadDpiAwarenessContext(before); }

            Show();
            Activate();
            box.Focus();
            PlaceGlass(); // straight away, so the panel never shows without its glass
            Dispatcher.BeginInvoke(new Action(PlaceGlass), DispatcherPriority.Loaded);
        }

        public void Dismiss()
        {
            holdTimer.Stop();
            if (!IsVisible) return;
            Hide();
            if (carrier != IntPtr.Zero) GlassNative.SetWindowPos(carrier, IntPtr.Zero, 0, 0, 0, 0, 0x10 | 0x80 | 0x2 | 0x1 | 0x4); // hide the glass with it
        }

        /* ---- the same real glass as the panel, when Windows allows it ---- */
        void PlaceGlass()
        {
            if (!IsVisible) return;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            if (sheet == null && !glassTried)
            {
                glassTried = true;
                try
                {
                    carrier = GlassNative.CreateCarrier(GlassNative.ExToolWindow | GlassNative.ExNoActivate | GlassNative.ExTransparent | GlassNative.ExTopmost | GlassNative.ExNoRedirection | GlassNative.ExLayered);
                    if (carrier == IntPtr.Zero) throw new InvalidOperationException("no carrier window");
                    GlassNative.SetLayeredWindowAttributes(carrier, 0, 255, 2);
                    sheet = GlassNative.CreateHostBackdropSheet(carrier, 8, 8, 22);
                    sheet.SetLook(1f, 150, 0x0B, 0x0D, 0x13);
                    panel.Background = new SolidColorBrush(Color.FromArgb(0x06, 0, 0, 0)); // the tint is in the glass now; this keeps the panel clickable
                }
                catch (Exception ex)
                {
                    Log.Write("switcher glass not available: " + ex.Message);
                    sheet = null;
                    if (carrier != IntPtr.Zero) { GlassNative.DestroyWindow(carrier); carrier = IntPtr.Zero; }
                }
            }
            if (sheet == null) return;
            var src = PresentationSource.FromVisual(this);
            GlassNative.RECT rc;
            if (src == null || src.CompositionTarget == null) return;
            double sx = src.CompositionTarget.TransformToDevice.M11, sy = src.CompositionTarget.TransformToDevice.M22;
            var before = SetThreadDpiAwarenessContext(PerMonitor);
            try
            {
                if (!GlassNative.GetWindowRect(hwnd, out rc)) return;
                GlassNative.SetWindowPos(carrier, hwnd, rc.L, rc.T, rc.R - rc.L, rc.B - rc.T, 0x10 | 0x40);
            }
            finally { if (before != IntPtr.Zero) SetThreadDpiAwarenessContext(before); }
            sheet.SetShape((float)(Edge * sx), (float)(Edge * sy), (float)(panel.ActualWidth * sx), (float)(panel.ActualHeight * sy), (float)(22 * sx));
        }

        /* ---- the list ---- */
        static string AppNameOf(OpenWindow w)
        {
            try { return w.Exe.Length > 0 ? Path.GetFileNameWithoutExtension(w.Exe) : ""; } catch { return ""; }
        }

        void Fill(bool keepPlace)
        {
            var term = box.Text.Trim();
            shown = term.Length == 0 ? all.ToList()
                : all.Where(w => w.Title.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0 || AppNameOf(w).IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            list.Children.Clear();
            rows.Clear();
            foreach (var w in shown)
            {
                var win = w;
                ImageSource icon;
                if (!icons.TryGetValue(w.Hwnd, out icon)) icons[w.Hwnd] = icon = OpenWindows.IconFor(w);
                var tile = Ui.AppTile(icon, w.Title);
                if (w.Minimized) tile.Opacity = 0.55;
                var b = new Button { Style = Ui.Style("Row"), Content = Ui.Labelled(tile, w.Title), ToolTip = w.Title, IsTabStop = false }; // Tab steps the highlight, never into the rows
                b.Click += (s, e) => Go(win);
                var appName = AppNameOf(w);
                AutomationProperties.SetName(b, A11y.WindowName(w.Title, w.Minimized, w.Hwnd == previous) + (appName.Length > 0 ? ", " + appName : ""));
                rows.Add(b);
                list.Children.Add(b);
            }
            empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (keepPlace) Select(shown.Count == 0 ? -1 : 0);
        }

        void Select(int index)
        {
            foreach (var r in rows) r.Tag = null;
            selected = rows.Count == 0 ? -1 : Math.Max(0, Math.Min(index, rows.Count - 1));
            if (selected >= 0) { rows[selected].Tag = "kb"; rows[selected].BringIntoView(); }
            A11y.Announce(announcer, selected >= 0 ? AutomationProperties.GetName(rows[selected]) + ", " + A11y.Of(selected, rows.Count) : "No window matches that.");
        }

        void Move(int by)
        {
            if (rows.Count == 0) return;
            Select(((selected < 0 ? 0 : selected) + by + rows.Count) % rows.Count);
        }

        // A step from outside the window (the Alt+Tab hook swallows Tab, so the list never sees the key itself).
        public void Step(int by) { stepped = true; Move(by); }

        // The Alt+Tab hook saw Alt go up. The hold timer normally notices that too, but if the UI thread was busy the list
        // may have come up only after Alt was already released, and then no hold timer runs: this makes the switch anyway.
        public void Release()
        {
            if (!IsVisible || !QuickTapChooses) return;
            holdTimer.Stop();
            if (selected >= 0 && selected < shown.Count) Go(shown[selected]);
        }

        // "Alt+Oem3" reads "Hold Alt and tap ` to step"; a shortcut with no held keys only opens the list.
        public static string HintFor(string shortcut)
        {
            var parts = Hotkey.Display(shortcut ?? "").Split('+');
            if (parts.Length < 2) return "Type to filter, arrows to move   ·   Enter   ·   Esc";
            return "Hold " + string.Join("+", parts, 0, parts.Length - 1) + " and tap " + parts[parts.Length - 1] + " to step, let go to switch   ·   or type, Enter   ·   Esc";
        }

        void Go(OpenWindow w)
        {
            Dismiss();
            OpenWindows.Activate(w.Hwnd);
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                var back = previous;
                Dismiss();
                if (back != IntPtr.Zero) OpenWindows.Activate(back); // hand the keyboard back to the window you were in
                e.Handled = true;
            }
            else if (e.Key == Key.Down || (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None)) { Move(1); e.Handled = true; }
            else if (e.Key == Key.Up || (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.Shift)) { Move(-1); e.Handled = true; }
            else if (e.Key == Key.Enter)
            {
                if (selected >= 0 && selected < shown.Count) Go(shown[selected]);
                e.Handled = true;
            }
        }

        public void CloseForGood()
        {
            Dismiss();
            if (carrier != IntPtr.Zero) { GlassNative.DestroyWindow(carrier); carrier = IntPtr.Zero; sheet = null; }
        }
    }
}

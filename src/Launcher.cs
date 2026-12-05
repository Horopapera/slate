// Slate: type to launch (feature 1). One shortcut brings up a glass box on the monitor under the pointer. Type, and it lists
// Slate's own apps first, then everything in the Start menu, then the open windows; Enter runs the highlighted one.
// A Slate app that is already running is switched to rather than started again.
// Idle cost: nothing. The window is built on first use and only hidden afterwards. The Start menu list is read off the UI
// thread (it is slow, and COM single-threaded) on the shared icon worker, at the first summon and again at a summon once it
// is more than 10 minutes old. No timers run while the box is hidden.
using System;
using System.Collections.Generic;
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
    public class LaunchItem
    {
        public string Name = "", Source = "", Key = ""; // Source: slate | start | window. Key: app id, aumid or window handle
        public int Order;                                // place in its own source's list, for steady ties
    }

    public static class Launcher
    {
        static LauncherWindow window;
        static List<InstalledApp> startApps;             // the Start menu, as last read
        static DateTime startAt;
        static bool startLoading;
        static readonly Dictionary<string, ImageSource> startIcons = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> startIconAsked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly TimeSpan StartMenuAge = TimeSpan.FromMinutes(10);

        public static void Init() { } // nothing until the first summon
        public static void Shutdown()
        {
            if (window != null) { window.CloseForGood(); window = null; }
        }

        // The launcher shortcut. Pressed again while the box has the keyboard, it closes it.
        public static void Summon()
        {
            try
            {
                if (Application.Current == null) return;
                if (window == null) window = new LauncherWindow();
                if (window.IsVisible && window.IsActive) { window.Dismiss(); return; }
                RefreshStartMenu();
                window.Summon();
            }
            catch (Exception ex) { Log.Write("launcher failed to open: " + ex); }
        }

        internal static List<InstalledApp> StartApps { get { return startApps ?? new List<InstalledApp>(); } }
        internal static bool StartLoading { get { return startLoading; } }

        static void RefreshStartMenu()
        {
            if (startLoading || (startApps != null && DateTime.UtcNow - startAt < StartMenuAge)) return;
            startLoading = true;
            var d = Application.Current.Dispatcher;
            IconWorker.Post(() =>
            {
                List<InstalledApp> list = null;
                try { list = Shell.InstalledApps(); }
                catch (Exception ex) { Log.Write("launcher could not read the Start menu: " + ex.Message); }
                d.BeginInvoke(new Action(() =>
                {
                    startLoading = false;
                    // On failure keep what was there (or nothing) and wait the usual 10 minutes before asking again.
                    startApps = list ?? startApps ?? new List<InstalledApp>();
                    startAt = DateTime.UtcNow;
                    if (window != null && window.IsVisible) window.SourcesChanged();
                }));
            });
        }

        // A Start menu icon: straight from memory, or fetched on the icon worker and handed to `ready` on the UI thread.
        internal static ImageSource StartIcon(string aumid, Action ready)
        {
            ImageSource img;
            if (startIcons.TryGetValue(aumid, out img)) return img;
            if (startIconAsked.Add(aumid))
            {
                var d = Application.Current.Dispatcher;
                IconWorker.Post(() =>
                {
                    var bmp = Shell.IconFor("aumid", aumid, 48); // frozen, so it can cross to the UI thread
                    d.BeginInvoke(new Action(() => { startIcons[aumid] = bmp; if (bmp != null) ready(); }), DispatcherPriority.Background);
                });
            }
            return null;
        }

        /* ---- pure: the three sources as one list, and the ranking ---- */

        // Slate's visible apps, then the Start menu less what Slate already has (same app id, or same name), then the windows.
        public static List<LaunchItem> MergeSources(IEnumerable<AppEntry> apps, IEnumerable<InstalledApp> start, IEnumerable<OpenWindow> windows)
        {
            var list = new List<LaunchItem>();
            var aumids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            int i = 0;
            foreach (var a in apps ?? Enumerable.Empty<AppEntry>())
            {
                if (a == null || a.Hidden) continue;
                if (a.Kind == "aumid" && !string.IsNullOrEmpty(a.Target)) aumids.Add(a.Target);
                if (!string.IsNullOrWhiteSpace(a.Name)) names.Add(a.Name.Trim());
                list.Add(new LaunchItem { Name = a.Name ?? "", Source = "slate", Key = a.Id ?? "", Order = i++ });
            }
            i = 0;
            foreach (var s in start ?? Enumerable.Empty<InstalledApp>())
            {
                if (s == null || string.IsNullOrEmpty(s.Aumid) || aumids.Contains(s.Aumid) || names.Contains((s.Name ?? "").Trim())) continue;
                list.Add(new LaunchItem { Name = s.Name ?? "", Source = "start", Key = s.Aumid, Order = i++ });
            }
            i = 0;
            foreach (var w in windows ?? Enumerable.Empty<OpenWindow>())
            {
                if (w == null) continue;
                list.Add(new LaunchItem { Name = w.Title ?? "", Source = "window", Key = w.Hwnd.ToInt64().ToString(), Order = i++ });
            }
            return list;
        }

        // How well a name fits what was typed: exact 100, start of the name 80, start of a later word 60, anywhere 40,
        // the letters in order 20, and -1 for no match.
        public static int Score(string term, string name)
        {
            var t = (term ?? "").Trim().ToLowerInvariant();
            var n = (name ?? "").ToLowerInvariant();
            if (t.Length == 0 || n.Length == 0) return -1;
            if (n == t) return 100;
            if (n.StartsWith(t, StringComparison.Ordinal)) return 80;
            for (int i = n.IndexOf(t, 1, StringComparison.Ordinal); i > 0; i = i + 1 < n.Length ? n.IndexOf(t, i + 1, StringComparison.Ordinal) : -1)
            {
                char before = n[i - 1];
                if (before == ' ' || before == '-' || before == '.') return 60;
            }
            if (n.IndexOf(t, StringComparison.Ordinal) >= 0) return 40;
            int at = 0;
            foreach (var c in n) if (at < t.Length && c == t[at]) at++;
            return at == t.Length ? 20 : -1;
        }

        static int Band(string source) { return source == "slate" ? 0 : source == "start" ? 1 : 2; }

        // Slate's apps first, then Start, then windows (critique 20: the user asked for that order), and within each source
        // by score, then the shorter name, then the source's own order. An empty term lists the first Slate apps only.
        public static List<LaunchItem> Rank(string term, IEnumerable<LaunchItem> items, int max)
        {
            var all = (items ?? Enumerable.Empty<LaunchItem>()).Where(x => x != null);
            if (max <= 0) return new List<LaunchItem>();
            if (string.IsNullOrWhiteSpace(term))
                return all.Where(x => x.Source == "slate").OrderBy(x => x.Order).Take(max).ToList();
            return all.Select(x => new { x, s = Score(term, x.Name) }).Where(p => p.s >= 0)
                      .OrderBy(p => Band(p.x.Source)).ThenByDescending(p => p.s).ThenBy(p => p.x.Name.Length).ThenBy(p => p.x.Order)
                      .Take(max).Select(p => p.x).ToList();
        }

        public static void SelfTest(Action<bool, string> check, string root)
        {
            Func<string, string, int, LaunchItem> it = (name, source, order) => new LaunchItem { Name = name, Source = source, Key = name, Order = order };
            Func<List<LaunchItem>, string> names = l => string.Join("|", l.Select(x => x.Name));

            var r = Rank("no", new[] { it("Snow", "slate", 0), it("Notepad", "slate", 1) }, 8);
            check(names(r) == "Notepad|Snow", "launcher: \"no\" puts Notepad before Snow");
            r = Rank("note", new[] { it("Notepad", "slate", 0), it("Note", "slate", 1) }, 8);
            check(names(r) == "Note|Notepad", "launcher: an exact name beats a prefix");
            r = Rank("paint", new[] { it("Paint", "start", 0), it("Paint", "slate", 0) }, 8);
            check(r.Count == 2 && r[0].Source == "slate", "launcher: a Slate app beats a Start item on an equal score");
            r = Rank("paint", new[] { it("Paint", "start", 0), it("Paint", "window", 0), it("My paint box", "slate", 0) }, 8);
            check(r.Count == 3 && r[0].Source == "slate" && r[1].Source == "start" && r[2].Source == "window", "launcher: Slate's apps come first, then Start, then windows");
            r = Rank("vsc", new[] { it("Visual Studio Code", "start", 0), it("Excel", "start", 1) }, 8);
            check(names(r) == "Visual Studio Code", "launcher: \"vsc\" finds Visual Studio Code and nothing else");
            r = Rank("code", new[] { it("Barcode", "start", 0), it("Visual Studio Code", "start", 1) }, 8);
            check(names(r) == "Visual Studio Code|Barcode", "launcher: the start of a word beats the middle of one");
            check(Score("pad", "note-pad") == 60 && Score("txt", "readme.txt") == 60 && Score("pad", "notepad") == 40 && Score("xyz", "notepad") == -1, "launcher: word starts after a space, dash or dot, and no match is left out");
            r = Rank("a", new[] { it("Alpha", "slate", 1), it("Ab", "slate", 2), it("Ab", "slate", 0) }, 8);
            check(r.Count == 3 && r[0].Name == "Ab" && r[0].Order == 0 && r[1].Order == 2, "launcher: ties go to the shorter name, then the source's order");
            var many = new List<LaunchItem>();
            for (int i = 0; i < 12; i++) many.Add(it("App " + i, "slate", i));
            many.Add(it("Start thing", "start", 0));
            many.Add(it("A window", "window", 0));
            r = Rank("", many, 8);
            check(r.Count == 8 && r.All(x => x.Source == "slate") && r[0].Order == 0 && r[7].Order == 7, "launcher: an empty box shows at most 8 Slate apps and no Start items");
            check(Rank("app", many, 3).Count == 3 && Rank("app", many, 0).Count == 0, "launcher: never more rows than asked for");

            var apps = new List<AppEntry>
            {
                new AppEntry { Id = "calc", Name = "Calculator", Kind = "aumid", Target = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" },
                new AppEntry { Id = "np", Name = "Notepad", Kind = "lnk", Target = "C:\\x\\Notepad.lnk" },
                new AppEntry { Id = "gone", Name = "Hidden one", Kind = "lnk", Target = "C:\\x\\h.lnk", Hidden = true },
            };
            var start = new List<InstalledApp>
            {
                new InstalledApp { Name = "Calculator (Store)", Aumid = "microsoft.windowscalculator_8wekyb3d8bbwe!app" },
                new InstalledApp { Name = "notepad", Aumid = "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\\notepad.exe" },
                new InstalledApp { Name = "Paint", Aumid = "Microsoft.Paint_8wekyb3d8bbwe!App" },
            };
            var wins = new List<OpenWindow> { new OpenWindow { Hwnd = (IntPtr)0x1234, Title = "Notes - Notepad" } };
            var merged = MergeSources(apps, start, wins);
            check(merged.Count(x => x.Source == "slate") == 2 && !merged.Any(x => x.Key == "gone"), "launcher: hidden Slate apps are left out");
            check(merged.Count(x => x.Source == "start") == 1 && merged.Any(x => x.Source == "start" && x.Name == "Paint"), "launcher: a Start item with the same app id or name as a Slate app is dropped");
            check(merged.Any(x => x.Source == "window" && x.Key == 0x1234.ToString() && x.Name == "Notes - Notepad"), "launcher: open windows are listed by title");
            check(MergeSources(null, null, null).Count == 0, "launcher: no sources, no items");
        }
    }

    // The box itself: built like the switcher (a WPF window over a separate glass carrier), placed in real screen pixels.
    class LauncherWindow : Window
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
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        static readonly IntPtr PerMonitor = (IntPtr)(-4); // work in real screen pixels, whatever each monitor's scaling

        const double PanelWidth = 560, Edge = 10, RowHeight = 48;
        const int MaxRows = 8;
        readonly Border panel;
        readonly TextBox box;
        readonly StackPanel list;
        readonly TextBlock empty, announcer;
        readonly List<Button> rows = new List<Button>();
        List<LaunchItem> items = new List<LaunchItem>();
        List<LaunchItem> shown = new List<LaunchItem>();
        int selected = -1;
        IntPtr carrier;
        GlassNative.Sheet sheet;
        bool glassTried, refillQueued;
        IntPtr previous;                                    // the window that had focus when the box was called

        // Taken once per summon, not once per keystroke.
        List<AppEntry> apps = new List<AppEntry>();
        List<OpenWindow> windows = new List<OpenWindow>();
        readonly Dictionary<string, AppEntry> appById = new Dictionary<string, AppEntry>();
        readonly Dictionary<string, IntPtr> runningApp = new Dictionary<string, IntPtr>(); // app id -> its most recently used window
        readonly Dictionary<string, OpenWindow> windowByKey = new Dictionary<string, OpenWindow>();
        readonly Dictionary<string, string> startName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<IntPtr, ImageSource> windowIcons = new Dictionary<IntPtr, ImageSource>();

        public LauncherWindow()
        {
            Title = "Slate launcher";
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

            box = new TextBox { Style = Ui.Style("Box"), Tag = "Type to open an app, a Start menu item or a window", Margin = new Thickness(12, 12, 12, 8), Height = 40, FontSize = 15 };
            list = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            empty = new TextBlock { Foreground = Ui.Brush("Ink3"), Margin = new Thickness(22, 6, 0, 14), Visibility = Visibility.Collapsed };
            var stack = new StackPanel();
            stack.Children.Add(box);
            stack.Children.Add(list);
            stack.Children.Add(empty);
            announcer = A11y.LiveText();
            stack.Children.Add(announcer);
            AutomationProperties.SetName(box, "Open an app, a Start menu item or a window");
            A11y.Help(box, "Type a name. Up and Down move through the results, Enter opens, Escape goes back.");
            AutomationProperties.SetName(list, "Results");
            var rim = new LinearGradientBrush(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), 60);
            panel = new Border { CornerRadius = new CornerRadius(22), BorderBrush = rim, BorderThickness = new Thickness(1.2), Margin = new Thickness(Edge), Child = stack,
                Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x14, 0x17, 0x22)) }; // solid until the real glass is in place
            Content = panel;

            box.TextChanged += (s, e) => Fill(false);
            PreviewKeyDown += OnKey;
            Deactivated += (s, e) => Dismiss();
            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80); // WS_EX_TOOLWINDOW: not in Alt+Tab, not in the switcher
            };
            SizeChanged += (s, e) => PlaceGlass();
            LocationChanged += (s, e) => PlaceGlass();
        }

        /* ---- showing and hiding ---- */
        public void Summon()
        {
            if (IsVisible) { Activate(); box.Focus(); return; } // up, but another app kept the keyboard: take it now
            previous = OpenWindows.Foreground();
            lastSaid = null; // a fresh summon says its first result again
            apps = Store.Current.Apps.Where(a => !a.Hidden).ToList();
            windows = OpenWindows.Snapshot(true);
            appById.Clear();
            foreach (var a in apps) appById[a.Id] = a;
            // Which Slate apps are running: windows come most recently used first, so the first one found per app is its newest.
            runningApp.Clear();
            foreach (var w in windows)
            {
                var owner = AppIdentity.BestOwner(apps, w);
                if (owner != null && !runningApp.ContainsKey(owner.Id)) runningApp[owner.Id] = w.Hwnd;
            }
            windowIcons.Clear();
            Rebuild();
            if (box.Text.Length > 0) box.Text = ""; else Fill(false);

            // Centred on the monitor under the pointer, in its upper third. This is done in real screen pixels: with monitors
            // at different scalings, the scaled coordinates Windows otherwise hands this app can be ambiguous between screens.
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            double fullHeight = 40 + 20 + MaxRows * RowHeight + 6 + Edge * 2;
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
                    int w = (int)Math.Round(Width * m), h = (int)Math.Round(fullHeight * m);
                    if (GetMonitorInfoW(monitor, ref info))
                    {
                        int workW = info.Work.R - info.Work.L, workH = info.Work.B - info.Work.T;
                        int x = info.Work.L + Math.Max(0, (workW - w) / 2);
                        // The box keeps its place as the list grows beneath it; the top sits a fifth of the way down.
                        int y = Math.Max(info.Work.T, Math.Min(info.Work.T + workH / 5, info.Work.B - h));
                        SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x1 | 0x4 | 0x10); // move only
                    }
                }
            }
            catch (Exception ex) { Log.Write("launcher placement: " + ex.Message); }
            finally { if (before != IntPtr.Zero) SetThreadDpiAwarenessContext(before); }

            Show();
            Activate();
            box.Focus();
            PlaceGlass(); // straight away, so the panel never shows without its glass
            Dispatcher.BeginInvoke(new Action(PlaceGlass), DispatcherPriority.Loaded);
        }

        public void Dismiss()
        {
            if (!IsVisible) return;
            Hide();
            if (carrier != IntPtr.Zero) GlassNative.SetWindowPos(carrier, IntPtr.Zero, 0, 0, 0, 0, 0x10 | 0x80 | 0x2 | 0x1 | 0x4); // hide the glass with it
            // Nothing from this summon is needed until the next one: let the window list and icons go.
            windows = new List<OpenWindow>();
            windowByKey.Clear();
            windowIcons.Clear();
        }

        public void CloseForGood()
        {
            Dismiss();
            if (carrier != IntPtr.Zero) { GlassNative.DestroyWindow(carrier); carrier = IntPtr.Zero; sheet = null; }
            try { Close(); } catch { }
        }

        // The Start menu list arrived (or was refreshed) while the box is up.
        public void SourcesChanged()
        {
            Rebuild();
            Fill(true);
        }

        void Rebuild()
        {
            var start = Launcher.StartApps;
            startName.Clear();
            foreach (var s in start) startName[s.Aumid] = s.Name;
            windowByKey.Clear();
            foreach (var w in windows) windowByKey[w.Hwnd.ToInt64().ToString()] = w;
            items = Launcher.MergeSources(apps, start, windows);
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
                    Log.Write("launcher glass not available: " + ex.Message);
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
        void Fill(bool keepPlace)
        {
            var term = box.Text.Trim();
            var keep = keepPlace && selected >= 0 && selected < shown.Count ? shown[selected] : null;
            shown = Launcher.Rank(term, items, MaxRows);
            list.Children.Clear();
            rows.Clear();
            foreach (var item in shown)
            {
                var it = item;
                string label = it.Source == "slate" ? "Slate" : it.Source == "start" ? "Start" : "Window";
                string tip = it.Name;
                if (it.Source == "slate" && runningApp.ContainsKey(it.Key)) tip = it.Name + " (open: switches to it)";
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var tile = Ui.AppTile(IconFor(it), it.Name);
                var name = Ui.Text(it.Name, 14, "Ink", FontWeights.Medium);
                name.Margin = new Thickness(12, 0, 8, 0);
                Grid.SetColumn(name, 1);
                var source = Ui.Text(label, 11.5, "Ink3");
                source.Margin = new Thickness(0, 0, 14, 0);
                Grid.SetColumn(source, 2);
                grid.Children.Add(tile);
                grid.Children.Add(name);
                grid.Children.Add(source);
                var b = new Button { Style = Ui.Style("Row"), Content = grid, ToolTip = tip, IsTabStop = false }; // Tab steps the highlight, never into the rows
                b.Click += (s, e) => Run(it);
                AutomationProperties.SetName(b, A11y.LaunchName(it.Name, it.Source, it.Source == "slate" && runningApp.ContainsKey(it.Key)));
                rows.Add(b);
                list.Children.Add(b);
            }
            if (shown.Count > 0) empty.Visibility = Visibility.Collapsed;
            else
            {
                empty.Text = term.Length == 0 ? "Type a name to search." : Launcher.StartLoading ? "Nothing yet. Still reading the Start menu..." : "Nothing matches that.";
                empty.Visibility = Visibility.Visible;
            }
            int at = keep == null ? 0 : shown.FindIndex(x => x.Source == keep.Source && x.Key == keep.Key);
            Select(at < 0 ? 0 : at);
        }

        ImageSource IconFor(LaunchItem it)
        {
            if (it.Source == "slate") { AppEntry a; return appById.TryGetValue(it.Key, out a) ? Shell.LoadIcon(a) : null; }
            if (it.Source == "start") return Launcher.StartIcon(it.Key, QueueRefill);
            OpenWindow w;
            if (!windowByKey.TryGetValue(it.Key, out w)) return null;
            ImageSource icon;
            if (!windowIcons.TryGetValue(w.Hwnd, out icon)) windowIcons[w.Hwnd] = icon = OpenWindows.IconFor(w);
            return icon;
        }

        // Start menu icons arrive one by one: redraw the (at most 8) rows once for a burst of them.
        void QueueRefill()
        {
            if (refillQueued || !IsVisible) return;
            refillQueued = true;
            Dispatcher.BeginInvoke(new Action(() => { refillQueued = false; if (IsVisible) Fill(true); }), DispatcherPriority.Background);
        }

        void Select(int index)
        {
            foreach (var r in rows) r.Tag = null;
            selected = rows.Count == 0 ? -1 : Math.Max(0, Math.Min(index, rows.Count - 1));
            if (selected >= 0) rows[selected].Tag = "kb";
            // The keyboard stays in the box, so the highlighted result is spoken. Icons arriving redraw the rows without
            // changing anything a listener cares about: only a different sentence is said.
            var say = selected >= 0 ? AutomationProperties.GetName(rows[selected]) + ", " + A11y.Of(selected, rows.Count) : empty.Text;
            if (say != lastSaid) { lastSaid = say; A11y.Announce(announcer, say); }
        }
        string lastSaid;

        void Move(int by)
        {
            if (rows.Count == 0) return;
            Select(((selected < 0 ? 0 : selected) + by + rows.Count) % rows.Count);
        }

        void Run(LaunchItem it)
        {
            Dismiss();
            try
            {
                if (it.Source == "slate")
                {
                    AppEntry a;
                    if (!appById.TryGetValue(it.Key, out a)) return;
                    IntPtr h;
                    if (runningApp.TryGetValue(a.Id, out h)) OpenWindows.Activate(h); // already open: go to its newest window
                    else Shell.Launch(a);                                             // raises Shell.Launched, so usage counts it
                }
                else if (it.Source == "start")
                {
                    string name;
                    if (!startName.TryGetValue(it.Key, out name)) name = it.Name;
                    Shell.Launch(new AppEntry { Id = "", Kind = "aumid", Target = it.Key, Name = name });
                }
                else
                {
                    long h;
                    if (long.TryParse(it.Key, out h)) OpenWindows.Activate((IntPtr)h);
                }
            }
            catch (Exception ex)
            {
                Log.Write("launcher could not open " + it.Name + ": " + ex.Message);
                var s = SlateApp.Sidebar;
                if (s != null) s.ShowToast(ex.Message, true);
            }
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
                if (selected >= 0 && selected < shown.Count) Run(shown[selected]);
                e.Handled = true;
            }
        }
    }
}

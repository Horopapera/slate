// Slate: a calendar on the clock (feature 11). A click on the clock (the status row or the header) opens a small glass
// window beside the panel with today's date and a month grid; "Notifications and full calendar" still reaches Windows'
// own. The window exists only while it is open: it closes when it loses focus or on Escape, and nothing runs while idle.
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Slate
{
    public static class CalendarFlyout
    {
        // 42 dates, starting on the first firstDay on or before the 1st of the month.
        public static DateTime[] MonthGrid(int year, int month, DayOfWeek firstDay)
        {
            var first = new DateTime(year, month, 1);
            var start = first.AddDays(-((7 + (int)first.DayOfWeek - (int)firstDay) % 7));
            var days = new DateTime[42];
            for (int i = 0; i < 42; i++) days[i] = start.AddDays(i);
            return days;
        }

        static CalendarWindow open;
        static FrameworkElement lastAnchor;
        static int lastClosed = int.MinValue;

        public static void Init() { Ext.ClockClick = anchor => Toggle(anchor); }

        public static void Shutdown()
        {
            Ext.ClockClick = anchor => Keys.NotificationsAndCalendar();
            Close();
        }

        static void Close() { var w = open; open = null; if (w != null) w.CloseForGood(); }

        public static void Toggle(FrameworkElement anchor)
        {
            if (open != null) { Close(); return; }
            // The first press of a click that closes the window already took focus away and closed it: do not reopen on its release.
            if (anchor == lastAnchor && unchecked(Environment.TickCount - lastClosed) < 350) return;
            lastAnchor = anchor;
            var w = new CalendarWindow(anchor);
            open = w;
            w.Closed += (s, e) => { if (open == w) open = null; lastClosed = Environment.TickCount; };
            w.ShowBeside(anchor);
        }

        sealed class CalendarWindow : Window
        {
            [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
            [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
            [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
            [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
            static readonly IntPtr PerMonitor = (IntPtr)(-4);
            const double Edge = 10, Gap = 8, DayW = 40, DayH = 34;

            readonly Border panel;
            readonly TextBlock today, month, announcer;
            readonly FrameworkElement anchor;
            readonly bool returnToAnchor;
            readonly Grid days;
            readonly DispatcherTimer midnight = new DispatcherTimer();
            DateTime view;
            IntPtr carrier;
            GlassNative.Sheet sheet;
            bool glassTried, activated, closing;

            public CalendarWindow(FrameworkElement anchor)
            {
                Title = "Slate calendar";
                WindowStyle = WindowStyle.None;
                AllowsTransparency = true;
                Background = Brushes.Transparent;
                Topmost = true;
                ShowInTaskbar = false;
                ShowActivated = true; // the arrow keys need the focus
                ResizeMode = ResizeMode.NoResize;
                SizeToContent = SizeToContent.WidthAndHeight;
                WindowStartupLocation = WindowStartupLocation.Manual;
                FontFamily = (FontFamily)Ui.Res("Body");
                FontSize = 13.5;
                Foreground = Ui.Brush("Ink");
                UseLayoutRounding = true;
                view = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

                today = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, FontFamily = (FontFamily)Ui.Res("Display"), Margin = new Thickness(6, 0, 6, 8) };
                month = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
                var prev = Nav("", "Previous month", -1);
                var next = Nav("", "Next month", 1);
                var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                DockPanel.SetDock(prev, Dock.Left); DockPanel.SetDock(next, Dock.Right);
                bar.Children.Add(prev); bar.Children.Add(next); bar.Children.Add(month);

                days = new Grid();
                for (int c = 0; c < 7; c++) days.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DayW) });
                for (int r = 0; r < 7; r++) days.RowDefinitions.Add(new RowDefinition { Height = new GridLength(r == 0 ? 24 : DayH) });

                var more = new Button { Style = Ui.Style("PillQuiet"), Content = "Notifications and full calendar", Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
                more.Click += (s, e) => { CloseForGood(); Keys.NotificationsAndCalendar(); };

                var stack = new StackPanel { Margin = new Thickness(14, 14, 14, 12) };
                stack.Children.Add(today); stack.Children.Add(bar); stack.Children.Add(days); stack.Children.Add(more);
                announcer = A11y.LiveText();
                stack.Children.Add(announcer);
                this.anchor = anchor;
                // Opened with Enter on the clock of a panel that had the keyboard: Escape hands the keyboard back there. Opened with
                // the mouse, Escape only closes, as in 0.3: the panel may be folding by then and must not keep the keyboard.
                var from = anchor == null ? null : Window.GetWindow(anchor);
                returnToAnchor = A11y.FromKeyboard && from != null && from.IsActive;
                AutomationProperties.SetName(this, "Calendar");
                AutomationProperties.SetName(prev, "Previous month");
                AutomationProperties.SetName(next, "Next month");
                AutomationProperties.SetName(days, "Month");
                A11y.Help(more, "Opens the Windows notification centre and calendar.");
                var rim = new LinearGradientBrush(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), 60);
                panel = new Border { CornerRadius = new CornerRadius(24), BorderBrush = rim, BorderThickness = new Thickness(1.2), Margin = new Thickness(Edge), Child = stack,
                    Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x14, 0x17, 0x22)) }; // solid until the real glass is in place
                Content = panel;
                Render();

                SourceInitialized += (s, e) => { var h = new WindowInteropHelper(this).Handle; SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80); }; // not in Alt+Tab
                SizeChanged += (s, e) => PlaceGlass();
                LocationChanged += (s, e) => PlaceGlass();
                Activated += (s, e) => activated = true;
                Deactivated += (s, e) => { if (activated) CloseForGood(); };
                PreviewKeyDown += OnKey;
                midnight.Tick += (s, e) => { Render(); ArmMidnight(); };
            }

            Button Nav(string glyph, string tip, int by)
            {
                var b = new Button { Style = Ui.Style("IconButton"), Content = Ui.Icon(glyph, 12, "Ink"), Width = 32, Height = 32, ToolTip = tip, Focusable = false };
                b.Click += (s, e) => Move(by);
                return b;
            }

            void Move(int months)
            {
                var to = view.AddMonths(months);
                if (to.Year < 1900 || to.Year > 2100) return;
                view = to;
                Render();
            }

            void OnKey(object s, KeyEventArgs e)
            {
                switch (e.Key)
                {
                    case Key.Escape:
                        {
                            // Back to where the keyboard was: the panel, on the clock that opened the calendar.
                            var a = anchor;
                            CloseForGood();
                            var w = a == null || !returnToAnchor ? null : Window.GetWindow(a);
                            if (w != null && w.IsVisible) { w.Activate(); if (a.Focusable && a.IsVisible) a.Focus(); }
                            break;
                        }
                    case Key.Left: case Key.PageUp: Move(-1); SayMonth(); break;
                    case Key.Right: case Key.PageDown: Move(1); SayMonth(); break;
                    case Key.Home: view = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); Render(); SayMonth(); break;
                    default: return;
                }
                e.Handled = true;
            }

            // The month shown, spoken: the arrows change it without moving the focus anywhere a reader would follow.
            void SayMonth(bool hint = false)
            {
                A11y.Announce(announcer, view.ToString("MMMM yyyy") + (hint ? ". Today is " + DateTime.Today.ToString("dddd d MMMM yyyy") + ". Left and Right change the month, Home comes back, Escape closes." : ""));
            }

            void Render()
            {
                var now = DateTime.Today;
                var fi = CultureInfo.CurrentCulture.DateTimeFormat;
                today.Text = now.ToString("dddd d MMMM yyyy");
                month.Text = view.ToString("MMMM yyyy");
                days.Children.Clear();
                var first = fi.FirstDayOfWeek;
                for (int c = 0; c < 7; c++)
                {
                    string n = fi.GetDayName((DayOfWeek)(((int)first + c) % 7));
                    var t = Ui.Text(n.Length > 0 ? n.Substring(0, 1).ToUpper(CultureInfo.CurrentCulture) : "", 11.5, "Ink3", FontWeights.SemiBold);
                    t.HorizontalAlignment = HorizontalAlignment.Center;
                    Grid.SetColumn(t, c); Grid.SetRow(t, 0);
                    days.Children.Add(t);
                }
                var grid = MonthGrid(view.Year, view.Month, first);
                for (int i = 0; i < 42; i++)
                {
                    var d = grid[i];
                    bool isToday = d == now, inMonth = d.Month == view.Month;
                    var t = new TextBlock { Text = d.Day.ToString(), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = isToday ? new SolidColorBrush(Color.FromRgb(0x08, 0x12, 0x1C)) : inMonth ? Ui.Brush("Ink") : Ui.Brush("Ink3") };
                    var cell = new Border { CornerRadius = new CornerRadius(11), Margin = new Thickness(2), Child = t, Background = isToday ? Ui.Brush("Accent") : Brushes.Transparent };
                    AutomationProperties.SetName(t, A11y.DayName(d, now)); // a reader browsing the grid hears the full date, not "5"
                    Grid.SetColumn(cell, i % 7); Grid.SetRow(cell, 1 + i / 7);
                    days.Children.Add(cell);
                }
            }

            // One wake-up at the next midnight while the window is open, so "today" never goes stale.
            void ArmMidnight()
            {
                midnight.Stop();
                if (closing) return;
                var left = DateTime.Today.AddDays(1) - DateTime.Now + TimeSpan.FromSeconds(1);
                midnight.Interval = left < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : left;
                midnight.Start();
            }

            // Beside the panel, on the side it opens towards, level with the clock that was clicked.
            ContextMenu hold;

            public void ShowBeside(FrameworkElement anchor)
            {
                panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double w = panel.DesiredSize.Width, h = panel.DesiredSize.Height;
                var wa = Screens.WorkArea;
                double x = wa.Left, y = wa.Top;
                var src = PresentationSource.FromVisual(anchor);
                if (src != null && src.CompositionTarget != null)
                {
                    var toDip = src.CompositionTarget.TransformFromDevice;
                    var at = toDip.Transform(anchor.PointToScreen(new Point(0, 0)));
                    double left = at.X, right = at.X + anchor.ActualWidth;
                    bool onRight = false;
                    var win = Window.GetWindow(anchor);
                    // Keep the panel spread open while the calendar is up: the panel already holds itself open for a context menu, so borrow that with a menu that is never shown.
                    var sb = win as SidebarWindow;
                    if (sb != null && hold == null)
                    {
                        hold = new ContextMenu();
                        sb.TrackContextMenu(hold);
                        hold.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent, hold));
                    }
                    var root = win == null ? null : win.Content as FrameworkElement;
                    var host = root == null ? null : root.FindName("Host") as FrameworkElement;
                    if (host != null)
                    {
                        // the panel's edges once it has spread open (300 wide), as the folder pop-outs work them out
                        var ha = toDip.Transform(host.PointToScreen(new Point(0, 0)));
                        onRight = host.HorizontalAlignment == HorizontalAlignment.Right;
                        left = onRight ? ha.X + host.ActualWidth - 300 : ha.X;
                        right = left + 300;
                    }
                    double toRight = right + Gap - Edge, toLeft = left - Gap + Edge - w;
                    bool goLeft = onRight;
                    if (!goLeft && toRight + w > wa.Right && toLeft >= wa.Left) goLeft = true;
                    if (goLeft && toLeft < wa.Left && toRight + w <= wa.Right) goLeft = false;
                    x = goLeft ? toLeft : toRight;
                    y = at.Y + anchor.ActualHeight / 2 - h / 2;
                }
                x = Math.Max(wa.Left + 4 - Edge, Math.Min(x, wa.Right - 4 + Edge - w));
                y = Math.Max(wa.Top + 4 - Edge, Math.Min(y, wa.Bottom - 4 + Edge - h));
                Left = x; Top = y;
                panel.Opacity = 0;
                Show();
                Activate();
                SetForegroundWindow(new WindowInteropHelper(this).Handle);
                panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
                PlaceGlass();
                if (sheet != null) { sheet.Panel.Opacity = 0f; sheet.SetShown(true); sheet.Fade(1f, 140); }
                Dispatcher.BeginInvoke(new Action(PlaceGlass), DispatcherPriority.Loaded);
                Dispatcher.BeginInvoke(new Action(() => SayMonth(true)), DispatcherPriority.ApplicationIdle); // once it is up and has the focus
                ArmMidnight();
            }

            /* ---- the same real glass as the folder pop-outs, when Windows allows it ---- */
            void PlaceGlass()
            {
                if (!IsVisible || closing) return;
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
                        sheet = GlassNative.CreateHostBackdropSheet(carrier, 8, 8, 24);
                        var st = Store.Current.Settings;
                        sheet.SetLook(st.GlassBlur / 100f, (byte)Math.Round(st.GlassTint * 2.3), 0x0B, 0x0D, 0x13);
                        panel.Background = new SolidColorBrush(Color.FromArgb(0x06, 0, 0, 0)); // the tint is in the glass now; this keeps the panel clickable
                    }
                    catch (Exception ex)
                    {
                        Log.Write("calendar glass not available: " + ex.Message);
                        sheet = null;
                        if (carrier != IntPtr.Zero) { GlassNative.DestroyWindow(carrier); carrier = IntPtr.Zero; }
                    }
                }
                if (sheet == null) return;
                var src = PresentationSource.FromVisual(this);
                if (src == null || src.CompositionTarget == null) return;
                double sx = src.CompositionTarget.TransformToDevice.M11, sy = src.CompositionTarget.TransformToDevice.M22;
                GlassNative.RECT rc;
                var before = SetThreadDpiAwarenessContext(PerMonitor);
                try
                {
                    if (!GlassNative.GetWindowRect(hwnd, out rc)) return;
                    GlassNative.SetWindowPos(carrier, hwnd, rc.L, rc.T, rc.R - rc.L, rc.B - rc.T, 0x10 | 0x40);
                }
                finally { if (before != IntPtr.Zero) SetThreadDpiAwarenessContext(before); }
                if (panel.ActualWidth < 1 || panel.ActualHeight < 1) return;
                sheet.SetShape((float)(Edge * sx), (float)(Edge * sy), (float)(panel.ActualWidth * sx), (float)(panel.ActualHeight * sy), (float)(24 * sx));
            }

            public void CloseForGood()
            {
                if (closing) return;
                closing = true;
                midnight.Stop();
                if (hold != null) { var h = hold; hold = null; h.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent, h)); }
                if (carrier != IntPtr.Zero) { GlassNative.DestroyWindow(carrier); carrier = IntPtr.Zero; sheet = null; }
                try { Close(); } catch (Exception ex) { Log.Write("calendar close: " + ex.Message); }
            }
        }

        public static void SelfTest(Action<bool, string> check, string root)
        {
            var dec = MonthGrid(2026, 12, DayOfWeek.Monday);
            check(dec.Length == 42 && dec[0] == new DateTime(2026, 11, 30) && dec[1] == new DateTime(2026, 12, 1), "calendar grid for December 2026 starts on Monday 30 November");
            check(MonthGrid(2027, 2, DayOfWeek.Sunday)[0] == new DateTime(2027, 1, 31), "calendar grid for February 2027 starts on Sunday 31 January");
            bool ok = true;
            foreach (int y in new[] { 1999, 2024, 2026, 2027 })
                foreach (int m in new[] { 1, 2, 3, 6, 12 })
                    foreach (DayOfWeek f in new[] { DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Saturday })
                    {
                        var g = MonthGrid(y, m, f);
                        bool good = g.Length == 42 && g[0].DayOfWeek == f && g[0] <= new DateTime(y, m, 1) && (new DateTime(y, m, 1) - g[0]).Days < 7;
                        for (int i = 1; i < 42; i++) if (g[i] != g[i - 1].AddDays(1)) good = false;
                        for (int d = 1; d <= DateTime.DaysInMonth(y, m); d++) if (Array.IndexOf(g, new DateTime(y, m, d)) < 0) good = false;
                        if (!good) ok = false;
                    }
            check(ok, "every calendar grid is 42 consecutive days holding the whole month, starting on the chosen weekday");
        }
    }
}

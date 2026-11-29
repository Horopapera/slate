// Slate flyout: the glass panel that pops out beside the sidebar when a folder (a group, or "Open") is opened.
// It shows what is inside as a cluster of large icon tiles instead of a list. The sidebar builds the tiles and
// decides where the panel goes; this window only draws them on the same real glass as the sidebar, and never
// takes the keyboard (arrow keys are handled by the sidebar, which stays the active window).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Slate
{
    public class FlyoutWindow : Window
    {
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        static readonly IntPtr PerMonitor = (IntPtr)(-4);

        public const double CellWidth = 100, CellHeight = 104, Edge = 10, Pad = 8;
        const int MaxRows = 5; // taller clusters scroll

        readonly Border panel;
        readonly TextBlock title, count;
        readonly WrapPanel grid;
        readonly ScrollViewer scroll;
        IntPtr carrier;
        GlassNative.Sheet sheet;
        bool glassTried, solid;

        public int Columns { get; private set; }
        public IntPtr[] Handles { get { return new[] { new WindowInteropHelper(this).Handle, carrier }; } }

        // How many tiles across: one short row for up to three, otherwise as close to a square as it will go.
        public static int ColumnsFor(int items)
        {
            if (items <= 3) return Math.Max(1, items);
            return Math.Max(2, Math.Min(5, (int)Math.Ceiling(Math.Sqrt(items))));
        }

        public FlyoutWindow()
        {
            Title = "Slate folder";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = (FontFamily)Ui.Res("Body");
            FontSize = 13.5;
            Foreground = Ui.Brush("Ink");
            UseLayoutRounding = true;

            title = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            count = new TextBlock { FontSize = 12, Foreground = Ui.Brush("Ink3"), Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var head = new DockPanel { Margin = new Thickness(Pad + 8, 12, Pad + 8, 4), LastChildFill = true };
            DockPanel.SetDock(count, Dock.Right);
            head.Children.Add(count);
            head.Children.Add(title);
            grid = new WrapPanel { ItemWidth = CellWidth, ItemHeight = CellHeight, HorizontalAlignment = HorizontalAlignment.Center };
            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = grid, Focusable = false,
                MaxHeight = CellHeight * MaxRows, Margin = new Thickness(Pad, 0, Pad, Pad) };
            var stack = new StackPanel { MinWidth = CellWidth * 2 + Pad * 2 };
            stack.Children.Add(head);
            stack.Children.Add(scroll);
            var rim = new LinearGradientBrush(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), 60);
            panel = new Border { CornerRadius = new CornerRadius(24), BorderBrush = rim, BorderThickness = new Thickness(1.2), Margin = new Thickness(Edge), Child = stack,
                Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x14, 0x17, 0x22)) }; // solid until the real glass is in place
            Content = panel;

            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80 | 0x08000000); // not in Alt+Tab, and a click on it never takes the keyboard
            };
            SizeChanged += (s, e) => PlaceGlass();
            LocationChanged += (s, e) => PlaceGlass();
        }

        // Put the tiles in. Returns the size the whole window will be (the panel plus its clear margin), so the caller can place it.
        public Size Fill(string name, List<Button> cells, bool sameFolder)
        {
            // never taller than the screen it is on: a big cluster scrolls instead
            scroll.MaxHeight = Math.Max(CellHeight, Math.Min(CellHeight * MaxRows, SystemParameters.WorkArea.Height - 8 - 2 * Edge - 56));
            title.Text = name;
            count.Text = cells.Count.ToString();
            Columns = ColumnsFor(cells.Count);
            double keep = scroll.VerticalOffset;
            grid.Children.Clear();
            foreach (var c in cells) grid.Children.Add(c);
            grid.Width = Columns * CellWidth;
            title.MaxWidth = Math.Max(CellWidth, Math.Max(2, Columns) * CellWidth - 44);
            panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (sameFolder && keep > 0) scroll.ScrollToVerticalOffset(keep); else scroll.ScrollToTop();
            return panel.DesiredSize;
        }

        public void ShowAt(double left, double top)
        {
            if (Math.Abs(Left - left) > 0.5 || double.IsNaN(Left)) Left = left;
            if (Math.Abs(Top - top) > 0.5 || double.IsNaN(Top)) Top = top;
            if (!IsVisible)
            {
                panel.Opacity = 0;
                Show();
                panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
                PlaceGlass();
                if (sheet != null) { sheet.Panel.Opacity = 0f; sheet.SetShown(true); sheet.Fade(1f, 140); }
            }
            else PlaceGlass();
            Dispatcher.BeginInvoke(new Action(PlaceGlass), DispatcherPriority.Loaded); // once more when the new size has been laid out
        }

        public void Dismiss()
        {
            if (!IsVisible) return;
            panel.BeginAnimation(OpacityProperty, null);
            Hide();
            grid.Children.Clear(); // let go of the tiles: they hold icons and menus
            if (sheet != null) sheet.SetShown(false);
            if (carrier != IntPtr.Zero) GlassNative.SetWindowPos(carrier, IntPtr.Zero, 0, 0, 0, 0, 0x10 | 0x80 | 0x2 | 0x1 | 0x4); // hide the glass with it
        }

        // For pictures taken in test mode, where the glass itself cannot be drawn into the file.
        public void DebugSolid()
        {
            solid = true;
            panel.Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x3A, 0x40, 0x4E));
        }

        public void RefreshGlass()
        {
            if (sheet == null) return;
            var st = Store.Current.Settings;
            sheet.SetLook(st.GlassBlur / 100f, (byte)Math.Round(st.GlassTint * 2.3), 0x0B, 0x0D, 0x13);
        }

        /* ---- the same real glass as the sidebar, when Windows allows it ---- */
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
                    sheet = GlassNative.CreateHostBackdropSheet(carrier, 8, 8, 24);
                    RefreshGlass();
                    if (!solid) panel.Background = new SolidColorBrush(Color.FromArgb(0x06, 0, 0, 0)); // the tint is in the glass now; this keeps the panel clickable
                }
                catch (Exception ex)
                {
                    Log.Write("folder glass not available: " + ex.Message);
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
            Dismiss();
            if (carrier != IntPtr.Zero) { GlassNative.DestroyWindow(carrier); carrier = IntPtr.Zero; sheet = null; }
            Close();
        }
    }
}

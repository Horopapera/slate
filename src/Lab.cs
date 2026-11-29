// Slate glass lab, round two. Run with: Slate.exe --glasslab
//
// Round one showed that the classic Windows materials are dead ends for this panel: "blur behind" was removed from
// Windows 11 in 22H2, and acrylic falls back to a flat colour on any window that is not the active one.
// This round tries the two routes that do not depend on the window being active:
//   F  the composition layer's host backdrop brush (what custom acrylic is built from): frosted, drawn by Windows
//   G  the same, with the layered-window variant some working samples use
//   H  a magnifier lens: perfectly clear, live, very slightly enlarged (no blur possible)
// Each sample is a bare native window carrying the effect, with a transparent WPF window on top for the rim and text.
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Slate
{
    public static class GlassNative
    {
        public delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WNDCLASSEX
        {
            public int cbSize, style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string lpszMenuName, lpszClassName; public IntPtr hIconSm;
        }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ushort RegisterClassExW(ref WNDCLASSEX c);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateWindowExW(int ex, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);
        [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr hwnd, int key, byte alpha, int flags);
        [DllImport("user32.dll")] public static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, bool erase);
        [DllImport("user32.dll")] public static extern int SetWindowRgn(IntPtr hwnd, IntPtr rgn, bool redraw);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public const int ExNoRedirection = 0x00200000, ExToolWindow = 0x80, ExNoActivate = 0x08000000, ExTransparent = 0x20, ExTopmost = 0x8, ExLayered = 0x80000;
        public const int Popup = unchecked((int)0x80000000), Child = 0x40000000, Visible = 0x10000000;

        const string ClassName = "SlateGlassCarrier";
        static WndProc proc; // kept alive for the life of the process
        static bool registered;

        static IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            if (m == 0x84) return (IntPtr)(-1); // WM_NCHITTEST: clicks pass through to whatever is beneath
            if (m == 0x21) return (IntPtr)3;    // WM_MOUSEACTIVATE: never take focus
            return DefWindowProcW(h, m, w, l);
        }

        public static IntPtr CreateCarrier(int exStyle)
        {
            var inst = GetModuleHandleW(null);
            if (!registered)
            {
                proc = Proc;
                var wc = new WNDCLASSEX { cbSize = Marshal.SizeOf(typeof(WNDCLASSEX)), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc), hInstance = inst, lpszClassName = ClassName };
                RegisterClassExW(ref wc);
                registered = true;
            }
            return CreateWindowExW(exStyle, ClassName, "", Popup, 0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
        }

        /* ---- composition (the system visual layer) ---- */
        [StructLayout(LayoutKind.Sequential)] struct DispatcherQueueOptions { public int dwSize, threadType, apartmentType; }
        [DllImport("CoreMessaging.dll")] static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, [MarshalAs(UnmanagedType.IUnknown)] out object controller);
        static object queueController;

        [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICompositorDesktopInterop
        {
            void CreateDesktopWindowTarget(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool isTopmost, out IntPtr target);
        }

        public static void EnsureDispatcherQueue()
        {
            if (queueController != null) return;
            var o = new DispatcherQueueOptions { dwSize = 12, threadType = 2, apartmentType = 2 }; // current thread, STA
            int hr = CreateDispatcherQueueController(o, out queueController);
            if (hr != 0) { o.apartmentType = 0; hr = CreateDispatcherQueueController(o, out queueController); if (hr != 0) Marshal.ThrowExceptionForHR(hr); }
        }

        // Everything a host-backdrop glass sheet needs, kept together so nothing is collected while it is on screen.
        public class Sheet
        {
            public IntPtr Hwnd;
            public global::Windows.UI.Composition.Compositor Compositor;
            public global::Windows.UI.Composition.CompositionTarget Target;
            public global::Windows.UI.Composition.ContainerVisual Panel;   // clipped to the rounded shape
            public global::Windows.UI.Composition.SpriteVisual Glass;      // the live blurred view of what is behind
            public global::Windows.UI.Composition.SpriteVisual Shade;      // the tint that keeps text readable
            public global::Windows.UI.Composition.CompositionColorBrush ShadeBrush;
            public global::Windows.UI.Composition.CompositionRoundedRectangleGeometry Shape;
            public int AttributeResult;

            // Position and size in device pixels inside the carrier window.
            public void SetShape(float x, float y, float w, float h, float radius)
            {
                var size = new Vector2(w, h);
                Panel.Offset = new Vector3(x, y, 0);
                Panel.Size = size;
                Glass.Size = size;
                Shade.Size = size;
                Shape.Size = size;
                Shape.CornerRadius = new Vector2(radius, radius);
            }

            public void SetShown(bool shown) { Panel.IsVisible = shown; }

            // Fade the whole sheet, in step with the panel content fading in or out.
            public void Fade(float to, int milliseconds)
            {
                var a = Compositor.CreateScalarKeyFrameAnimation();
                a.InsertKeyFrame(1f, to);
                a.Duration = TimeSpan.FromMilliseconds(milliseconds);
                Panel.StartAnimation("Opacity", a);
            }

            // frost: 0 = clear (what is behind shows through sharp), 1 = fully frosted. Then a tint colour over it.
            public void SetLook(float frost, byte a, byte r, byte g, byte b)
            {
                Glass.Opacity = Math.Max(0f, Math.Min(1f, frost));
                ShadeBrush.Color = global::Windows.UI.Color.FromArgb(a, r, g, b);
            }
        }

        // A rounded sheet that shows whatever is behind the window, as Windows' host backdrop provides it.
        public static Sheet CreateHostBackdropSheet(IntPtr hwnd, int widthPx, int heightPx, float radiusPx)
        {
            EnsureDispatcherQueue();
            var s = new Sheet { Hwnd = hwnd };
            int on = 1;
            s.AttributeResult = DwmSetWindowAttribute(hwnd, 17, ref on, sizeof(int)); // DWMWA_USE_HOSTBACKDROPBRUSH
            // Windows versions that do not know this attribute cannot draw the backdrop: say so, and let the caller fall back.
            if (s.AttributeResult != 0) throw new NotSupportedException("host backdrop is not supported here (0x" + s.AttributeResult.ToString("X") + ")");
            s.Compositor = new global::Windows.UI.Composition.Compositor();
            IntPtr raw;
            ((ICompositorDesktopInterop)(object)s.Compositor).CreateDesktopWindowTarget(hwnd, true, out raw);
            s.Target = (global::Windows.UI.Composition.CompositionTarget)Marshal.GetObjectForIUnknown(raw);
            Marshal.Release(raw);

            var root = s.Compositor.CreateContainerVisual();
            root.RelativeSizeAdjustment = Vector2.One; // fills the carrier window whatever its size
            s.Panel = s.Compositor.CreateContainerVisual();
            s.Glass = s.Compositor.CreateSpriteVisual();
            s.Glass.Brush = s.Compositor.CreateHostBackdropBrush();
            s.Shade = s.Compositor.CreateSpriteVisual();
            s.ShadeBrush = s.Compositor.CreateColorBrush(global::Windows.UI.Color.FromArgb(0, 0, 0, 0));
            s.Shade.Brush = s.ShadeBrush;
            s.Shape = s.Compositor.CreateRoundedRectangleGeometry();
            s.Panel.Clip = s.Compositor.CreateGeometricClip(s.Shape);
            s.Panel.Children.InsertAtTop(s.Glass);
            s.Panel.Children.InsertAtTop(s.Shade);
            root.Children.InsertAtTop(s.Panel);
            s.SetShape(0, 0, widthPx, heightPx, radiusPx);
            s.Target.Root = root;
            return s;
        }

        /* ---- magnifier lens ---- */
        [DllImport("Magnification.dll")] public static extern bool MagInitialize();
        [DllImport("Magnification.dll")] public static extern bool MagUninitialize();
        [DllImport("Magnification.dll")] public static extern bool MagSetWindowSource(IntPtr hwnd, RECT rect);
        [DllImport("Magnification.dll")] public static extern bool MagSetWindowFilterList(IntPtr hwnd, int mode, int count, IntPtr[] list);
        [StructLayout(LayoutKind.Sequential)] public struct MagTransform { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 9)] public float[] v; }
        [DllImport("Magnification.dll")] public static extern bool MagSetWindowTransform(IntPtr hwnd, ref MagTransform t);
    }

    public static class GlassLab
    {
        static readonly List<object> keep = new List<object>();
        static readonly List<IntPtr> carriers = new List<IntPtr>();

        public static int Run()
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; // same conditions as the real panel
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (s, e) => { Log.Write("glass lab: " + e.Exception); e.Handled = true; };
            Action quit = () => { foreach (var h in carriers) GlassNative.DestroyWindow(h); try { GlassNative.MagUninitialize(); } catch { } app.Shutdown(); };

            var samples = new[]
            {
                new { Key = "F", Name = "Host backdrop", Note = "frosted, drawn by Windows" },
                new { Key = "G", Name = "Host backdrop, layered", Note = "same, second window style" },
                new { Key = "H", Name = "Lens", Note = "clear, live, slightly enlarged" },
            };
            double w = 260, h = 420, gap = 28;
            var wa = SystemParameters.WorkArea;
            double x0 = wa.Left + (wa.Width - (samples.Length * w + (samples.Length - 1) * gap)) / 2, y0 = wa.Top + 120;

            for (int i = 0; i < samples.Length; i++)
            {
                var s = samples[i];
                var status = new TextBlock { FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 18, 0, 0) };
                var body = new StackPanel { Margin = new Thickness(22, 18, 18, 16) };
                body.Children.Add(new TextBlock { Text = s.Key, FontSize = 56, FontWeight = FontWeights.Bold, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") });
                body.Children.Add(new TextBlock { Text = s.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 2, 0, 2) });
                body.Children.Add(new TextBlock { Text = s.Note, FontSize = 12.5, Foreground = new SolidColorBrush(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF)), TextWrapping = TextWrapping.Wrap });
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 26, 0, 0) };
                row.Children.Add(new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
                    Child = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 18, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
                row.Children.Add(new TextBlock { Text = "Sample app", FontSize = 14, Foreground = Brushes.White, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                body.Children.Add(row);
                body.Children.Add(status);
                body.Children.Add(new TextBlock { Text = "Click to close the lab", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 14, 0, 0) });

                var rim = new LinearGradientBrush(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), 90);
                var panel = new Border { CornerRadius = new CornerRadius(24), BorderBrush = rim, BorderThickness = new Thickness(1.2), Child = body,
                    Background = new SolidColorBrush(Color.FromArgb(0x14, 0x10, 0x13, 0x1C)) };
                var win = new Window
                {
                    Title = "Slate glass lab " + s.Key, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                    Topmost = true, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, ShowActivated = false,
                    Width = w, Height = h, Left = x0 + i * (w + gap), Top = y0, Content = panel, UseLayoutRounding = true,
                };
                win.MouseLeftButtonUp += (o, e) => quit();
                win.Show();

                var label = new WindowInteropHelper(win).Handle;
                GlassNative.RECT rc;
                GlassNative.GetWindowRect(label, out rc);
                int pw = rc.R - rc.L, ph = rc.B - rc.T;
                float scale = (float)(pw / w);
                int common = GlassNative.ExToolWindow | GlassNative.ExNoActivate | GlassNative.ExTransparent | GlassNative.ExTopmost;
                try
                {
                    if (s.Key == "H")
                    {
                        bool init = GlassNative.MagInitialize();
                        var host = GlassNative.CreateCarrier(common | GlassNative.ExLayered);
                        carriers.Add(host);
                        GlassNative.SetLayeredWindowAttributes(host, 0, 255, 2);
                        var mag = GlassNative.CreateWindowExW(0, "Magnifier", "", GlassNative.Child | GlassNative.Visible, 0, 0, pw, ph, host, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                        int d = (int)Math.Round(48 * scale);
                        GlassNative.SetWindowRgn(host, GlassNative.CreateRoundRectRgn(0, 0, pw + 1, ph + 1, d, d), true);
                        bool filtered = GlassNative.MagSetWindowFilterList(mag, 0, 2, new[] { host, label }); // leave ourselves out of the picture
                        var t = new GlassNative.MagTransform { v = new float[] { 1.03f, 0, 0, 0, 1.03f, 0, 0, 0, 1 } };
                        GlassNative.MagSetWindowTransform(mag, ref t);
                        GlassNative.SetWindowPos(host, label, rc.L, rc.T, pw, ph, 0x10 | 0x40);
                        int cx = (int)(pw * 0.03 / 2), cy = (int)(ph * 0.03 / 2);
                        var source = new GlassNative.RECT { L = rc.L + cx, T = rc.T + cy, R = rc.R - cx, B = rc.B - cy };
                        var tick = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
                        tick.Tick += (o, e) => { GlassNative.MagSetWindowSource(mag, source); GlassNative.InvalidateRect(mag, IntPtr.Zero, true); };
                        tick.Start();
                        keep.Add(tick);
                        status.Text = "init " + init + ", magnifier " + (mag != IntPtr.Zero) + ", self-exclude " + filtered;
                    }
                    else
                    {
                        var carrier = GlassNative.CreateCarrier(common | GlassNative.ExNoRedirection | (s.Key == "G" ? GlassNative.ExLayered : 0));
                        carriers.Add(carrier);
                        if (s.Key == "G") GlassNative.SetLayeredWindowAttributes(carrier, 0, 255, 2);
                        var sheet = GlassNative.CreateHostBackdropSheet(carrier, pw, ph, 24 * scale);
                        keep.Add(sheet);
                        GlassNative.SetWindowPos(carrier, label, rc.L, rc.T, pw, ph, 0x10 | 0x40); // one call: no activate + show
                        status.Text = "window " + (carrier != IntPtr.Zero) + ", backdrop attribute 0x" + sheet.AttributeResult.ToString("X");
                    }
                }
                catch (Exception ex)
                {
                    status.Text = "Failed: " + ex.GetType().Name + ": " + ex.Message;
                    status.Foreground = Brushes.OrangeRed;
                    Log.Write("glass lab " + s.Key + ": " + ex);
                }
            }

            var mem = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            mem.Tick += (o, e) => { mem.Stop(); var p = System.Diagnostics.Process.GetCurrentProcess(); Log.Write("glass lab memory MB working=" + p.WorkingSet64 / 1048576 + " private=" + p.PrivateMemorySize64 / 1048576 + " cpu=" + p.TotalProcessorTime.TotalSeconds.ToString("0.00") + "s"); };
            mem.Start();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
            timer.Tick += (o, e) => quit();
            timer.Start();
            app.Run();
            return 0;
        }
    }
}

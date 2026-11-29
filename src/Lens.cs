// Slate edge lens: the part of the glass that bends what is behind it.
//
// A Windows magnifier control sits in its own click-through window underneath the frosted sheet. It shows the live
// screen behind the panel (never the panel itself), squeezed inward by a few pixels on every side: at the centre
// nothing moves, at each edge the picture is displaced towards the middle. The frosted sheet above is pulled in
// slightly, so a thin clear ring of that displaced picture shows around it. That ring is what reads as refraction.
// The magnifier cannot blur and has to be told to repaint, so it is refreshed on a modest timer and only while shown.
using System;
using System.Windows;

namespace Slate
{
    public class GlassLens
    {
        public IntPtr Host { get; private set; }
        IntPtr mag;
        static bool initialised;
        GlassNative.RECT source;
        bool hasSource;

        public static GlassLens Create()
        {
            if (!initialised)
            {
                if (!GlassNative.MagInitialize()) throw new InvalidOperationException("the Windows magnifier could not be started");
                initialised = true;
            }
            var lens = new GlassLens();
            lens.Host = GlassNative.CreateCarrier(GlassNative.ExToolWindow | GlassNative.ExNoActivate | GlassNative.ExTransparent | GlassNative.ExTopmost | GlassNative.ExLayered);
            if (lens.Host == IntPtr.Zero) throw new InvalidOperationException("the lens window could not be created");
            GlassNative.SetLayeredWindowAttributes(lens.Host, 0, 255, 2);
            lens.mag = GlassNative.CreateWindowExW(0, "Magnifier", "", GlassNative.Child | GlassNative.Visible, 0, 0, 8, 8, lens.Host, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (lens.mag == IntPtr.Zero) { GlassNative.DestroyWindow(lens.Host); lens.Host = IntPtr.Zero; throw new InvalidOperationException("the magnifier control could not be created"); }
            return lens;
        }

        // Windows the lens must never show: Slate's own. False means Windows refused, and the lens would show Slate itself.
        public bool Exclude(IntPtr[] windows)
        {
            return GlassNative.MagSetWindowFilterList(mag, 0, windows.Length, windows);
        }

        // window: Slate's window rectangle on screen. panel: the panel's rectangle inside it. All in device pixels.
        // squeeze: how far the picture is pushed inward at each edge. below: the window to sit directly under.
        // Returns false if Windows refused the lens transform (the caller should give the lens up).
        public bool Update(GlassNative.RECT window, Rect panel, double squeeze, double radius, IntPtr below, bool show)
        {
            if (Host == IntPtr.Zero) return true;
            int ww = window.R - window.L, wh = window.B - window.T;
            int l = (int)Math.Round(panel.X), t = (int)Math.Round(panel.Y), r = (int)Math.Round(panel.Right), b = (int)Math.Round(panel.Bottom);
            int w = r - l, h = b - t;
            bool usable = w > squeeze * 4 && h > squeeze * 4;

            if (usable)
            {
                // Shape and size first, so the window never appears unclipped.
                int d = (int)Math.Round(radius * 2);
                var rgn = GlassNative.CreateRoundRectRgn(l, t, r + 1, b + 1, d, d);
                if (rgn != IntPtr.Zero && GlassNative.SetWindowRgn(Host, rgn, true) == 0) GlassNative.DeleteObject(rgn); // on success Windows owns it
                // The magnifier only covers the panel itself: it captures and stretches exactly what can be seen, no more.
                GlassNative.SetWindowPos(mag, IntPtr.Zero, l, t, w, h, 0x10 | 0x4);

                // Stretch so the panel shows the screen area that is "squeeze" pixels smaller on every side.
                double sx = w / (w - 2 * squeeze), sy = h / (h - 2 * squeeze);
                var m = new GlassNative.MagTransform { v = new float[] { (float)sx, 0, 0, 0, (float)sy, 0, 0, 0, 1 } };
                if (!GlassNative.MagSetWindowTransform(mag, ref m)) { Hide(); return false; }
                int sl = window.L + l + (int)Math.Round(squeeze), st = window.T + t + (int)Math.Round(squeeze);
                source = new GlassNative.RECT { L = sl, T = st, R = sl + (int)Math.Round(w / sx), B = st + (int)Math.Round(h / sy) };
                hasSource = true;
            }
            GlassNative.SetWindowPos(Host, below, window.L, window.T, ww, wh, 0x10 | (show && usable && hasSource ? 0x40 : 0x80));
            if (show && usable) Repaint();
            return true;
        }

        // The magnifier only redraws when asked.
        public void Repaint()
        {
            if (!hasSource || mag == IntPtr.Zero) return;
            GlassNative.MagSetWindowSource(mag, source);
            GlassNative.InvalidateRect(mag, IntPtr.Zero, true);
        }

        public void Hide()
        {
            if (Host != IntPtr.Zero) GlassNative.SetWindowPos(Host, IntPtr.Zero, 0, 0, 0, 0, 0x10 | 0x80 | 0x2 | 0x1 | 0x4); // hide only
        }

        public void Destroy()
        {
            if (Host != IntPtr.Zero) { GlassNative.DestroyWindow(Host); Host = IntPtr.Zero; mag = IntPtr.Zero; hasSource = false; }
        }
    }
}

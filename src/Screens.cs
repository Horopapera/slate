// Slate: which display the panel lives on (feature 14). Settings.Monitor holds a display's device name (\\.\DISPLAY2),
// "" meaning the main display. A display that is not connected falls back to the main display while the setting is
// kept, so the panel returns to it when it is plugged in again.
// WorkArea and Bounds are read from the panel's constructor onwards (and Bounds on every layout pass), so they work
// before Init and never list the displays more often than every 2 seconds.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Slate
{
    public static class Screens
    {
        static readonly object gate = new object();
        static readonly Stopwatch clock = Stopwatch.StartNew(); // not the wall clock, which can be set back
        static Rect work, bounds;
        static string cachedFor; // the setting the cache was made for: choosing another display shows at once, not after 2 s
        static long cachedAt = long.MinValue;
        static int refreshes; // how many times the displays were really listed (the self-test watches it)

        static string Chosen { get { var st = Store.Current; return (st == null || st.Settings == null ? "" : st.Settings.Monitor) ?? ""; } }

        // One listing of the displays refreshes both rectangles.
        static void Refresh()
        {
            var device = Chosen;
            lock (gate)
            {
                long now = clock.ElapsedMilliseconds;
                if (cachedFor == device && now - cachedAt < 2000) return;
                work = Monitors.WorkAreaDips(device);
                bounds = Monitors.BoundsDips(device);
                cachedFor = device;
                cachedAt = now;
                refreshes++;
            }
        }

        // Where the panel, its pop-outs and the widget may sit, in WPF units.
        public static Rect WorkArea { get { Refresh(); lock (gate) return work; } }
        // The whole of that display in WPF units (the glass picture fallback is laid over it).
        public static Rect Bounds { get { Refresh(); lock (gate) return bounds; } }

        // Forget the cached rectangles (a display was plugged or unplugged).
        public static void Invalidate() { lock (gate) { cachedFor = null; } }

        public static void Init()
        {
            Invalidate();
            Ext.AddSettingsRow("prefs", 15, BuildRow);
        }

        public static void Shutdown() { } // no timers, hooks or subscriptions: nothing to stop

        static UIElement BuildRow(SettingsWindow w)
        {
            var all = Monitors.All();
            if (all.Count <= 1)
            {
                var only = SettingsWindow.Pill("Pill", "Main display", null, () => { });
                only.IsEnabled = false;
                return SettingsWindow.SetRow(null, "Display", "Only one display", only);
            }
            var device = Chosen;
            var current = all.FirstOrDefault(m => string.Equals(m.Device, device, StringComparison.OrdinalIgnoreCase));
            bool missing = device.Length > 0 && current == null;
            string text = current == null ? "Main display" : current.Label;
            string desc = missing ? "The chosen display is not connected, so the panel is on the main display for now."
                                  : "Which display the panel, its pop-outs and the widget use.";
            if (all.Select(m => m.Dpi).Distinct().Count() > 1)
                desc += " Displays with a different scale than the main one show the panel slightly soft.";

            var pill = SettingsWindow.Pill("Pill", text, Glyph.Desktop, () => { });
            var menu = new ContextMenu { PlacementTarget = pill, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 4 };
            pill.Click += (s, e) =>
            {
                menu.Items.Clear();
                menu.Items.Add(Ui.MenuItem(device.Length == 0 ? Glyph.Check : "", "Main display", () => w.SaveSettings(x => x.Monitor = "")));
                foreach (var m in all)
                {
                    var dev = m.Device;
                    menu.Items.Add(Ui.MenuItem(string.Equals(dev, device, StringComparison.OrdinalIgnoreCase) ? Glyph.Check : "", m.Label, () => w.SaveSettings(x => x.Monitor = dev)));
                }
                menu.IsOpen = true;
            };
            return SettingsWindow.SetRow(Glyph.Desktop, "Display", desc, pill);
        }

        public static void SelfTest(Action<bool, string> check, string root)
        {
            var st = Store.Current;
            var was = st.Settings.Monitor;
            try
            {
                var wa = SystemParameters.WorkArea;
                var main = Monitors.BoundsDips("");
                foreach (var dev in new[] { "", "\\\\.\\NOPE" })
                {
                    st.Settings.Monitor = dev;
                    Invalidate();
                    check(WorkArea.Width > 0 && WorkArea == wa, "screens: the work area is the main display's when the setting is \"" + dev + "\"");
                    check(Bounds.Width > 0 && Bounds == main && Bounds == new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight), "screens: the bounds are the main display's when the setting is \"" + dev + "\"");
                }
                // the cache follows the setting at once, and holds for repeated reads
                st.Settings.Monitor = "";
                Invalidate();
                var first = WorkArea;
                var primary = Monitors.All().FirstOrDefault(m => m.Primary);
                if (primary != null)
                {
                    st.Settings.Monitor = primary.Device;
                    var viaDevice = WorkArea;
                    check(Math.Abs(viaDevice.Width - first.Width) < 1.5 && Math.Abs(viaDevice.Height - first.Height) < 1.5, "screens: choosing the main display by name gives the same area");
                }
                st.Settings.Monitor = "";
                Invalidate();
                var warm = WorkArea; // lists the displays once
                int before = refreshes;
                for (int i = 0; i < 2000; i++) { var r = Bounds; var q = WorkArea; }
                check(refreshes - before <= 1, "screens: repeated reads come from the cache and do not list the displays each time"); // 1 allowed: the 2 s expiry may pass mid-loop
                before = refreshes;
                st.Settings.Monitor = "\\\\.\\NOPE";
                var other = WorkArea;
                check(refreshes - before == 1, "screens: changing the setting lists the displays again at once");
            }
            catch (Exception ex) { check(false, "screens test failed: " + ex.Message); }
            finally { st.Settings.Monitor = was; Invalidate(); }
        }
    }
}

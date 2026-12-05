// Slate: open a whole group, and put its windows back where they were (feature 6). Adds "Open all" and a "Window
// positions" submenu to every group's menu. Nothing runs while idle: the launch queue and the placement watcher exist
// only for the seconds after an "Open all", and both stop by themselves.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Slate
{
    public static class GroupLaunch
    {
        const int LaunchGapMs = 150, WatchTickMs = 400, WatchForSeconds = 30;

        static Action<ContextMenu, Group, List<AppEntry>> menuHandler;
        static readonly Dictionary<string, DispatcherTimer> queues = new Dictionary<string, DispatcherTimer>();   // group id -> its launch queue
        static readonly Dictionary<string, DispatcherTimer> watchers = new Dictionary<string, DispatcherTimer>(); // group id -> its placement watcher

        public static void Init()
        {
            menuHandler = AddToMenu;
            Ext.GroupMenu.Add(menuHandler);
        }

        public static void Shutdown()
        {
            if (menuHandler != null) { Ext.GroupMenu.Remove(menuHandler); menuHandler = null; }
            foreach (var t in queues.Values.Concat(watchers.Values).ToList()) t.Stop();
            queues.Clear();
            watchers.Clear();
        }

        static void Toast(string message, bool error)
        {
            var w = SlateApp.Sidebar;
            if (w != null) Ext.Safely("group launch toast", () => w.ShowToast(message, error));
        }

        // The group as it is saved now (the menu's copy may be stale if the list was reloaded since it opened).
        static Group Current(Group g) { return g == null ? null : Store.Current.Groups.FirstOrDefault(x => x.Id == g.Id); }

        static List<AppEntry> Visible() { return Store.Current.Apps.Where(a => !a.Hidden).ToList(); }

        static void AddToMenu(ContextMenu menu, Group g, List<AppEntry> members)
        {
            if (g == null || members == null || members.Count == 0) return;
            var list = members.ToList();
            menu.Items.Add(Ui.MenuItem(Glyph.Open, "Open all", () => OpenAll(g, list)));

            var sub = new MenuItem { Header = "Window positions", Icon = Ui.Icon(Glyph.Desktop, 15, "Ink2") };
            bool has = g.Layout != null && g.Layout.Count > 0;
            sub.Items.Add(Ui.MenuItem(Glyph.Add, has ? "Remember where they are now (replaces the saved ones)" : "Remember where they are now", () => Capture(g, list)));
            var put = Ui.MenuItem(g.RestoreLayout ? Glyph.Check : "", "Put them back when opening all", () =>
            {
                var cur = Current(g);
                if (cur == null) return;
                cur.RestoreLayout = !cur.RestoreLayout;
                Store.Commit();
            });
            put.IsEnabled = has; // nothing to put back until positions are remembered
            sub.Items.Add(put);
            var forget = Ui.MenuItem(Glyph.Delete, "Forget", () =>
            {
                var cur = Current(g);
                if (cur == null) return;
                cur.Layout = null;
                cur.RestoreLayout = false;
                Store.Commit();
                Toast("Window positions forgotten", false);
            });
            forget.IsEnabled = has;
            sub.Items.Add(forget);
            menu.Items.Add(sub);
        }

        /* ---- open all ---- */

        // Which panel app each open window belongs to, judged over all visible apps (so a window is never claimed by a
        // member when another entry owns it better). Windows keep the snapshot's first-seen order.
        static List<KeyValuePair<string, IntPtr>> WindowsByApp(List<OpenWindow> windows, List<AppEntry> visible, ICollection<string> only)
        {
            var list = new List<KeyValuePair<string, IntPtr>>();
            foreach (var w in windows)
            {
                AppEntry owner = null;
                try { owner = AppIdentity.BestOwner(visible, w); } catch { }
                if (owner != null && (only == null || only.Contains(owner.Id))) list.Add(new KeyValuePair<string, IntPtr>(owner.Id, w.Hwnd));
            }
            return list;
        }

        // Each member in panel order, 150 ms apart: a running one is brought forward, the rest are started.
        static void OpenAll(Group menuGroup, List<AppEntry> members)
        {
            var g = Current(menuGroup) ?? menuGroup;
            DispatcherTimer old;
            if (queues.TryGetValue(g.Id, out old)) { old.Stop(); queues.Remove(g.Id); }

            var ids = new HashSet<string>(members.Select(m => m.Id));
            var running = new Dictionary<string, IntPtr>();
            try
            {
                foreach (var p in WindowsByApp(OpenWindows.Snapshot(), Visible(), ids))
                    if (!running.ContainsKey(p.Key)) running[p.Key] = p.Value; // its first window
            }
            catch (Exception ex) { Log.Write("open all: listing windows failed: " + ex.Message); }

            if (g.RestoreLayout && g.Layout != null && g.Layout.Count > 0) Watch(g, ids);

            var pending = new Queue<AppEntry>(members);
            Action next = () =>
            {
                if (pending.Count == 0) return;
                var app = pending.Dequeue();
                IntPtr hwnd;
                if (running.TryGetValue(app.Id, out hwnd)) { Ext.Safely("open all: switching to " + app.Name, () => OpenWindows.Activate(hwnd)); return; }
                try { Shell.Launch(app); }
                catch (Exception ex) { Toast(ex.Message, true); } // one app that will not start does not stop the rest
            };
            next();
            if (pending.Count == 0) return;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(LaunchGapMs) };
            timer.Tick += (s, e) =>
            {
                next();
                if (pending.Count > 0) return;
                timer.Stop();
                DispatcherTimer mine;
                if (queues.TryGetValue(g.Id, out mine) && mine == timer) queues.Remove(g.Id);
            };
            queues[g.Id] = timer;
            timer.Start();
        }

        /* ---- window positions ---- */

        // Notes where each member's open windows sit now: per member, its windows in first-seen order.
        static void Capture(Group menuGroup, List<AppEntry> members)
        {
            var g = Current(menuGroup);
            if (g == null) return;
            var spots = new List<WindowSpot>();
            try
            {
                var byApp = WindowsByApp(OpenWindows.Snapshot(), Visible(), new HashSet<string>(members.Select(m => m.Id)));
                foreach (var m in members)
                {
                    int n = 0;
                    foreach (var p in byApp.Where(p => p.Key == m.Id))
                    {
                        WindowSpot spot;
                        if (!Placement.Get(p.Value, out spot) || spot == null) continue;
                        spot.ShowCmd = Unminimised(spot.ShowCmd);
                        spot.AppId = m.Id;
                        spot.Index = n++;
                        spots.Add(spot);
                    }
                }
            }
            catch (Exception ex) { Log.Write("remembering window positions failed: " + ex.Message); }
            if (spots.Count == 0) { Toast("None of this group's apps has a window open, so there is nothing to remember.", false); return; }
            bool first = g.Layout == null || g.Layout.Count == 0;
            g.Layout = spots;
            if (first) g.RestoreLayout = true; // remembering for the first time means wanting them back; the tick can be cleared
            Store.Commit();
            Toast("Remembered " + spots.Count + (spots.Count == 1 ? " window" : " windows") + (g.RestoreLayout ? ". Open all puts them back." : "."), false);
        }

        // A window minimised when remembered keeps its normal rectangle and display, but comes back shown:
        // replaying SW_SHOWMINIMIZED (2), SW_MINIMIZE (6) or SW_SHOWMINNOACTIVE (7) would hide what Open all just opened.
        static int Unminimised(int showCmd) { return showCmd == 2 || showCmd == 6 || showCmd == 7 ? 1 : showCmd; }

        /* For 30 s after an Open all, every 400 ms: windows of the group's apps are paired with the saved spots and each
           window is placed once (an app that restores its own position afterwards wins; fighting it would flicker).
           A window is placed only from its second sighting, so it has had a moment to appear in its own spot first.
           Spots on a display that is not connected are skipped. One watcher per group. */
        static void Watch(Group g, HashSet<string> memberIds)
        {
            DispatcherTimer old;
            if (watchers.TryGetValue(g.Id, out old)) { old.Stop(); watchers.Remove(g.Id); }

            var displays = Monitors.All();
            var remaining = new List<WindowSpot>();
            foreach (var spot in g.Layout.Where(s => s != null && memberIds.Contains(s.AppId)))
            {
                var m = string.IsNullOrEmpty(spot.Monitor) ? null : displays.FirstOrDefault(d => string.Equals(d.Device, spot.Monitor, StringComparison.OrdinalIgnoreCase));
                if (m == null) { Log.Write("open all: a window of " + spot.AppId + " was on " + (spot.Monitor ?? "?") + ", which is not connected: left where it opens"); continue; }
                if (spot.Dpi > 0 && m.Dpi != spot.Dpi) Log.Write("open all: " + m.Device + " is now at " + m.Dpi + " dpi, the position was saved at " + spot.Dpi + " dpi: applied anyway");
                remaining.Add(spot);
            }
            if (remaining.Count == 0) return;

            var placed = new HashSet<IntPtr>();
            var seen = new HashSet<IntPtr>();
            var until = DateTime.UtcNow.AddSeconds(WatchForSeconds);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(WatchTickMs) };
            Action stop = () =>
            {
                timer.Stop();
                DispatcherTimer mine;
                if (watchers.TryGetValue(g.Id, out mine) && mine == timer) watchers.Remove(g.Id);
            };
            timer.Tick += (s, e) =>
            {
                try
                {
                    var now = WindowsByApp(OpenWindows.Snapshot(), Visible(), memberIds);
                    var ready = now.Where(p => seen.Contains(p.Value)).ToList();
                    foreach (var p in now) seen.Add(p.Value);
                    foreach (var pair in Match(remaining, ready, placed))
                    {
                        if (Placement.Hung(pair.Value)) continue; // not answering yet: left for a later tick, not placed now
                        placed.Add(pair.Value);
                        remaining.Remove(pair.Key);
                        // false for a window of an app running as administrator, which Slate may not move: left alone, quietly
                        if (!Placement.Set(pair.Value, pair.Key)) Log.Write("open all: a window of " + pair.Key.AppId + " could not be placed");
                    }
                }
                catch (Exception ex) { Log.Write("open all: placing windows failed: " + ex.Message); stop(); return; }
                if (remaining.Count == 0 || DateTime.UtcNow > until) stop();
            };
            watchers[g.Id] = timer;
            timer.Start();
        }

        // Pairs saved spots with windows now open: per app, spots in Index order with that app's windows in order, skipping placed ones.
        // Apps with no spots, and windows beyond an app's spots, are left out. The caller passes only the spots still to fill.
        public static List<KeyValuePair<WindowSpot, IntPtr>> Match(IList<WindowSpot> spots, IList<KeyValuePair<string, IntPtr>> windowsByApp, ISet<IntPtr> alreadyPlaced)
        {
            var pairs = new List<KeyValuePair<WindowSpot, IntPtr>>();
            if (spots == null || windowsByApp == null) return pairs;
            foreach (var app in spots.Where(s => s != null && !string.IsNullOrEmpty(s.AppId)).GroupBy(s => s.AppId, StringComparer.Ordinal))
            {
                var free = windowsByApp.Where(p => p.Key == app.Key && p.Value != IntPtr.Zero && (alreadyPlaced == null || !alreadyPlaced.Contains(p.Value)))
                                       .Select(p => p.Value).Distinct().ToList();
                var ordered = app.OrderBy(s => s.Index).ToList();
                for (int i = 0; i < Math.Min(free.Count, ordered.Count); i++) pairs.Add(new KeyValuePair<WindowSpot, IntPtr>(ordered[i], free[i]));
            }
            return pairs;
        }

        public static void SelfTest(Action<bool, string> check, string root)
        {
            Func<string, int, WindowSpot> spot = (app, i) => new WindowSpot { AppId = app, Index = i, Left = i * 100 };
            var s0 = spot("notepad", 0); var s1 = spot("notepad", 1); var p0 = spot("paint", 0);
            IntPtr w1 = (IntPtr)101, w2 = (IntPtr)102, w3 = (IntPtr)103, c1 = (IntPtr)201, x1 = (IntPtr)301;
            Func<string, IntPtr, KeyValuePair<string, IntPtr>> win = (app, h) => new KeyValuePair<string, IntPtr>(app, h);

            // spots listed out of order still pair by Index; windows pair in the order they are listed
            var m = Match(new[] { s1, s0 }, new[] { win("notepad", w1), win("notepad", w2) }, new HashSet<IntPtr>());
            check(m.Count == 2 && m.Any(p => p.Key == s0 && p.Value == w1) && m.Any(p => p.Key == s1 && p.Value == w2), "group launch: two Notepad spots pair with two Notepad windows in order");

            m = Match(new[] { s0, s1 }, new[] { win("notepad", w1), win("notepad", w2), win("notepad", w3) }, new HashSet<IntPtr> { w1 });
            check(m.Count == 2 && m[0].Key == s0 && m[0].Value == w2 && m[1].Key == s1 && m[1].Value == w3, "group launch: windows already placed are skipped");

            m = Match(new[] { s0, s1, p0 }, new[] { win("calc", c1), win("notepad", w1), win("other", x1) }, null);
            check(m.Count == 1 && m[0].Key == s0 && m[0].Value == w1, "group launch: apps without spots are ignored, and a spot with no window yet waits");

            m = Match(new[] { p0 }, new[] { win("paint", w1), win("paint", w2) }, new HashSet<IntPtr>());
            check(m.Count == 1 && m[0].Value == w1, "group launch: extra windows beyond an app's spots are left alone");

            check(Match(null, null, null).Count == 0 && Match(new WindowSpot[0], new[] { win("notepad", w1) }, null).Count == 0, "group launch: nothing saved, nothing placed");

            check(Unminimised(2) == 1 && Unminimised(6) == 1 && Unminimised(7) == 1 && Unminimised(3) == 3 && Unminimised(1) == 1 && Unminimised(0) == 0, "group launch: a window minimised when remembered comes back shown, maximised stays maximised");
        }
    }
}

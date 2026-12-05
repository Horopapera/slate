// Slate: remembering launches for the Recent and Frequent groups (feature 5). Each launch of a panel app is noted in
// <DataDir>\usage.json (count, last time, a decaying score), kept on this PC only and never in state.json, so backups
// and the empty-list safeguard are untouched. Nothing runs while Slate is idle: the only timer is the 2 s save after a launch.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Slate
{
    public class UsageEntry
    {
        public int Count;
        public string LastUtc = "";   // ISO 8601 round-trip text, UTC
        public double Score;          // frecency at LastUtc: each launch adds 1, and it halves every 14 days without one
    }

    public static class Usage
    {
        const double HalfLifeDays = 14;

        static readonly object gate = new object();
        static Dictionary<string, UsageEntry> log;  // null until first needed
        static string loadedFrom;                   // the file the log was read from (the self-test switches DataDir)
        static bool dirty;
        static DispatcherTimer saveTimer;
        static Action<AppEntry> onLaunched;
        static Func<Group, List<AppEntry>, List<AppEntry>> recentResolver, frequentResolver;
        static Ext.SettingsRow settingsRow;

        static string FilePath { get { return Path.Combine(Paths.DataDir, "usage.json"); } }

        public static void Init()
        {
            onLaunched = Record;
            Shell.Launched += onLaunched;
            RegisterResolvers();
            int before = Ext.SettingsRows.Count;
            Ext.AddSettingsRow("prefs", 150, BuildRow);
            settingsRow = Ext.SettingsRows.Count > before ? Ext.SettingsRows[Ext.SettingsRows.Count - 1] : null;
        }

        public static void Shutdown()
        {
            if (onLaunched != null) { Shell.Launched -= onLaunched; onLaunched = null; }
            if (saveTimer != null) { saveTimer.Stop(); saveTimer = null; }
            Flush();
            UnregisterResolvers();
            if (settingsRow != null) { Ext.SettingsRows.Remove(settingsRow); settingsRow = null; }
        }

        // The two smart group kinds. Members come from the visible apps only, so hidden and removed apps never show.
        public static void RegisterResolvers()
        {
            // Off means the groups stop showing the history too, not only that nothing new is noted (the file stays until "Clear history").
            recentResolver = (g, visible) => Tracking() ? Recent(visible, Snapshot()) : new List<AppEntry>();
            frequentResolver = (g, visible) => Tracking() ? Frequent(visible, Snapshot(), DateTime.UtcNow) : new List<AppEntry>();
            GroupMembers.Resolvers["recent"] = recentResolver;
            GroupMembers.Resolvers["frequent"] = frequentResolver;
        }

        static bool Tracking() { var st = Store.Current; return st != null && st.Settings != null && st.Settings.TrackUsage; }

        static void UnregisterResolvers()
        {
            Func<Group, List<AppEntry>, List<AppEntry>> r;
            if (recentResolver != null && GroupMembers.Resolvers.TryGetValue("recent", out r) && r == recentResolver) GroupMembers.Resolvers.Remove("recent");
            if (frequentResolver != null && GroupMembers.Resolvers.TryGetValue("frequent", out r) && r == frequentResolver) GroupMembers.Resolvers.Remove("frequent");
            recentResolver = frequentResolver = null;
        }

        static UIElement BuildRow(SettingsWindow w)
        {
            var s = Store.Current.Settings;
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            controls.Children.Add(SettingsWindow.Pill("PillQuiet", "Clear history", null, () => { Clear(); w.ShowToast("Recent and Frequent history cleared."); }));
            var sw = SettingsWindow.Switch(s.TrackUsage, v => w.SaveSettings(x => x.TrackUsage = v));
            sw.Margin = new Thickness(12, 0, 0, 0);
            controls.Children.Add(sw);
            return SettingsWindow.SetRow(null, "Remember what I open", "For the Recent and Frequent groups. Kept on this PC only, never sent anywhere.", controls);
        }

        /* ---- the log ---- */

        // The log for the current data folder, read on first use. Call under the lock.
        static Dictionary<string, UsageEntry> Loaded()
        {
            var file = FilePath;
            if (log != null && loadedFrom == file) return log;
            Dictionary<string, UsageEntry> read = null;
            try { if (File.Exists(file)) read = Store.ReadJson<Dictionary<string, UsageEntry>>(file); }
            catch (Exception ex) { Log.Write("usage.json could not be read: " + ex.Message); }
            log = new Dictionary<string, UsageEntry>(StringComparer.Ordinal);
            if (read != null) foreach (var p in read) if (!string.IsNullOrEmpty(p.Key) && p.Value != null) log[p.Key] = p.Value;
            loadedFrom = file;
            dirty = false;
            return log;
        }

        // A copy, so a resolver never reads the log while a launch is being noted (Launched may come from another thread).
        static Dictionary<string, UsageEntry> Snapshot()
        {
            lock (gate) return Loaded().ToDictionary(p => p.Key, p => new UsageEntry { Count = p.Value.Count, LastUtc = p.Value.LastUtc, Score = p.Value.Score });
        }

        public static void Record(AppEntry a) { Record(a, DateTime.UtcNow); }

        // Notes one launch at nowUtc. Ignored when tracking is off, or for anything that is not one of the panel's
        // own apps (a Start menu item from the launcher has Id "").
        public static void Record(AppEntry a, DateTime nowUtc)
        {
            if (a == null || string.IsNullOrEmpty(a.Id)) return;
            var st = Store.Current;
            if (st == null || st.Settings == null || !st.Settings.TrackUsage) return;
            if (st.Apps == null || !st.Apps.Any(x => x != null && x.Id == a.Id)) return;
            lock (gate)
            {
                var l = Loaded();
                UsageEntry e;
                if (!l.TryGetValue(a.Id, out e)) l[a.Id] = e = new UsageEntry();
                e.Score = Decayed(e, nowUtc) + 1;
                e.Count++;
                e.LastUtc = nowUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
                dirty = true;
            }
            ScheduleSave();
            GroupMembers.RaiseChanged(); // the panel redraws Recent and Frequent (critique 2)
        }

        // Forgets every launch and removes the file.
        public static void Clear()
        {
            lock (gate)
            {
                log = new Dictionary<string, UsageEntry>(StringComparer.Ordinal);
                loadedFrom = FilePath;
                dirty = false;
                try { if (File.Exists(loadedFrom)) File.Delete(loadedFrom); } catch (Exception ex) { Log.Write("usage.json could not be removed: " + ex.Message); }
            }
            GroupMembers.RaiseChanged();
        }

        // Saved 2 s after the last launch, so a burst (Open all) is one write. Only where there is a UI thread to time it on;
        // elsewhere (the self-test) the caller flushes.
        static void ScheduleSave()
        {
            var app = Application.Current;
            if (app == null) return;
            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (onLaunched == null) return; // shut down in the meantime: Shutdown has flushed
                if (saveTimer == null)
                {
                    saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    saveTimer.Tick += (s, e) => { var t = (DispatcherTimer)s; t.Stop(); Flush(); };
                }
                saveTimer.Stop();
                saveTimer.Start();
            }));
        }

        // Writes usage.json if anything changed. Entries for apps no longer in the list are dropped, except while the
        // list is missing or protected (then every app would look removed).
        public static void Flush()
        {
            lock (gate)
            {
                if (log == null || !dirty) return;
                try
                {
                    var apps = Store.Current == null ? null : Store.Current.Apps;
                    if (!Store.Protected && apps != null && apps.Count > 0)
                    {
                        var ids = new HashSet<string>(apps.Where(a => a != null).Select(a => a.Id));
                        foreach (var k in log.Keys.Where(k => !ids.Contains(k)).ToList()) log.Remove(k);
                    }
                    Directory.CreateDirectory(Paths.DataDir);
                    Store.WriteJson(loadedFrom ?? FilePath, log);
                    dirty = false;
                }
                catch (Exception ex) { Log.Write("usage.json could not be saved: " + ex.Message); }
            }
        }

        // For the self-test: forget what is in memory so the next use reads the file again.
        static void Unload() { lock (gate) { log = null; loadedFrom = null; dirty = false; } }

        /* ---- pure ranking ---- */

        static DateTime When(UsageEntry e)
        {
            DateTime t;
            if (e != null && !string.IsNullOrEmpty(e.LastUtc) && DateTime.TryParse(e.LastUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t)) return t.ToUniversalTime();
            return DateTime.MinValue;
        }

        // The score as it stands at nowUtc: halved for every 14 days since the last launch (a clock that went back counts as no time).
        public static double Decayed(UsageEntry e, DateTime nowUtc)
        {
            if (e == null || e.Score <= 0) return 0;
            var last = When(e);
            if (last == DateTime.MinValue) return 0;
            double days = Math.Max(0, (nowUtc.ToUniversalTime() - last).TotalDays);
            return e.Score * Math.Pow(0.5, days / HalfLifeDays);
        }

        // The visible apps most recently opened, newest first. Apps never opened, and log entries for apps not visible, are left out.
        public static List<AppEntry> Recent(IEnumerable<AppEntry> visible, IDictionary<string, UsageEntry> log, int max = 8)
        {
            if (visible == null || log == null || max <= 0) return new List<AppEntry>();
            return visible.Where(a => a != null && !string.IsNullOrEmpty(a.Id)).Distinct()
                .Select(a => { UsageEntry e; log.TryGetValue(a.Id, out e); return new { a, e }; })
                .Where(x => x.e != null && x.e.Count > 0 && When(x.e) != DateTime.MinValue)
                .OrderByDescending(x => When(x.e)).ThenByDescending(x => x.e.Count)
                .Take(max).Select(x => x.a).ToList();
        }

        // The visible apps opened most, by the decayed score at nowUtc (so an app used a lot long ago falls below one used
        // a little lately); ties go to the higher count, then the later launch.
        public static List<AppEntry> Frequent(IEnumerable<AppEntry> visible, IDictionary<string, UsageEntry> log, DateTime nowUtc, int max = 8)
        {
            if (visible == null || log == null || max <= 0) return new List<AppEntry>();
            return visible.Where(a => a != null && !string.IsNullOrEmpty(a.Id)).Distinct()
                .Select(a => { UsageEntry e; log.TryGetValue(a.Id, out e); return new { a, e, s = Decayed(e, nowUtc) }; })
                .Where(x => x.e != null && x.e.Count > 0 && x.s > 0)
                .OrderByDescending(x => x.s).ThenByDescending(x => x.e.Count).ThenByDescending(x => When(x.e))
                .Take(max).Select(x => x.a).ToList();
        }

        /* ---- self-test ---- */

        public static void SelfTest(Action<bool, string> check, string root)
        {
            var savedState = Store.Current;
            Func<Group, List<AppEntry>, List<AppEntry>> oldRecent, oldFrequent;
            GroupMembers.Resolvers.TryGetValue("recent", out oldRecent);
            GroupMembers.Resolvers.TryGetValue("frequent", out oldFrequent);
            try
            {
                var a = new AppEntry { Id = "u-notepad", Name = "Notepad" };
                var b = new AppEntry { Id = "u-paint", Name = "Paint" };
                var c = new AppEntry { Id = "u-calc", Name = "Calculator" };
                var h = new AppEntry { Id = "u-hidden", Name = "Hidden one", Hidden = true };
                var st = new State();
                st.Apps.AddRange(new[] { a, b, c, h });
                st.Settings.TrackUsage = true;
                Store.Current = st;
                Unload();
                Clear();
                var visible = st.Apps.Where(x => !x.Hidden).ToList();
                var t0 = new DateTime(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc);
                Func<int, double, DateTime, UsageEntry> entry = (count, score, at) => new UsageEntry { Count = count, Score = score, LastUtc = at.ToString("o", CultureInfo.InvariantCulture) };

                for (int i = 0; i < 10; i++) Record(a, t0);                 // heavy, long ago
                Record(b, t0.AddDays(58)); Record(b, t0.AddDays(58));        // light, lately
                Record(c, t0.AddDays(59));                                   // lightest, latest
                Record(h, t0.AddDays(59.5));                                 // hidden: noted, never shown
                var l = Snapshot();
                check(l["u-notepad"].Count == 10 && Math.Abs(l["u-notepad"].Score - 10) < 1e-9 && l["u-paint"].Count == 2 && Math.Abs(l["u-paint"].Score - 2) < 1e-9,
                    "usage: each launch adds one to the count and the score");
                var now = t0.AddDays(60);
                check(Recent(visible, l).Select(x => x.Id).SequenceEqual(new[] { "u-calc", "u-paint", "u-notepad" }), "usage: Recent lists the latest launch first and leaves hidden apps out");
                check(Recent(visible, l, 2).Count == 2, "usage: Recent stops at its maximum");
                check(Frequent(visible, l, now).Select(x => x.Id).SequenceEqual(new[] { "u-paint", "u-calc", "u-notepad" }),
                    "usage: after 60 days an app opened 10 times long ago falls below ones opened lately (frecency decay)");
                var fresh = new Dictionary<string, UsageEntry> { { "u-notepad", entry(10, 10, t0) }, { "u-paint", entry(2, 2, t0.AddDays(-1)) } };
                check(Frequent(visible, fresh, t0.AddDays(1)).Select(x => x.Id).SequenceEqual(new[] { "u-notepad", "u-paint" }), "usage: while launches are fresh the heavier app comes first");
                var tie = new Dictionary<string, UsageEntry> { { "u-notepad", entry(3, 2, t0) }, { "u-paint", entry(5, 2, t0) } };
                check(Frequent(visible, tie, t0).First().Id == "u-paint", "usage: Frequent breaks a tie on score by the count");

                var before = Snapshot()["u-calc"].Score;
                Record(c, t0.AddDays(59 + 14));
                check(Math.Abs(Snapshot()["u-calc"].Score - (before * 0.5 + 1)) < 1e-9, "usage: a score halves over 14 days before the next launch is added");

                int n = Snapshot().Count;
                Record(new AppEntry { Id = "u-removed", Name = "Gone" }, now);
                Record(new AppEntry { Id = "", Name = "Start menu item" }, now);
                Record(null, now);
                check(Snapshot().Count == n, "usage: launches of apps not in the panel (removed, or made up by the launcher) are not noted");

                st.Settings.TrackUsage = false;
                Record(a, now);
                check(Snapshot()["u-notepad"].Count == 10, "usage: nothing is noted while Remember what I open is off");
                st.Settings.TrackUsage = true;

                var stale = new Dictionary<string, UsageEntry> { { "u-gone", entry(50, 50, now) } };
                check(Recent(visible, stale).Count == 0 && Frequent(visible, stale, now).Count == 0, "usage: entries for apps no longer in the panel are ignored");

                // round trip, with an entry for a removed app pruned on the way
                lock (gate) { Loaded()["u-gone"] = entry(4, 4, now); dirty = true; }
                var want = Snapshot();
                Flush();
                check(File.Exists(Path.Combine(Paths.DataDir, "usage.json")), "usage: usage.json is written in the data folder");
                Unload();
                var back = Snapshot();
                check(!back.ContainsKey("u-gone") && back.Count == want.Count - 1 && want.Where(p => p.Key != "u-gone").All(p => back.ContainsKey(p.Key) && back[p.Key].Count == p.Value.Count && Math.Abs(back[p.Key].Score - p.Value.Score) < 1e-9 && back[p.Key].LastUtc == p.Value.LastUtc),
                    "usage: usage.json reads back the same, without entries for removed apps");

                // the smart groups
                GroupMembers.Resolvers.Remove("recent");
                var recent = new Group { Id = "g-recent", Name = "Recent", Kind = "recent" };
                check(GroupMembers.For(recent, visible).Count == 0, "usage: a Recent group is empty before its resolver is registered");
                RegisterResolvers();
                check(GroupMembers.For(recent, visible).Select(x => x.Id).SequenceEqual(new[] { "u-calc", "u-paint", "u-notepad" }), "usage: a Recent group shows its members through GroupMembers once registered");
                check(GroupMembers.For(new Group { Id = "g-freq", Name = "Frequent", Kind = "frequent" }, visible).Count == 3, "usage: a Frequent group shows its members too");
                bool raised = false; Action onChange = () => raised = true;
                GroupMembers.Changed += onChange;
                Record(b, DateTime.UtcNow);
                GroupMembers.Changed -= onChange;
                check(raised && GroupMembers.For(recent, visible).First().Id == "u-paint", "usage: a launch tells the panel, and the Recent group follows it");
                st.Settings.TrackUsage = false;
                check(GroupMembers.For(recent, visible).Count == 0 && GroupMembers.For(new Group { Id = "g-freq", Name = "Frequent", Kind = "frequent" }, visible).Count == 0 && Snapshot().Count > 0,
                    "usage: with Remember what I open off, Recent and Frequent show nothing (the history is kept until cleared)");
                st.Settings.TrackUsage = true;

                Clear();
                check(Snapshot().Count == 0 && !File.Exists(Path.Combine(Paths.DataDir, "usage.json")), "usage: Clear history forgets everything and removes the file");
            }
            finally
            {
                Store.Current = savedState;
                Unload();
                UnregisterResolvers();
                if (oldRecent != null) GroupMembers.Resolvers["recent"] = oldRecent; else GroupMembers.Resolvers.Remove("recent");
                if (oldFrequent != null) GroupMembers.Resolvers["frequent"] = oldFrequent; else GroupMembers.Resolvers.Remove("frequent");
            }
        }
    }
}

// Slate: the named places where features plug into the panel, the menus and Settings, and the list of features
// that start and stop with Slate. Each feature lives in its own file and only adds itself here from its Init.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Slate
{
    public static class Ext
    {
        /* Context menus are filled when they open, never when a row is drawn (rows are redrawn every few seconds).
           Each handler adds its items to the menu as it stands at that moment; the menu is rebuilt from scratch on
           every opening, so nothing needs removing. Handlers run on the UI thread and should take a few ms at most. */

        // An app's menu, in the panel or in a group's pop-out. The list is that app's open windows now, or null when it is not running.
        // The items land after Open / Switch to it, before the group moves.
        public static readonly List<Action<ContextMenu, AppEntry, List<OpenWindow>>> AppMenu = new List<Action<ContextMenu, AppEntry, List<OpenWindow>>>();
        // A window's menu (a tile in the Open pop-out). The items land after Minimise, before Close window.
        public static readonly List<Action<ContextMenu, OpenWindow>> WindowMenu = new List<Action<ContextMenu, OpenWindow>>();
        // Each tile of the Open pop-out, once it is wired (for hover behaviour). Called when the tile is built.
        public static readonly List<Action<Button, OpenWindow>> WindowCell = new List<Action<Button, OpenWindow>>();
        // A group's menu; the list is the members it shows right now. The items land before "Rename or edit in Settings".
        public static readonly List<Action<ContextMenu, Group, List<AppEntry>>> GroupMenu = new List<Action<ContextMenu, Group, List<AppEntry>>>();
        // Extra entries for Settings > Apps > "More ways to add" (after "Add a folder"). Called each time the menu opens; null = nothing.
        public static readonly List<Func<Window, MenuItem>> AddMenu = new List<Func<Window, MenuItem>>();
        // The tray icon's menu, each time it opens. Insert ToolStripItems with Tag = "ext": those are taken out again before the next opening.
        public static readonly List<Action<System.Windows.Forms.ContextMenuStrip>> TrayMenu = new List<Action<System.Windows.Forms.ContextMenuStrip>>();
        // After any settings change has been applied and saved (also after the saved list comes back from protected mode).
        public static readonly List<Action<Settings>> SettingsChanged = new List<Action<Settings>>();
        // A click on the clock (the status row or the header). The anchor is the element that was clicked.
        public static Action<FrameworkElement> ClockClick = anchor => Keys.NotificationsAndCalendar();

        public class SettingsRow { public string Page; public int Order; public Func<SettingsWindow, UIElement> Build; }
        public static readonly List<SettingsRow> SettingsRows = new List<SettingsRow>();

        // page: "prefs" | "keys" | "about". On Preferences, Order below 100 places the row straight after "Screen edge";
        // 100 and above go after the built-in rows. Elsewhere rows follow the built-in ones. Ties keep the order added.
        public static void AddSettingsRow(string page, int order, Func<SettingsWindow, UIElement> build)
        {
            SettingsRows.Add(new SettingsRow { Page = page, Order = order, Build = build });
        }

        // The rows for one page (optionally one band of Order), built for this window. A row that fails is left out and logged.
        public static List<UIElement> BuildRows(SettingsWindow w, string page, int fromOrder = int.MinValue, int toOrder = int.MaxValue)
        {
            var list = new List<UIElement>();
            foreach (var r in SettingsRows.Where(r => r.Page == page && r.Order >= fromOrder && r.Order < toOrder).Select((r, i) => new { r, i }).OrderBy(x => x.r.Order).ThenBy(x => x.i).Select(x => x.r))
            {
                try { var e = r.Build(w); if (e != null) list.Add(e); }
                catch (Exception ex) { Log.Write("settings row on " + page + " failed: " + ex.Message); }
            }
            return list;
        }

        // Runs one handler, so one feature's fault never stops the others or the menu itself.
        public static void Safely(string what, Action run)
        {
            try { run(); } catch (Exception ex) { Log.Write(what + " failed: " + ex.Message); }
        }

        public static void RunSettingsChanged(Settings s)
        {
            foreach (var h in SettingsChanged.ToList()) Safely("settings handler", () => h(s));
        }

        // The tray menu as it opens: last time's extra items out, then every handler in turn.
        public static void ExtendTray(System.Windows.Forms.ContextMenuStrip menu)
        {
            for (int i = menu.Items.Count - 1; i >= 0; i--) if (menu.Items[i].Tag as string == "ext") menu.Items.RemoveAt(i);
            foreach (var h in TrayMenu.ToList()) Safely("tray menu handler", () => h(menu));
        }
    }

    // Which apps a group shows. Ordinary groups hold the apps whose GroupId names them. Smart groups (Group.Kind not
    // empty, such as "recent" or "frequent") have their members worked out by a resolver and never stored.
    public static class GroupMembers
    {
        // kind -> members, chosen from the visible apps (in their panel order).
        public static readonly Dictionary<string, Func<Group, List<AppEntry>, List<AppEntry>>> Resolvers = new Dictionary<string, Func<Group, List<AppEntry>, List<AppEntry>>>();

        // Raised when smart group members may have changed without the saved list changing (a launch was recorded).
        public static event Action Changed;
        public static void RaiseChanged() { var h = Changed; if (h != null) h(); }

        public static bool IsSmart(Group g) { return g != null && !string.IsNullOrEmpty(g.Kind); }

        public static List<AppEntry> For(Group g, List<AppEntry> visible)
        {
            if (g == null || visible == null) return new List<AppEntry>();
            if (!IsSmart(g)) return visible.Where(a => a.GroupId == g.Id).ToList();
            Func<Group, List<AppEntry>, List<AppEntry>> resolve;
            if (!Resolvers.TryGetValue(g.Kind, out resolve)) return new List<AppEntry>();
            try { return (resolve(g, visible) ?? new List<AppEntry>()).Where(a => a != null).Distinct().ToList(); }
            catch (Exception ex) { Log.Write("smart group " + g.Kind + " failed: " + ex.Message); return new List<AppEntry>(); }
        }
    }

    // Every feature file, started after the panel and the tray icon exist and stopped before the taskbar is handed back.
    public static class Features
    {
        static bool started;

        public static void Init()
        {
            if (started) return;
            started = true;
            Ext.Safely("GroupPresets.Init", GroupPresets.Init);
            Ext.Safely("Usage.Init", Usage.Init);
            Ext.Safely("GroupLaunch.Init", GroupLaunch.Init);
            Ext.Safely("Drops.Init", Drops.Init);
            Ext.Safely("IconPacks.Init", IconPacks.Init);
            Ext.Safely("Screens.Init", Screens.Init);
            Ext.Safely("CalendarFlyout.Init", CalendarFlyout.Init);
            Ext.Safely("Media.Init", Media.Init);
            Ext.Safely("WindowActions.Init", WindowActions.Init);
            Ext.Safely("RecentDocs.Init", RecentDocs.Init);
            Ext.Safely("TrayHost.Init", TrayHost.Init);
            Ext.Safely("Launcher.Init", Launcher.Init);
            Ext.Safely("KeyboardHook.Init", KeyboardHook.Init);
            Ext.Safely("Updates.Init", Updates.Init);
            // The panel was first drawn before any of this: Recent and Frequent had no resolver yet and icon packs were not loaded.
            // Nothing else is sure to redraw it soon (with no panel app running, the window poll never does), so redraw it now.
            var sb = SlateApp.Sidebar;
            if (sb != null) Ext.Safely("first redraw", sb.Refresh);
        }

        public static void Shutdown()
        {
            if (!started) return;
            started = false;
            Ext.Safely("Updates.Shutdown", Updates.Shutdown);
            Ext.Safely("KeyboardHook.Shutdown", KeyboardHook.Shutdown);
            Ext.Safely("Launcher.Shutdown", Launcher.Shutdown);
            Ext.Safely("TrayHost.Shutdown", TrayHost.Shutdown);
            Ext.Safely("RecentDocs.Shutdown", RecentDocs.Shutdown);
            Ext.Safely("WindowActions.Shutdown", WindowActions.Shutdown);
            Ext.Safely("Media.Shutdown", Media.Shutdown);
            Ext.Safely("CalendarFlyout.Shutdown", CalendarFlyout.Shutdown);
            Ext.Safely("Screens.Shutdown", Screens.Shutdown);
            Ext.Safely("IconPacks.Shutdown", IconPacks.Shutdown);
            Ext.Safely("Drops.Shutdown", Drops.Shutdown);
            Ext.Safely("GroupLaunch.Shutdown", GroupLaunch.Shutdown);
            Ext.Safely("Usage.Shutdown", Usage.Shutdown);
            Ext.Safely("GroupPresets.Shutdown", GroupPresets.Shutdown);
        }

        // Each feature's own pure checks, run by --selftest after the core ones.
        public static void SelfTest(Action<bool, string> check, string root)
        {
            foreach (var t in new Action<Action<bool, string>, string>[] { GroupPresets.SelfTest, Usage.SelfTest, GroupLaunch.SelfTest, Drops.SelfTest, IconPacks.SelfTest, Screens.SelfTest, CalendarFlyout.SelfTest, Media.SelfTest, WindowActions.SelfTest, RecentDocs.SelfTest, TrayHost.SelfTest, Launcher.SelfTest, KeyboardHook.SelfTest, Updates.SelfTest })
            {
                try { t(check, root); }
                catch (Exception ex) { check(false, t.Method.DeclaringType.Name + " self-test crashed: " + ex.Message); }
            }
        }
    }
}

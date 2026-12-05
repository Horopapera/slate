// Slate: ready-made groups to start from (feature B). Available and Create are pure (no UI, so the self-test can run
// them); Items is the thin menu wrapper over them and is checked by hand. Nothing here runs in the background.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;

namespace Slate
{
    public class Preset
    {
        public string Name = "", Kind = ""; // Kind: "" ordinary, "recent" or "frequent" (smart)
        public string[] Icons = new string[0]; // candidate group icon names, first one that exists wins
    }

    public static class GroupPresets
    {
        static Preset P(string name, string kind, params string[] icons) { return new Preset { Name = name, Kind = kind, Icons = icons }; }

        public static readonly List<Preset> All = new List<Preset>
        {
            P("Favourites", "", "star"), P("Productivity", "", "bolt"), P("Work", "", "work", "bolt"), P("Games", "", "games", "cube"),
            P("Media", "", "media", "star"), P("Tools", "", "tools", "grid"), P("Web", "", "web", "grid"), P("Social", "", "social", "star"),
            P("Creative", "", "creative", "star"), P("Misc", "", "misc", "cube"),
            P("Recent", "recent", "recent", "grid"), P("Frequent", "frequent", "frequent", "bolt"),
        };

        static int serial;
        // Ticks alone can repeat when two groups are made within one clock tick, so a counter is mixed in.
        public static string NewId() { return "g" + DateTime.UtcNow.Ticks.ToString("x") + (++serial).ToString("x"); }

        // The first icon name that exists in this build or in an icon pack, so packs named games, media and so on win
        // automatically; "" lets the group's icon be guessed from its name.
        public static string IconFor(Preset p)
        {
            if (p == null || p.Icons == null) return "";
            foreach (var n in p.Icons) if (GroupIcons.Sheet(n) != null) return n;
            return "";
        }

        // The presets that can be offered now, in order: smart ones only when their resolver exists and ordinaryOnly is
        // false, and none whose name a group already has.
        public static List<Preset> Available(IEnumerable<Group> groups, bool ordinaryOnly)
        {
            var have = new HashSet<string>((groups ?? new Group[0]).Where(g => g != null && g.Name != null).Select(g => g.Name.Trim()), StringComparer.OrdinalIgnoreCase);
            return All.Where(p => (string.IsNullOrEmpty(p.Kind) || (!ordinaryOnly && GroupMembers.Resolvers.ContainsKey(p.Kind))) && !have.Contains(p.Name)).ToList();
        }

        // Makes the group, puts it at the top or the bottom of the list, and saves.
        public static Group Create(Preset p, bool atTop)
        {
            var g = new Group
            {
                Id = NewId(), Name = p != null && !string.IsNullOrWhiteSpace(p.Name) ? p.Name : "New group",
                Kind = p != null ? p.Kind ?? "" : "", Icon = p == null ? "" : IconFor(p), Collapsed = true,
            };
            if (atTop) Store.Current.Groups.Insert(0, g); else Store.Current.Groups.Add(g);
            Store.Commit();
            return g;
        }

        // The menu entries: one per available preset, a separator, then "Custom name". created(group, custom) runs after
        // the group is saved. ordinaryOnly leaves out smart groups (used where an app is about to move into the new group).
        public static List<MenuItem> Items(bool atTop, Action<Group, bool> created, bool ordinaryOnly = false)
        {
            var items = new List<MenuItem>();
            foreach (var p in Available(Store.Current.Groups, ordinaryOnly))
            {
                var preset = p;
                items.Add(Ui.MenuItem(Glyph.Tag, preset.Name, () =>
                {
                    var g = Create(preset, atTop);
                    if (created != null) created(g, false);
                }));
            }
            // a MenuItem cannot be a Separator, so the line is a MenuItem-typed holder: callers add Items to a menu as is
            items.Add(new SeparatorItem());
            items.Add(Ui.MenuItem(Glyph.Add, "Custom name", () =>
            {
                var g = Create(null, atTop);
                if (created != null) created(g, true);
            }));
            return items;
        }

        // Callers hold a List<MenuItem>, so the divider is a disabled, empty-looking MenuItem with a hairline in it.
        sealed class SeparatorItem : MenuItem
        {
            public SeparatorItem()
            {
                IsEnabled = false; IsHitTestVisible = false; Focusable = false; Padding = new System.Windows.Thickness(0);
                Header = new Border { Height = 1, Margin = new System.Windows.Thickness(10, 3, 10, 3), Background = Ui.Brush("Line"), HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch };
            }
        }

        public static void Init() { }
        public static void Shutdown() { }

        public static void SelfTest(Action<bool, string> check, string root)
        {
            check(All.Count == 12 && All.All(p => !string.IsNullOrWhiteSpace(p.Name) && p.Icons != null && p.Icons.Length > 0), "presets: every preset has a name and at least one icon name");
            check(IconFor(All.First(p => p.Name == "Favourites")) == "star", "presets: Favourites uses the star icon");

            var saved = Store.Current;
            var hadRecent = GroupMembers.Resolvers.ContainsKey("recent");
            var hadFrequent = GroupMembers.Resolvers.ContainsKey("frequent");
            Func<Group, List<AppEntry>, List<AppEntry>> r1 = null, r2 = null;
            if (hadRecent) r1 = GroupMembers.Resolvers["recent"];
            if (hadFrequent) r2 = GroupMembers.Resolvers["frequent"];
            try
            {
                Store.Current = new State();
                Store.Current.Settings.SeededFavourites = true; // otherwise Normalise adds a Favourites group and the counts shift
                Store.Normalise();
                GroupMembers.Resolvers.Remove("recent"); GroupMembers.Resolvers.Remove("frequent");
                var none = Available(Store.Current.Groups, false);
                check(none.All(p => p.Kind == "") && none.Count == 10, "presets: Recent and Frequent are hidden while no resolver is registered");
                GroupMembers.Resolvers["recent"] = (g, v) => v; GroupMembers.Resolvers["frequent"] = (g, v) => v;
                var withSmart = Available(Store.Current.Groups, false);
                check(withSmart.Count == 12 && withSmart.Any(p => p.Kind == "recent") && withSmart.Any(p => p.Kind == "frequent"), "presets: Recent and Frequent show once their resolvers exist");
                var ord = Available(Store.Current.Groups, true);
                check(ord.Count == 10 && ord.All(p => p.Kind == ""), "presets: ordinaryOnly never offers a smart preset, even with resolvers");
                var names = Store.Current.Groups.Select(g => g.Name).ToList();
                Store.Current.Groups.Add(new Group { Id = "dup", Name = "games" });
                check(!Available(Store.Current.Groups, false).Any(p => p.Name == "Games") && Available(Store.Current.Groups, false).Any(p => p.Name == "Media"), "presets: a name an existing group already has is skipped (any case)");
                Store.Current.Groups.RemoveAll(g => g.Id == "dup");

                var games = All.First(p => p.Name == "Games");
                var first = Create(games, true);
                check(Store.Current.Groups[0] == first && first.Name == "Games" && first.Icon != null && first.Kind == "" && first.Collapsed, "presets: Create(Games, true) puts the group first, named Games, with an icon value");
                var last = Create(All.First(p => p.Name == "Recent"), false);
                check(Store.Current.Groups.Last() == last && last.Kind == "recent", "presets: Create(Recent, false) appends a smart group");
                var custom = Create(null, false);
                check(custom.Name == "New group" && custom.Kind == "" && custom.Icon == "" && !string.IsNullOrEmpty(custom.Id), "presets: Create(null) makes an ordinary New group");
                check(new[] { first.Id, last.Id, custom.Id }.Distinct().Count() == 3, "presets: ids are made fresh");
            }
            finally
            {
                GroupMembers.Resolvers.Remove("recent"); GroupMembers.Resolvers.Remove("frequent");
                if (hadRecent) GroupMembers.Resolvers["recent"] = r1;
                if (hadFrequent) GroupMembers.Resolvers["frequent"] = r2;
                Store.Current = saved;
            }
        }
    }
}

// Slate: ready-made groups to start from (feature B). STUB from the foundation: the add-and-presets unit replaces this
// whole file. Until then the only choice is a group called "New group", as in 0.3.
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
        public static readonly List<Preset> All = new List<Preset>();

        public static string NewId() { return "g" + DateTime.UtcNow.Ticks.ToString("x"); }

        public static string IconFor(Preset p) { return ""; }

        // The presets that can be offered now: smart ones only when their resolver exists and ordinaryOnly is false,
        // and none whose name a group already has.
        public static List<Preset> Available(IEnumerable<Group> groups, bool ordinaryOnly) { return new List<Preset>(); }

        // Makes the group, puts it at the top or the bottom of the list, and saves.
        public static Group Create(Preset p, bool atTop)
        {
            var g = new Group { Id = NewId(), Name = p != null && !string.IsNullOrWhiteSpace(p.Name) ? p.Name : "New group", Kind = p != null ? p.Kind ?? "" : "" };
            if (atTop) Store.Current.Groups.Insert(0, g); else Store.Current.Groups.Add(g);
            Store.Commit();
            return g;
        }

        // The menu entries: one per available preset, then "Custom name". created(group, custom) runs after the group is saved.
        // ordinaryOnly leaves out smart groups (used where an app is about to be moved into the new group).
        public static List<MenuItem> Items(bool atTop, Action<Group, bool> created, bool ordinaryOnly = false)
        {
            var custom = Ui.MenuItem(Glyph.Add, "Custom name", () =>
            {
                var g = Create(null, atTop);
                if (created != null) created(g, true);
            });
            return new List<MenuItem> { custom };
        }

        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}

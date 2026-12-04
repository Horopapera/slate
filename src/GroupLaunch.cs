// Slate: open a whole group, and put its windows back where they were (feature 6). STUB from the foundation: the
// smart-groups-and-group-launch unit replaces this whole file. Until then groups have no extra menu entries.
using System;
using System.Collections.Generic;

namespace Slate
{
    public static class GroupLaunch
    {
        // Pairs saved spots with windows now open: per app, spots in Index order with that app's windows in order, skipping placed ones.
        public static List<KeyValuePair<WindowSpot, IntPtr>> Match(IList<WindowSpot> spots, IList<KeyValuePair<string, IntPtr>> windowsByApp, ISet<IntPtr> alreadyPlaced)
        {
            return new List<KeyValuePair<WindowSpot, IntPtr>>();
        }
        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}

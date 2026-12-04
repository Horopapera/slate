// Slate: remembering launches for the Recent and Frequent groups (feature 5). STUB from the foundation: the
// smart-groups-and-group-launch unit replaces this whole file. Until then nothing is recorded.
using System;
using System.Collections.Generic;

namespace Slate
{
    public class UsageEntry
    {
        public int Count;
        public string LastUtc = "";
        public double Score;
    }

    public static class Usage
    {
        public static void Record(AppEntry a) { }
        public static List<AppEntry> Recent(IEnumerable<AppEntry> visible, IDictionary<string, UsageEntry> log, int max = 8) { return new List<AppEntry>(); }
        public static List<AppEntry> Frequent(IEnumerable<AppEntry> visible, IDictionary<string, UsageEntry> log, DateTime nowUtc, int max = 8) { return new List<AppEntry>(); }
        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}

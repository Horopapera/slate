// Slate: type to launch (feature 1). STUB from the foundation: the keyboard-launch unit replaces this whole file.
// Until then the launcher shortcut simply opens the panel with search ready.
using System;
using System.Collections.Generic;

namespace Slate
{
    public class LaunchItem
    {
        public string Name = "", Source = "", Key = ""; // Source: slate | start | window
        public int Order;
    }

    public static class Launcher
    {
        public static void Init() { }
        public static void Shutdown() { }
        public static void Summon() { var s = SlateApp.Sidebar; if (s != null) s.ToggleFromHotkey(); }
        public static List<LaunchItem> Rank(string term, IEnumerable<LaunchItem> items, int max) { return new List<LaunchItem>(); }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}

// Slate: window actions and live previews in the Open list (feature 8). STUB from the foundation: the
// window-actions-and-recent-files unit replaces this whole file. Until then window menus keep their 0.3 entries.
using System;

namespace Slate
{
    public static class WindowActions
    {
        // Moves a window to another display, keeping its relative place (and keeping it maximised if it was).
        public static void MoveToMonitor(IntPtr hwnd, MonitorInfo target) { }
        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}

// Slate: media controls in the panel (feature 7). STUB from the foundation: the media-and-calendar unit replaces this
// whole file. Until then SidebarWindow.MediaSlot stays empty.
using System;

namespace Slate
{
    public static class Media
    {
        // "Title, Artist" for the media row: either may be empty, trimmed, at most 80 characters.
        public static string Caption(string title, string artist) { return ""; }
        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}

// Slate: recent files on an app's menu (feature 10). STUB from the foundation: the window-actions-and-recent-files
// unit replaces this whole file. Until then app menus have no Recent entry.
using System;

namespace Slate
{
    public static class RecentDocs
    {
        // The jump list file name hash Windows uses for an AppUserModelID (reflected CRC-64, upper-cased UTF-16LE).
        public static ulong Crc64(string appId) { return 0; }
        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}

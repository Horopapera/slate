// Slate: dropping files, folders and web links onto the panel (feature 4). STUB from the foundation: the
// add-and-presets unit replaces this whole file. Until then the panel accepts nothing and Settings keeps its own
// file drop. Written with System.Windows.IDataObject in full: WinForms and COM have types of the same name.
using System;

namespace Slate
{
    public static class Drops
    {
        public static bool CanAccept(System.Windows.IDataObject d) { return false; }
        // How many new apps were added; groupId is where they go (a smart or unknown group means Apps).
        public static int Accept(System.Windows.IDataObject d, string groupId) { return 0; }
        public static string ParseUrl(string text) { return null; }
        public static string LinkName(string url, string title) { return ""; }
        public static int AddLink(string url, string title, string groupId) { return 0; }
        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}

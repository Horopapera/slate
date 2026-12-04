// Slate: extra animated group icons from PNG sheets the user adds (feature 13). STUB from the foundation: the
// icons-and-monitors unit replaces this whole file. Until then only the built-in icons exist.
using System;
using System.IO;

namespace Slate
{
    public static class IconPacks
    {
        // <DataDir>\group-icons (not Paths.Icons, which is the app icon cache). The real version creates it on demand.
        public static string Folder { get { return Path.Combine(Paths.DataDir, "group-icons"); } }
        public static void Reload() { }
        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}

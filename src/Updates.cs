// Slate: the daily update check (feature 3). STUB from the foundation: the update-check unit replaces this whole file.
// Until then nothing is ever requested.
using System;

namespace Slate
{
    public class ReleaseInfo
    {
        public string Tag = "", Version = "", PageUrl = "", AssetUrl = "", Digest = "";
    }

    public static class Updates
    {
        public static ReleaseInfo Available { get; private set; }
        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}

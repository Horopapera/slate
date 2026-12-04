// Slate: other apps' tray icons in the panel (feature 2, experimental). STUB from the foundation: the tray-host unit
// replaces this whole file. Until then nothing is hosted and Active stays false.
// Shutdown must be safe to call from any thread and more than once: Slate also calls it from its last-chance crash
// handler, before the taskbar is handed back.
using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace Slate
{
    public class TrayIcon
    {
        public IntPtr Owner;            // the app's window that receives the icon's mouse messages
        public uint Id;
        public Guid Guid;
        public uint CallbackMessage;
        public uint Version;
        public string Tip = "";
        public ImageSource Image;
        public bool Hidden;
    }

    public static class TrayHost
    {
        public static bool Active { get; private set; }
        public static readonly List<TrayIcon> Icons = new List<TrayIcon>();
        public static event Action Changed;
        public static void Apply(bool on) { }
        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { var unused = Changed; }
    }
}

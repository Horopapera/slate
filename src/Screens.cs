// Slate: which display the panel lives on (feature 14). STUB from the foundation: the icons-and-monitors unit replaces
// this whole file. Until then the panel stays on the main display, exactly as in 0.3.
// WorkArea and Bounds are read from the panel's constructor onwards, so they must work before Init.
using System;
using System.Windows;

namespace Slate
{
    public static class Screens
    {
        // Where the panel, its pop-outs and the widget may sit, in WPF units.
        public static Rect WorkArea { get { return SystemParameters.WorkArea; } }
        // The whole of that display in WPF units (the glass picture fallback is laid over it).
        public static Rect Bounds { get { return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight); } }
        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}

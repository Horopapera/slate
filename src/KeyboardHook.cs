// Slate: Alt+Tab replacement through a low-level keyboard hook (part of A). STUB from the foundation: the
// keyboard-launch unit replaces this whole file. Until then nothing is hooked and Active stays false.
using System;

namespace Slate
{
    public class AltTabStep
    {
        public bool Swallow;            // keep the key from the app in front
        public int Step;                // 0, 1 or -1
        public bool Summon;             // bring the switcher up
        public bool InjectBeforeAltUp;  // send a harmless key first, so the app in front does not open its menu bar
    }

    public class AltTabMachine
    {
        public AltTabStep Feed(uint vk, bool up, bool altDown, bool injected, bool shiftDown) { return new AltTabStep(); }
    }

    public static class KeyboardHook
    {
        public static bool Active { get; private set; }
        public static void Apply(bool on) { }
        public static void Init() { }
        public static void Shutdown() { }
        public static void SelfTest(Action<bool, string> check, string root) { }
    }
}

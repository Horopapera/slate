// Slate: Alt+Tab replacement through a low-level keyboard hook (part of A). Opt-in (Settings.AltTabReplace, off by default).
// RegisterHotKey cannot take Alt+Tab, so a WH_KEYBOARD_LL hook watches the keyboard on its own thread with its own message
// loop. The callback only feeds a small pure state machine and posts any UI work to Slate's UI thread, because Windows
// silently removes a hook that takes longer than about a second to answer. For the same reason it is put in again every
// 60 s. Only Tab is ever swallowed: Alt itself always passes, and Ctrl+Alt+Del cannot be hooked at all.
// Not covered, by design of Windows: an app running as administrator in front, and the sign-in, lock and UAC screens.
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace Slate
{
    public class AltTabStep
    {
        public bool Swallow;            // keep the key from the app in front
        public int Step;                // 0, 1 or -1
        public bool Summon;             // bring the switcher up
        public bool InjectBeforeAltUp;  // send a harmless key first, so the app in front does not open its menu bar
    }

    // Pure: what to do with each key. "Engaged" means Slate's switcher took this Alt+Tab, from the first Tab until Alt goes up.
    public class AltTabMachine
    {
        public bool Engaged { get; private set; }

        public AltTabStep Feed(uint vk, bool up, bool altDown, bool injected, bool shiftDown) { return Feed(vk, up, altDown, injected, shiftDown, false); }

        // ctrlDown: Ctrl+Alt+Tab is Windows' "sticky" Alt+Tab and is left to Windows.
        public AltTabStep Feed(uint vk, bool up, bool altDown, bool injected, bool shiftDown, bool ctrlDown)
        {
            var r = new AltTabStep();
            if (injected) return r; // our own 0xE8, and anything other software types, passes untouched
            if (vk == 0x09)
            {
                if (!up)
                {
                    if (!altDown) { Engaged = false; return r; } // Alt went up without us seeing it: start afresh, Tab passes
                    if (!Engaged && ctrlDown) return r;
                    r.Swallow = true;
                    if (!Engaged) { Engaged = true; r.Summon = true; }
                    else r.Step = shiftDown ? -1 : 1;
                    return r;
                }
                r.Swallow = Engaged; // the Tab up that belongs to a swallowed Tab down
                return r;
            }
            if ((vk == 0x12 || vk == 0xA4 || vk == 0xA5) && up && Engaged)
            {
                Engaged = false;
                r.InjectBeforeAltUp = true; // Alt itself is never swallowed
            }
            return r;
        }

        public void Reset() { Engaged = false; }
    }

    public static class KeyboardHook
    {
        delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)] struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public UIntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public UIntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public UIntPtr extra; }
        // INPUT is a union over mouse, keyboard and hardware input; the mouse part is the largest, so it sets the size (40 bytes on x64).
        [StructLayout(LayoutKind.Explicit)] struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; [FieldOffset(8)] public MOUSEINPUT mi; }
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc proc, IntPtr hMod, uint threadId);
        [DllImport("user32.dll", SetLastError = true)] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern int GetMessageW(out MSG msg, IntPtr hwnd, uint min, uint max);
        [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint threadId, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool PeekMessageW(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);
        [DllImport("user32.dll")] static extern UIntPtr SetTimer(IntPtr hwnd, UIntPtr id, uint ms, IntPtr proc);
        [DllImport("user32.dll")] static extern bool KillTimer(IntPtr hwnd, UIntPtr id);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);

        const int WH_KEYBOARD_LL = 13;
        const uint WM_QUIT = 0x12, WM_TIMER = 0x113;
        const uint LLKHF_INJECTED = 0x10, LLKHF_ALTDOWN = 0x20, LLKHF_UP = 0x80;
        const ushort MaskKey = 0xE8; // unassigned: an app that sees it between Alt down and Alt up does not open its menu bar
        static readonly UIntPtr Marker = (UIntPtr)0x534C4154u; // "SLAT", on the keys Slate itself sends

        static readonly LowLevelKeyboardProc Proc = Callback; // a static field, so the delegate is never collected under the hook
        static readonly AltTabMachine machine = new AltTabMachine();
        static readonly object gate = new object();
        // One per start: a hook thread that Stop gave up on (it had not answered, or did not end in time) keeps its own
        // handle and flag, so it can neither leave a hook behind nor touch the hook of a thread started after it.
        class Run { public bool Cancelled; public uint ThreadId; public IntPtr Hook; public Thread Thread; }
        static Run run;
        static Dispatcher ui;

        public static bool Active { get; private set; }

        // Set by Settings while a new shortcut is being chosen: every key then passes untouched. Read on the hook thread.
        public static volatile bool Suspended;

        /* The hook swallows Tab and posts the work to the UI thread, so a UI thread that is held up (a tray host starting,
           a slow app being moved) would otherwise leave Alt+Tab doing nothing on the whole PC, and then replay the queued
           steps and releases late, switching windows long after the user let go. So: while a summon has waited longer than
           PendingMs, Tab is handed to Windows' own Alt+Tab, and everything queued until then is dropped (generation).
           Anything that runs later than LateMs after it was posted, with Alt already up, is dropped too. */
        const int PendingMs = 600, LateMs = 1500;
        static int summonAt;   // Environment.TickCount when the posted summon was sent, 0 when none is waiting
        static int generation; // bumped when the hook gives up on what it queued

        // Wrap-safe (TickCount turns over every 49.7 days).
        public static bool Older(int at, int now, int ms) { return unchecked(now - at) > ms; }

        // Never in test mode: the self-test and the snapshot run must not take the keyboard.
        public static void Init() { Apply(Store.Current.Settings.AltTabReplace); }
        public static void Shutdown() { Apply(false); }

        public static void Apply(bool on)
        {
            if (!on || Paths.TestMode) { Stop(); return; }
            if (run != null) return;
            ui = Application.Current != null ? Application.Current.Dispatcher : Dispatcher.CurrentDispatcher;
            bool ok = false;
            int error = 0;
            var ready = new ManualResetEvent(false);
            var r = new Run();
            var t = new Thread(() =>
            {
                MSG msg;
                PeekMessageW(out msg, IntPtr.Zero, 0, 0, 0); // makes this thread's message queue, so a stop posted early is not lost
                lock (gate) r.ThreadId = GetCurrentThreadId(); // after this, Stop reaches the thread with WM_QUIT; before it, through Cancelled
                ok = Hook(r);
                if (!ok) error = Marshal.GetLastWin32Error();
                ready.Set();
                if (!ok) return;
                var timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, 60000, IntPtr.Zero);
                while (GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    // A hook that once took too long is gone without a word: put it in again now and then.
                    // If it cannot be put back, the page says so (Active false) and the next timer tick tries again.
                    if (msg.message == WM_TIMER)
                    {
                        Unhook(r); bool back = Hook(r);
                        lock (gate) { if (r.Cancelled) break; if (run != r || back == Active) continue; Active = back; }
                        Log.Write(back ? "Alt+Tab hook back" : "Alt+Tab hook could not be put back (error " + Marshal.GetLastWin32Error() + ")");
                    }
                }
                KillTimer(IntPtr.Zero, timer);
                Unhook(r);
            }) { IsBackground = true, Name = "Slate keyboard hook" };
            r.Thread = t;
            run = r;
            t.Start();
            // The Shortcuts page reads Active straight after the switch is flipped, so wait (briefly) for the answer.
            bool answered = ready.WaitOne(1000);
            if (!answered) Log.Write("Alt+Tab hook: no answer from its thread");
            if (answered && ok) { Active = true; Log.Write("Alt+Tab hook on"); return; }
            if (answered) Log.Write("Alt+Tab hook could not be installed (error " + error + "), Windows keeps Alt+Tab");
            Stop(); // a late thread sees Cancelled and never puts its hook in
        }

        static void Stop()
        {
            var r = run;
            if (r == null) { Active = false; return; }
            run = null; // from here the hook thread no longer reports into Active
            uint id;
            lock (gate) { r.Cancelled = true; id = r.ThreadId; } // flag first: a thread that has not reported yet will see it
            if (id != 0) PostThreadMessageW(id, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            if (!r.Thread.Join(1000)) Unhook(r); // the loop did not end in time: take its hook out from here
            Active = false;
            lock (gate) machine.Reset(); // forget any half-finished Alt+Tab
            Interlocked.Increment(ref generation); // and anything it still had queued
            Volatile.Write(ref summonAt, 0);
            Log.Write("Alt+Tab hook off");
        }

        // Never puts a hook in for a run that was stopped, so a thread Stop gave up on cannot take the keyboard later.
        static bool Hook(Run r)
        {
            lock (gate)
            {
                if (r.Cancelled) return false;
                if (r.Hook != IntPtr.Zero) return true;
                r.Hook = SetWindowsHookExW(WH_KEYBOARD_LL, Proc, GetModuleHandleW(null), 0);
                return r.Hook != IntPtr.Zero;
            }
        }

        static void Unhook(Run r)
        {
            lock (gate)
            {
                if (r.Hook == IntPtr.Zero) return;
                UnhookWindowsHookEx(r.Hook);
                r.Hook = IntPtr.Zero;
            }
        }

        static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        // Runs for every key on the PC: decide, post, return. Nothing slow here.
        static IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    var k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    if (Suspended) { lock (gate) machine.Reset(); return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam); }
                    if (k.vkCode == 0x09 && (k.flags & (LLKHF_UP | LLKHF_INJECTED)) == 0 && (k.flags & LLKHF_ALTDOWN) != 0)
                    {
                        int at = Volatile.Read(ref summonAt);
                        if (at != 0 && Older(at, Environment.TickCount, PendingMs))
                        {
                            // Slate has not answered the last Alt+Tab yet: this one is Windows'. What is queued is out of date.
                            lock (gate) machine.Reset();
                            Interlocked.Increment(ref generation);
                            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                        }
                    }
                    AltTabStep r;
                    lock (gate) r = machine.Feed(k.vkCode, (k.flags & LLKHF_UP) != 0, (k.flags & LLKHF_ALTDOWN) != 0, (k.flags & LLKHF_INJECTED) != 0, Down(0x10), Down(0x11));
                    if (r.Summon)
                    {
                        // The app in front saw Alt go down. A key now, while Alt is still held, keeps Alt's release from opening its menu bar.
                        SendMask();
                        int at = Environment.TickCount;
                        if (at == 0) at = 1; // 0 means "none waiting"
                        Volatile.Write(ref summonAt, at);
                        Post(SummonFromHook, () => Interlocked.CompareExchange(ref summonAt, 0, at)); // answered (or dropped): no longer waiting
                    }
                    if (r.Step != 0)
                    {
                        int by = r.Step;
                        // Normally the list is up. If it was closed meanwhile (Escape, a click), the next Tab brings it back.
                        Post(() => { var sw = SlateApp.Switcher; if (sw != null && sw.IsVisible) sw.Step(by); else SummonFromHook(); });
                    }
                    if (r.InjectBeforeAltUp)
                    {
                        SendMask();
                        Post(() => { var sw = SlateApp.Switcher; if (sw != null) sw.Release(); });
                    }
                    if (r.Swallow) return (IntPtr)1;
                }
                catch { } // a fault here must never cost the user their keyboard
            }
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        // "Alt+Tab" as the held shortcut: the switcher's hold logic sees Alt, so letting go switches. A quick tap switches too.
        static void SummonFromHook()
        {
            SlateApp.SummonSwitcher("Alt+Tab");
            var sw = SlateApp.Switcher;
            if (sw != null && sw.IsVisible) sw.QuickTapChooses = true;
        }

        static void SendMask()
        {
            var inputs = new INPUT[2];
            inputs[0].type = 1; inputs[0].ki = new KEYBDINPUT { wVk = MaskKey, dwExtraInfo = Marker };                // INPUT_KEYBOARD
            inputs[1].type = 1; inputs[1].ki = new KEYBDINPUT { wVk = MaskKey, dwFlags = 0x2, dwExtraInfo = Marker }; // KEYEVENTF_KEYUP
            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        // always runs first, even for an action that is dropped as out of date.
        static void Post(Action a, Action always = null)
        {
            var d = ui;
            if (d == null) return;
            int at = Environment.TickCount, gen = Volatile.Read(ref generation);
            d.BeginInvoke(new Action(() =>
            {
                if (always != null) always();
                if (gen != Volatile.Read(ref generation) || (Older(at, Environment.TickCount, LateMs) && !Down(0x12))) return;
                try { a(); } catch (Exception ex) { Log.Write("Alt+Tab: " + ex.Message); }
            }));
        }

        public static void SelfTest(Action<bool, string> check, string root)
        {
            var m = new AltTabMachine();
            // Feed(vk, up, altDown, injected, shiftDown)
            var a = m.Feed(0x12, false, true, false, false);
            check(!a.Swallow && !a.Summon && a.Step == 0 && !a.InjectBeforeAltUp, "Alt+Tab hook: Alt going down passes untouched");
            var t1 = m.Feed(0x09, false, true, false, false);
            check(t1.Swallow && t1.Summon && t1.Step == 0, "Alt+Tab hook: Alt held, Tab down brings the switcher up and is swallowed");
            var t1u = m.Feed(0x09, true, true, false, false);
            check(t1u.Swallow && !t1u.Summon && t1u.Step == 0, "Alt+Tab hook: its Tab up is swallowed too");
            var t2 = m.Feed(0x09, false, true, false, false);
            check(t2.Swallow && !t2.Summon && t2.Step == 1, "Alt+Tab hook: Tab again steps down");
            m.Feed(0x09, true, true, false, false);
            var t3 = m.Feed(0x09, false, true, false, true);
            check(t3.Swallow && t3.Step == -1, "Alt+Tab hook: Shift+Tab steps up");
            m.Feed(0x09, true, true, false, true);
            var inj = m.Feed(0x09, false, true, true, false);
            check(!inj.Swallow && inj.Step == 0 && !inj.Summon, "Alt+Tab hook: an injected Tab is ignored");
            var injAlt = m.Feed(0x12, true, false, true, false);
            check(!injAlt.Swallow && !injAlt.InjectBeforeAltUp && m.Engaged, "Alt+Tab hook: an injected Alt up is ignored");
            var up = m.Feed(0xA4, true, false, false, false);
            check(!up.Swallow && up.InjectBeforeAltUp && !m.Engaged, "Alt+Tab hook: Alt up is not swallowed, a harmless key goes first, and it lets go");
            var plain = m.Feed(0x09, false, false, false, false);
            var plainUp = m.Feed(0x09, true, false, false, false);
            check(!plain.Swallow && !plain.Summon && !plainUp.Swallow, "Alt+Tab hook: Tab without Alt passes");
            var again = m.Feed(0x09, false, true, false, false);
            check(again.Summon && again.Swallow, "Alt+Tab hook: the next Alt+Tab summons afresh");
            var lost = m.Feed(0x09, false, false, false, false);
            check(!lost.Swallow && !m.Engaged, "Alt+Tab hook: a Tab after an Alt up it never saw passes and starts afresh");
            var ctrl = new AltTabMachine().Feed(0x09, false, true, false, false, true);
            check(!ctrl.Swallow && !ctrl.Summon, "Alt+Tab hook: Ctrl+Alt+Tab is left to Windows");
            var cad = new AltTabMachine();
            bool none = true;
            foreach (var vk in new uint[] { 0x11, 0x12, 0x2E })
            {
                var s = cad.Feed(vk, false, true, false, false, true);
                none &= !s.Swallow && !s.Summon && s.Step == 0;
            }
            check(none, "Alt+Tab hook: Ctrl+Alt+Del keys pass untouched");
            check(Older(1000, 2601, PendingMs) && !Older(1000, 1500, PendingMs) && Older(int.MaxValue - 100, int.MinValue + 600, PendingMs) && !Older(int.MaxValue - 100, int.MinValue + 100, PendingMs),
                "Alt+Tab hook: a summon counts as waiting too long only after PendingMs, also across the tick counter's turn-over");
            check(PendingMs < LateMs, "Alt+Tab hook: Tab goes back to Windows before queued steps count as out of date");
            check(Marshal.SizeOf(typeof(INPUT)) == 40, "Alt+Tab hook: the key it sends has the size Windows expects (x64)");
            bool wasActive = Active;
            Apply(true);
            check(!wasActive && !Active && run == null, "Alt+Tab hook: never installed in test mode");
            // A thread that answers after Stop gave up on it must not put its hook in (no hook is installed by this check).
            var late = new Run { Cancelled = true };
            check(!Hook(late) && late.Hook == IntPtr.Zero, "Alt+Tab hook: a stopped run never puts its hook in");
            check(SwitcherWindow.HintFor("Alt+Tab").StartsWith("Hold Alt and tap Tab") && SwitcherWindow.HintFor("").StartsWith("Type"), "switcher hint names the shortcut that called it");
        }
    }
}

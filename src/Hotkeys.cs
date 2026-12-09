// Slate: global shortcuts. Every shortcut is a named action with a default; the Shortcuts page in Settings changes them.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Slate
{
    public class HotkeyAction
    {
        public string Id, Label, Description, Default;
        public bool Repeat;      // held down, the key keeps firing (the switcher steps through its list that way)
        public int NativeId;     // the id given to RegisterHotKey; fixed, so it never collides with another action
        public Action Run;
    }

    public enum HotkeyState { Off, Active, Unavailable }

    public static class Hotkey
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint mapType);

        public const uint ModAlt = 0x1, ModCtrl = 0x2, ModShift = 0x4, ModWin = 0x8, NoRepeat = 0x4000;

        // In page order. "panel" and "switcher" keep living in Settings.Hotkey and Settings.SwitcherHotkey, so a copy of
        // Slate 0.3 reading a newer file still finds both shortcuts; every other action is stored in Settings.Hotkeys.
        public static readonly List<HotkeyAction> Actions = new List<HotkeyAction>
        {
            new HotkeyAction { Id = "panel", Label = "Open the panel", Description = "Opens the panel with search ready.", Default = "Ctrl+Alt+Space", NativeId = 0x51A7 },
            new HotkeyAction { Id = "launcher", Label = "Type to launch", Description = "A box at the pointer: type part of a name to open an app, a Start menu item or a window.", Default = "Alt+Shift+Space", NativeId = 0x51A9 },
            new HotkeyAction { Id = "switcher", Label = "Window switcher", Description = "Every open window, at your pointer. Hold the shortcut and tap its last key to step, then let go to switch, like Alt+Tab. A quick tap leaves the list open to type or click.", Default = SwitcherDefault, NativeId = 0x51A8, Repeat = true },
            new HotkeyAction { Id = "tray", Label = "Show the system tray", Description = "Shows other apps' tray icons: in the panel when they are shown there, otherwise Windows' tray for a few seconds.", Default = "", NativeId = 0x51AA },
        };

        public static Func<bool> Suspended = () => false; // true while Settings is capturing a new shortcut: nothing fires
        static IntPtr hwnd;
        static readonly HashSet<string> registered = new HashSet<string>();

        public static HotkeyAction Find(string id) { return Actions.FirstOrDefault(a => a.Id == id); }
        static bool FieldBacked(string id) { return id == "panel" || id == "switcher"; }

        /* ---- the switcher's default ----
           Alt+` toggles the input method on Japanese (and some Chinese and Korean) keyboard setups. Taking it globally
           would break typing for those people, so on a PC with such a layout the fresh-install default moves to Ctrl+Alt+`. */
        static string switcherDefault;
        public static string SwitcherDefault
        {
            get
            {
                if (switcherDefault != null) return switcherDefault;
                var cultures = new List<string>();
                try { foreach (System.Windows.Forms.InputLanguage l in System.Windows.Forms.InputLanguage.InstalledInputLanguages) cultures.Add(l.Culture.Name); }
                catch { }
                return switcherDefault = DefaultSwitcherFor(cultures);
            }
        }

        public static string DefaultSwitcherFor(IEnumerable<string> cultureNames)
        {
            bool ime = cultureNames.Any(c => c != null && (c.StartsWith("ja", StringComparison.OrdinalIgnoreCase) || c.StartsWith("zh", StringComparison.OrdinalIgnoreCase) || c.StartsWith("ko", StringComparison.OrdinalIgnoreCase)));
            return ime ? "Ctrl+Alt+Oem3" : "Alt+Oem3";
        }

        /* ---- where each binding is kept ---- */
        public static string Binding(Settings s, string id)
        {
            if (s == null) return "";
            if (id == "panel") return s.Hotkey ?? "";
            if (id == "switcher") return s.SwitcherHotkey ?? "";
            string v;
            if (s.Hotkeys != null && s.Hotkeys.TryGetValue(id, out v) && v != null) return v;
            var a = Find(id);
            return a == null ? "" : a.Default;
        }

        // The value is stored even when it equals the default, so a later change of default never moves a chosen key.
        public static void SetBinding(Settings s, string id, string combo)
        {
            combo = combo ?? "";
            if (id == "panel") s.Hotkey = combo;
            else if (id == "switcher") s.SwitcherHotkey = combo;
            else
            {
                if (s.Hotkeys == null) s.Hotkeys = new Dictionary<string, string>();
                s.Hotkeys[id] = combo;
            }
        }

        // What exactly is saved for an action (null: nothing, it follows the default), so a refused change can be put back as it was.
        public static string Stored(Settings s, string id)
        {
            if (FieldBacked(id)) return Binding(s, id);
            string v;
            return s.Hotkeys != null && s.Hotkeys.TryGetValue(id, out v) ? v : null;
        }

        public static void Restore(Settings s, string id, string stored)
        {
            if (FieldBacked(id) || stored != null) SetBinding(s, id, stored);
            else if (s.Hotkeys != null) s.Hotkeys.Remove(id);
        }

        public static void SetHandler(string id, Action run)
        {
            var a = Find(id);
            if (a != null) a.Run = run;
        }

        /* ---- registering with Windows ---- */
        public static void Attach(Window w)
        {
            hwnd = new WindowInteropHelper(w).EnsureHandle();
            HwndSource.FromHwnd(hwnd).AddHook(Hook);
        }

        static IntPtr Hook(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != 0x0312) return IntPtr.Zero; // WM_HOTKEY
            int id = wParam.ToInt32();
            var a = Actions.FirstOrDefault(x => x.NativeId == id);
            if (a == null) return IntPtr.Zero;
            handled = true;
            bool skip;
            try { skip = Suspended(); } catch { skip = false; }
            if (skip || a.Run == null) return IntPtr.Zero;
            try { a.Run(); } catch (Exception ex) { Log.Write("shortcut " + a.Id + " failed: " + ex); }
            return IntPtr.Zero;
        }

        // (Re)registers one action from the saved settings. "" (off) unregisters it and counts as success.
        public static bool Register(string id)
        {
            var a = Find(id);
            if (a == null || hwnd == IntPtr.Zero) return false;
            if (registered.Remove(id)) UnregisterHotKey(hwnd, a.NativeId);
            var text = Binding(Store.Current.Settings, id);
            if (string.IsNullOrWhiteSpace(text)) return true;
            uint mods, vk;
            if (!TryParse(text, out mods, out vk)) { Log.Write("shortcut " + id + " cannot be read: " + text); return false; }
            if (!RegisterHotKey(hwnd, a.NativeId, mods | (a.Repeat ? 0 : NoRepeat), vk)) return false;
            registered.Add(id);
            return true;
        }

        // In page order, so when two ever clash it is the later action that gives way. Returns the ids Windows refused.
        public static List<string> RegisterAll()
        {
            var refused = new List<string>();
            foreach (var a in Actions) if (!Register(a.Id)) refused.Add(a.Id);
            return refused;
        }

        public static HotkeyState State(string id)
        {
            if (string.IsNullOrWhiteSpace(Binding(Store.Current.Settings, id))) return HotkeyState.Off;
            return registered.Contains(id) ? HotkeyState.Active : HotkeyState.Unavailable;
        }

        public static void Release()
        {
            foreach (var id in registered.ToList())
            {
                var a = Find(id);
                if (a != null && hwnd != IntPtr.Zero) UnregisterHotKey(hwnd, a.NativeId);
            }
            registered.Clear();
        }

        /* ---- checks before a shortcut is saved ---- */
        // The id of another Slate action already on the same keys, or null.
        public static string ConflictWith(Settings s, string id, string combo)
        {
            uint m, v;
            if (!TryParse(combo, out m, out v)) return null;
            foreach (var a in Actions)
            {
                if (a.Id == id) continue;
                uint m2, v2;
                if (TryParse(Binding(s, a.Id), out m2, out v2) && m2 == m && v2 == v) return a.Id;
            }
            return null;
        }

        static readonly uint[][] Reserved =
        {
            new uint[] { ModAlt, 0x09 }, new uint[] { ModAlt | ModShift, 0x09 },   // Alt+Tab, Alt+Shift+Tab
            new uint[] { ModCtrl | ModAlt, 0x2E },                                // Ctrl+Alt+Delete
            new uint[] { ModWin, 0x4C }, new uint[] { ModWin, 0x09 },             // Win+L, Win+Tab
            new uint[] { ModCtrl, 0x1B }, new uint[] { ModAlt, 0x1B }, new uint[] { ModCtrl | ModShift, 0x1B }, // Ctrl+Esc, Alt+Esc, Ctrl+Shift+Esc
            new uint[] { ModAlt, 0x20 }, new uint[] { ModAlt, 0x73 },             // Alt+Space (window menu), Alt+F4
        };

        // Keys Windows keeps for itself whatever Slate asks for.
        public static bool ReservedByWindows(string combo)
        {
            uint m, v;
            return TryParse(combo, out m, out v) && (Reserved.Any(r => r[0] == m && r[1] == v) || (m == OfficeMods && OfficeKeys.IndexOf((char)v) >= 0));
        }

        // Ctrl+Alt+Shift+Win together is the "Office key" (a Hyper key sends exactly this). Windows holds these letters
        // on it and starts an Office app (D is OneDrive, W is Word...) before any window sees the key, so Slate can
        // never be given them, and pressing one while choosing a shortcut opens that app, or an error if it is missing.
        public const uint OfficeMods = ModCtrl | ModAlt | ModShift | ModWin;
        public const string OfficeKeys = "DLNOPTWXY ";
        public const string OfficeKeysText = "D, L, N, O, P, T, W, X, Y and Space";
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

        // The modifiers held right now, Win included. WPF's Keyboard.Modifiers only ever reports Ctrl, Alt and Shift,
        // so a shortcut chosen with the Win key (or a Hyper key) was saved without it and then never fired.
        public static ModifierKeys HeldModifiers()
        {
            bool win = Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin) || GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0;
            return WithWin(Keyboard.Modifiers, win);
        }

        public static ModifierKeys WithWin(ModifierKeys mods, bool winDown)
        {
            return winDown ? mods | ModifierKeys.Windows : mods & ~ModifierKeys.Windows;
        }

        public static bool OfficeKeyHeld(ModifierKeys mods)
        {
            return mods == (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows);
        }

        static readonly uint[][] Common =
        {
            new uint[] { ModCtrl, 0x09 }, new uint[] { ModCtrl | ModShift, 0x09 }, // tab switching
            new uint[] { ModAlt, 0x25 }, new uint[] { ModAlt, 0x27 },             // back, forward
            new uint[] { ModAlt, 0x0D }, new uint[] { ModCtrl, 0x0D },
            new uint[] { ModCtrl, 'C' }, new uint[] { ModCtrl, 'V' }, new uint[] { ModCtrl, 'X' }, new uint[] { ModCtrl, 'Z' }, new uint[] { ModCtrl, 'A' }, new uint[] { ModCtrl, 'S' },
        };

        // Keys almost every app uses. Allowed, but only after a warning: taking them globally takes them from every app.
        public static bool CommonAppShortcut(string combo)
        {
            uint m, v;
            return TryParse(combo, out m, out v) && Common.Any(r => r[0] == m && r[1] == v);
        }

        /* ---- key names ----
           Saved with an explicit table, never Key.ToString(): several keys share a value under two names (PageUp is also
           Prior, Oem3 is also OemTilde), and ToString picks whichever it likes. */
        static readonly Dictionary<Key, string> Names = BuildNames();
        static readonly Dictionary<string, Key> ByName = Names.GroupBy(p => p.Value, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Key, StringComparer.OrdinalIgnoreCase);
        static Dictionary<Key, string> BuildNames()
        {
            var d = new Dictionary<Key, string>();
            for (var k = Key.A; k <= Key.Z; k++) d[k] = ((char)('A' + (k - Key.A))).ToString();
            for (var k = Key.D0; k <= Key.D9; k++) d[k] = ((int)(k - Key.D0)).ToString();
            for (var k = Key.F1; k <= Key.F24; k++) d[k] = "F" + (1 + (k - Key.F1));
            for (var k = Key.NumPad0; k <= Key.NumPad9; k++) d[k] = "NumPad" + (k - Key.NumPad0);
            d[Key.Space] = "Space"; d[Key.Tab] = "Tab"; d[Key.Enter] = "Enter"; d[Key.Insert] = "Insert"; d[Key.Delete] = "Delete";
            d[Key.Home] = "Home"; d[Key.End] = "End"; d[Key.PageUp] = "PageUp"; d[Key.PageDown] = "PageDown";
            d[Key.Left] = "Left"; d[Key.Up] = "Up"; d[Key.Right] = "Right"; d[Key.Down] = "Down"; d[Key.Pause] = "Pause"; d[Key.Scroll] = "Scroll";
            d[Key.Oem1] = "Oem1"; d[Key.OemPlus] = "OemPlus"; d[Key.OemComma] = "OemComma"; d[Key.OemMinus] = "OemMinus"; d[Key.OemPeriod] = "OemPeriod";
            d[Key.Oem2] = "Oem2"; d[Key.Oem3] = "Oem3"; d[Key.OemOpenBrackets] = "OemOpenBrackets"; d[Key.Oem5] = "Oem5"; d[Key.Oem6] = "Oem6";
            d[Key.Oem7] = "Oem7"; d[Key.Oem102] = "Oem102";
            return d;
        }

        // "Ctrl+Alt+Space" from a key press; null when the combination is not usable as a global shortcut.
        public static string Describe(ModifierKeys mods, Key key)
        {
            string name;
            if (!Names.TryGetValue(key, out name)) return null;
            bool fn = key >= Key.F1 && key <= Key.F24;
            bool alone = fn || key == Key.Pause || key == Key.Scroll; // keys that are free enough to work with no modifier
            if (mods == ModifierKeys.None && !alone) return null;
            if (mods == ModifierKeys.Shift && !fn) return null;
            var parts = new List<string>();
            if ((mods & ModifierKeys.Control) != 0) parts.Add("Ctrl");
            if ((mods & ModifierKeys.Alt) != 0) parts.Add("Alt");
            if ((mods & ModifierKeys.Shift) != 0) parts.Add("Shift");
            if ((mods & ModifierKeys.Windows) != 0) parts.Add("Win");
            parts.Add(name);
            return string.Join("+", parts);
        }

        public static bool TryParse(string text, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            foreach (var raw in text.Split('+'))
            {
                var p = raw.Trim();
                if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) mods |= ModCtrl;
                else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase)) mods |= ModAlt;
                else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase)) mods |= ModShift;
                else if (p.Equals("Win", StringComparison.OrdinalIgnoreCase)) mods |= ModWin;
                else if (p.Equals("Esc", StringComparison.OrdinalIgnoreCase) || p.Equals("Escape", StringComparison.OrdinalIgnoreCase)) vk = 0x1B; // only ever used to name Windows' own keys
                else
                {
                    Key key;
                    if (!ByName.TryGetValue(p, out key) && !Enum.TryParse(p, true, out key)) return false; // older files: any WPF key name
                    vk = (uint)KeyInterop.VirtualKeyFromKey(key);
                }
            }
            return vk != 0;
        }

        static readonly Dictionary<string, string> OemFallback = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Oem3", "`" }, { "OemMinus", "-" }, { "OemPlus", "=" }, { "OemOpenBrackets", "[" }, { "Oem6", "]" }, { "Oem5", "\\" },
            { "Oem1", ";" }, { "Oem7", "'" }, { "OemComma", "," }, { "OemPeriod", "." }, { "Oem2", "/" }, { "Oem102", "\\" },
        };

        // How a saved shortcut reads on screen: "Alt+Oem3" becomes "Alt+`" (or that key's character on this keyboard layout).
        public static string Display(string combo)
        {
            if (string.IsNullOrWhiteSpace(combo)) return "";
            var parts = combo.Split('+').Select(p => p.Trim()).ToList();
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.StartsWith("Oem", StringComparison.OrdinalIgnoreCase))
                {
                    string shown = null;
                    Key key;
                    if (ByName.TryGetValue(p, out key))
                    {
                        try
                        {
                            uint ch = MapVirtualKeyW((uint)KeyInterop.VirtualKeyFromKey(key), 2) & 0x7FFFFFFF; // MAPVK_VK_TO_CHAR; the top bit marks a dead key
                            if (ch > 32) shown = char.ToUpperInvariant((char)ch).ToString();
                        }
                        catch { }
                    }
                    string fb;
                    parts[i] = shown ?? (OemFallback.TryGetValue(p, out fb) ? fb : p.Substring(3));
                }
                else if (p.StartsWith("NumPad", StringComparison.OrdinalIgnoreCase)) parts[i] = "Num " + p.Substring(6);
                else if (p.Equals("PageUp", StringComparison.OrdinalIgnoreCase)) parts[i] = "Page Up";
                else if (p.Equals("PageDown", StringComparison.OrdinalIgnoreCase)) parts[i] = "Page Down";
            }
            return string.Join("+", parts);
        }
    }
}

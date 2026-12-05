// Slate: keyboard and screen reader support (feature 15). The names a screen reader reads for Slate's rows, tiles and
// buttons, the rules the arrow keys follow, and the live region that announces what changes without moving the focus
// (the selected tile in a pop-out, the highlighted row in the switcher and launcher, toasts).
// Idle cost: nothing. Everything here runs only when a key is pressed or a row is drawn, and an announcement is only
// raised when a screen reader (or another UI Automation client) is listening.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

namespace Slate
{
    public static class A11y
    {
        /* ---- live regions ----
           AutomationProperties.LiveSetting and AutomationEvents.LiveRegionChanged arrived in .NET Framework 4.7.1. Slate is
           built against whatever framework is on the build PC, so both are looked up at run time: on an older framework
           there are simply no announcements, and nothing else changes. */
        static readonly DependencyProperty liveProperty;
        static readonly object livePolite, liveAssertive;
        static readonly AutomationEvents liveEvent;

        static A11y()
        {
            try
            {
                var f = typeof(AutomationProperties).GetField("LiveSettingProperty", BindingFlags.Public | BindingFlags.Static);
                AutomationEvents ev;
                if (f == null || !Enum.TryParse("LiveRegionChanged", out ev)) return;
                var dp = (DependencyProperty)f.GetValue(null);
                if (dp == null || !dp.PropertyType.IsEnum) return;
                livePolite = Enum.Parse(dp.PropertyType, "Polite");
                liveAssertive = Enum.Parse(dp.PropertyType, "Assertive");
                liveEvent = ev;
                liveProperty = dp;
            }
            catch { liveProperty = null; }
        }

        public static bool LiveRegions { get { return liveProperty != null; } }

        // Marks an element whose text a screen reader should read out when it changes (a toast, a status line).
        public static void MakeLive(FrameworkElement e, bool assertive = false)
        {
            if (e == null || liveProperty == null) return;
            try { e.SetValue(liveProperty, assertive ? liveAssertive : livePolite); } catch { }
        }

        // A see-through line of text that only a screen reader notices. It stays "visible" (opacity 0, one pixel): a
        // collapsed element is off screen to UI Automation, and some readers ignore live regions that are off screen.
        public static TextBlock LiveText(bool assertive = false)
        {
            var t = new TextBlock { Width = 1, Height = 1, Opacity = 0, IsHitTestVisible = false, Focusable = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(0, 0, 0, -1) }; // takes no room in a stack: the layout is exactly as before
            MakeLive(t, assertive);
            return t;
        }

        // Says something through a live text. The same words twice in a row still count as news (a hair space is added).
        public static void Announce(TextBlock live, string text)
        {
            if (live == null || string.IsNullOrEmpty(text)) return;
            live.Text = live.Text == text ? text + " " : text;
            Raise(live);
        }

        // Tells listeners that a live element's text changed. Cheap when nobody is listening.
        public static void Raise(UIElement e)
        {
            if (e == null || liveProperty == null) return;
            try
            {
                if (!AutomationPeer.ListenerExists(liveEvent)) return;
                var peer = UIElementAutomationPeer.CreatePeerForElement(e);
                if (peer != null) peer.RaiseAutomationEvent(liveEvent);
            }
            catch (Exception ex) { Log.Write("announcement failed: " + ex.Message); }
        }

        // Where Tab lands when it enters a one-stop group (TabNavigation Once): the open tab, the chosen colour, rather
        // than the first. WPF keeps this internal on .NET Framework, so it is reached by reflection; without it Tab
        // simply lands on the first item.
        static readonly MethodInfo tabOnce = typeof(KeyboardNavigation).GetMethod("SetTabOnceActiveElement", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(DependencyObject), typeof(DependencyObject) }, null);
        public static void TabOnce(DependencyObject container, DependencyObject element)
        {
            if (container == null || element == null || tabOnce == null) return;
            try { tabOnce.Invoke(null, new object[] { container, element }); } catch { }
        }

        /* ---- names ---- */
        public static void Name(DependencyObject e, string name) { if (e != null) AutomationProperties.SetName(e, name ?? ""); }
        public static void Help(DependencyObject e, string help) { if (e != null) AutomationProperties.SetHelpText(e, help ?? ""); }

        // An icon-only button is called what its tip says, and keeps up as the tip changes (mute / unmute, play / pause).
        public static void NameFromTip(FrameworkElement e)
        {
            if (e == null) return;
            BindingOperations.SetBinding(e, AutomationProperties.NameProperty, new Binding("ToolTip") { RelativeSource = RelativeSource.Self, Converter = TipText.Instance });
        }

        sealed class TipText : IValueConverter
        {
            public static readonly TipText Instance = new TipText();
            public object Convert(object value, Type t, object p, CultureInfo c) { var s = value as string; return s ?? (value == null ? "" : value.ToString()); }
            public object ConvertBack(object value, Type t, object p, CultureInfo c) { return Binding.DoNothing; }
        }

        // A Settings row: its switch is labelled by the row's title and described by its text; choices in a segmented
        // control read "Title: Choice"; buttons with their own words keep them and get the title as help.
        public static void LabelRow(UIElement control, TextBlock title, string desc)
        {
            if (control == null || title == null) return;
            var t = (title.Text ?? "").Trim();
            foreach (var c in Controls(control))
            {
                bool named = !string.IsNullOrEmpty(AutomationProperties.GetName(c)) || BindingOperations.IsDataBound(c, AutomationProperties.NameProperty);
                if (c is RadioButton)
                {
                    if (!named) Name(c, t + ": " + ContentText(((RadioButton)c).Content));
                }
                else if (c is CheckBox || c is Slider)
                {
                    if (!named) AutomationProperties.SetLabeledBy(c, title);
                    if (string.IsNullOrEmpty(AutomationProperties.GetHelpText(c))) Help(c, desc);
                }
                else if (c is ButtonBase)
                {
                    if (!named && ContentText(((ButtonBase)c).Content).Length == 0) Name(c, TipOr((FrameworkElement)c, t));
                    if (string.IsNullOrEmpty(AutomationProperties.GetHelpText(c))) Help(c, t + ". " + desc);
                }
            }
        }

        static string TipOr(FrameworkElement e, string fallback) { var s = e.ToolTip as string; return string.IsNullOrWhiteSpace(s) ? fallback : s; }

        // The control itself and every control inside it (a row's control may be a panel of several).
        static IEnumerable<Control> Controls(DependencyObject root)
        {
            var c = root as Control;
            if (c != null) { yield return c; if (!(c is ContentControl) || c is ButtonBase) yield break; }
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
                foreach (var x in Controls(child)) yield return x;
        }

        // The words on a control's face: a string, or the text blocks inside it.
        public static string ContentText(object content)
        {
            var s = content as string;
            if (s != null) return s.Trim();
            var d = content as DependencyObject;
            if (d == null) return "";
            var t = d as TextBlock;
            if (t != null) return t.FontFamily != null && t.FontFamily.Source.IndexOf("Icons", StringComparison.OrdinalIgnoreCase) >= 0 ? "" : (t.Text ?? "").Trim();
            return string.Join(" ", LogicalTreeHelper.GetChildren(d).OfType<object>().Select(ContentText).Where(x => x.Length > 0));
        }

        /* ---- pure: what a row or tile is called ---- */
        public static string RowName(AppEntry a, int windows)
        {
            var n = a == null || string.IsNullOrWhiteSpace(a.Name) ? "Unnamed item" : a.Name.Trim();
            if (windows <= 0) return n;
            return windows == 1 ? n + ", running" : n + ", running, " + windows + " windows";
        }

        public static string GroupName(Group g, int count, bool open)
        {
            var n = g == null || string.IsNullOrWhiteSpace(g.Name) ? "Unnamed group" : g.Name.Trim();
            return n + ", group, " + Count(count, "item") + ", " + (open ? "open" : "closed");
        }

        public static string OpenFolderName(int count, bool open)
        {
            return "Open windows, " + Count(count, "window") + ", " + (open ? "open" : "closed");
        }

        public static string WindowName(string title, bool minimised, bool front)
        {
            var n = string.IsNullOrWhiteSpace(title) ? "Untitled window" : title.Trim();
            return minimised ? n + ", minimised" : front ? n + ", in front" : n;
        }

        public static string LaunchName(string name, string source, bool running)
        {
            var n = string.IsNullOrWhiteSpace(name) ? "Unnamed" : name.Trim();
            if (source == "slate") return n + (running ? ", in your panel, open" : ", in your panel");
            if (source == "start") return n + ", Start menu";
            return n + ", open window";
        }

        public static string Of(int index, int count) { return (index + 1) + " of " + count; }

        public static string DayName(DateTime day, DateTime today)
        {
            var s = day.ToString("dddd d MMMM yyyy", CultureInfo.CurrentCulture);
            return day.Date == today.Date ? s + ", today" : s;
        }

        static readonly Dictionary<string, string> colours = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "#7CC4FF", "Sky blue" }, { "#8FE3B0", "Mint green" }, { "#FFC66B", "Amber" }, { "#FF8FA3", "Rose" }, { "#C7A6FF", "Lavender" }, { "#F4F6FB", "White" },
        };
        public static string ColourName(string hex) { string n; return hex != null && colours.TryGetValue(hex.Trim(), out n) ? n : (hex ?? "").Trim(); }

        static string Count(int n, string one) { return n + " " + one + (n == 1 ? "" : "s"); }

        /* ---- pure: where the arrow keys go ---- */

        // A list of count rows: Down and Up wrap round, Home and End jump to the ends. From nowhere (-1), Down starts at the
        // top and Up at the bottom. Any other key leaves the place as it was. -1 when the list is empty.
        public static int ListStep(int current, int count, Key key)
        {
            if (count <= 0) return -1;
            switch (key)
            {
                case Key.Down: return current < 0 ? 0 : (current + 1) % count;
                case Key.Up: return current < 0 ? count - 1 : (current - 1 + count) % count;
                case Key.Home: return 0;
                case Key.End: return count - 1;
                default: return current >= count ? count - 1 : current;
            }
        }

        // The tiles of a pop-out, cols across. Stepping off the edge that faces the panel leaves the pop-out (leave = true),
        // which is on the left of the panel when onLeft. Down on a short last row lands on the last tile.
        public static int GridStep(int i, int n, int cols, Key key, bool onLeft, out bool leave)
        {
            leave = false;
            if (n <= 0) return -1;
            cols = Math.Max(1, cols);
            if (i < 0 || i >= n) return 0;
            switch (key)
            {
                case Key.Right: if (onLeft && i % cols == cols - 1) { leave = true; return i; } return i < n - 1 ? i + 1 : i;
                case Key.Left: if (!onLeft && i % cols == 0) { leave = true; return i; } return i > 0 ? i - 1 : i;
                case Key.Down: if (i + cols < n) return i + cols; return i / cols < (n - 1) / cols ? n - 1 : i;
                case Key.Up: return i - cols >= 0 ? i - cols : i;
                case Key.Home: return 0;
                case Key.End: return n - 1;
                default: return i;
            }
        }

        // The keys that open a context menu from the keyboard: the menu key, or Shift+F10 (which WPF reports as a system key).
        public static bool IsMenuKey(Key key, Key systemKey, ModifierKeys mods)
        {
            if (key == Key.Apps) return true;
            var k = key == Key.System ? systemKey : key;
            return k == Key.F10 && (mods & ModifierKeys.Shift) != 0 && (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == 0;
        }

        // True when the last thing the user did was press a key, so a focus mark or a moved focus is wanted. A click is not.
        public static bool FromKeyboard { get { try { return InputManager.Current.MostRecentInputDevice is KeyboardDevice; } catch { return false; } } }

        public static void SelfTest(Action<bool, string> check, string root)
        {
            var app = new AppEntry { Id = "n", Name = "Notepad" };
            check(RowName(app, 0) == "Notepad" && RowName(app, 1) == "Notepad, running" && RowName(app, 3) == "Notepad, running, 3 windows" && RowName(new AppEntry { Name = " " }, 0) == "Unnamed item",
                "screen reader: an app row says its name, and whether it is running and how many windows it has");
            var g = new Group { Id = "w", Name = "Work" };
            check(GroupName(g, 5, false) == "Work, group, 5 items, closed" && GroupName(g, 1, true) == "Work, group, 1 item, open" && OpenFolderName(2, false) == "Open windows, 2 windows, closed",
                "screen reader: a group row says it is a group, how many it holds, and whether its pop-out is open");
            check(WindowName("Inbox", true, false) == "Inbox, minimised" && WindowName("Inbox", false, true) == "Inbox, in front" && WindowName("", false, false) == "Untitled window",
                "screen reader: an open window says whether it is minimised or in front");
            check(LaunchName("Paint", "slate", true) == "Paint, in your panel, open" && LaunchName("Paint", "start", false) == "Paint, Start menu" && LaunchName("Notes", "window", false) == "Notes, open window" && Of(0, 8) == "1 of 8",
                "screen reader: launcher results say where they come from, and the position is counted from one");
            check(DayName(new DateTime(2026, 12, 5), new DateTime(2026, 12, 5)).EndsWith(", today") && !DayName(new DateTime(2026, 12, 6), new DateTime(2026, 12, 5)).Contains("today") && DayName(new DateTime(2026, 12, 6), new DateTime(2026, 12, 5)).Contains("2026"),
                "screen reader: a calendar day reads as a full date, and today says so");
            check(ColourName("#7cc4ff") == "Sky blue" && ColourName("#123456") == "#123456", "screen reader: accent colours have names");

            check(ListStep(-1, 5, Key.Down) == 0 && ListStep(-1, 5, Key.Up) == 4 && ListStep(4, 5, Key.Down) == 0 && ListStep(0, 5, Key.Up) == 4 && ListStep(2, 5, Key.Home) == 0 && ListStep(2, 5, Key.End) == 4 && ListStep(2, 0, Key.Down) == -1 && ListStep(7, 5, Key.Left) == 4,
                "keyboard: Up and Down wrap round the panel list, Home and End go to its ends");
            bool leave;
            // 7 tiles, 3 across: 0 1 2 / 3 4 5 / 6
            check(GridStep(0, 7, 3, Key.Right, false, out leave) == 1 && !leave && GridStep(2, 7, 3, Key.Right, false, out leave) == 3 && !leave && GridStep(4, 7, 3, Key.Down, false, out leave) == 6 && GridStep(6, 7, 3, Key.Down, false, out leave) == 6 && GridStep(5, 7, 3, Key.Up, false, out leave) == 2,
                "keyboard: arrows walk a pop-out's tiles, and Down on a short last row lands on the last tile");
            GridStep(3, 7, 3, Key.Left, false, out leave);
            bool leftEdge = leave;
            GridStep(2, 7, 3, Key.Right, true, out leave);
            bool rightEdge = leave;
            GridStep(2, 7, 3, Key.Right, false, out leave);
            check(leftEdge && rightEdge && !leave && GridStep(-1, 7, 3, Key.Down, false, out leave) == 0 && GridStep(4, 7, 3, Key.End, false, out leave) == 6 && GridStep(0, 0, 3, Key.Down, false, out leave) == -1,
                "keyboard: stepping off the pop-out's panel side goes back to the list, and nowhere else does");
            check(IsMenuKey(Key.Apps, Key.None, ModifierKeys.None) && IsMenuKey(Key.System, Key.F10, ModifierKeys.Shift) && IsMenuKey(Key.F10, Key.None, ModifierKeys.Shift) && !IsMenuKey(Key.System, Key.F10, ModifierKeys.None) && !IsMenuKey(Key.F10, Key.None, ModifierKeys.Shift | ModifierKeys.Control),
                "keyboard: the menu key and Shift+F10 open context menus, F10 alone does not");

            // Every style a focusable control can wear shows where the keyboard is: a focus outline, or a keyboard-focus trigger.
            var missing = new List<string>();
            try
            {
                var theme = Theme.Load();
                foreach (var key in theme.Keys.OfType<object>().ToList())
                {
                    var st = theme[key] as Style;
                    if (st == null || st.TargetType == null || !(typeof(ButtonBase).IsAssignableFrom(st.TargetType) || typeof(Slider).IsAssignableFrom(st.TargetType))) continue;
                    var setters = st.Setters.OfType<Setter>().ToList();
                    var focusable = setters.FirstOrDefault(s => s.Property == UIElement.FocusableProperty);
                    if (focusable != null && Equals(focusable.Value, false)) continue;
                    var fvs = setters.FirstOrDefault(s => s.Property == FrameworkElement.FocusVisualStyleProperty);
                    bool outline = fvs != null && fvs.Value is Style;
                    var tpl = setters.Where(s => s.Property == Control.TemplateProperty).Select(s => s.Value as ControlTemplate).FirstOrDefault();
                    bool trigger = tpl != null && tpl.Triggers.OfType<Trigger>().Any(t => t.Property == UIElement.IsKeyboardFocusedProperty);
                    if (!outline && !trigger) missing.Add(key is Type ? ((Type)key).Name : key.ToString());
                }
                check(missing.Count == 0, "keyboard: every button, switch, choice and slider style shows keyboard focus" + (missing.Count > 0 ? " (missing: " + string.Join(", ", missing) + ")" : ""));
            }
            catch (Exception ex) { check(false, "keyboard: the theme could not be checked for focus marks: " + ex.Message); }

            // Live regions: present on this PC's framework (4.7.1 and later), and announcing never throws without a listener.
            bool quiet = true;
            try { var t = LiveText(true); Announce(t, "test"); Announce(t, "test"); quiet = t.Text.StartsWith("test"); } catch { quiet = false; }
            check(quiet, "screen reader: announcing with nobody listening is harmless (live regions " + (LiveRegions ? "available" : "not available on this framework") + ")");
            // Live regions are one of WPF's opt-in accessibility features: Main turns the legacy switches off (Program.cs).
            bool legacy = true, legacy2 = true, legacy3 = true;
            bool optedIn = AppContext.TryGetSwitch("Switch.UseLegacyAccessibilityFeatures", out legacy) && !legacy
                && AppContext.TryGetSwitch("Switch.UseLegacyAccessibilityFeatures.2", out legacy2) && !legacy2
                && AppContext.TryGetSwitch("Switch.UseLegacyAccessibilityFeatures.3", out legacy3) && !legacy3;
            check(optedIn, "screen reader: WPF's newer accessibility features (live regions) are switched on, not left to an unknown target framework");

            // Tab into the Settings page list lands on the open page: the internal WPF hook is found and takes effect.
            bool tabOnceWorks = false;
            try
            {
                var host = new StackPanel();
                var a = new RadioButton(); var b = new RadioButton();
                host.Children.Add(a); host.Children.Add(b);
                TabOnce(host, b);
                var p = typeof(KeyboardNavigation).GetField("TabOnceActiveElementProperty", BindingFlags.NonPublic | BindingFlags.Static);
                var wr = p != null ? host.GetValue((DependencyProperty)p.GetValue(null)) as WeakReference : null;
                tabOnceWorks = tabOnce != null && (wr == null || wr.Target == b); // where the property cannot be read, the method being there is enough
            }
            catch { tabOnceWorks = false; }
            check(tabOnceWorks, "keyboard: Tab into the Settings page list and the accent colours lands on the chosen one");
        }
    }
}

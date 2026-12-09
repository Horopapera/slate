// Slate: the settings window (Apps, Tidy desktop, Preferences, About).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Slate
{
    // Icons for the "installed apps" picker are fetched off the UI thread, on one background STA thread.
    static class IconWorker
    {
        static readonly BlockingCollection<Action> Queue = new BlockingCollection<Action>();
        static Thread thread;
        public static int Generation;

        public static void Post(Action job)
        {
            if (thread == null)
            {
                thread = new Thread(() => { foreach (var j in Queue.GetConsumingEnumerable()) { try { j(); } catch { } } }) { IsBackground = true, Name = "Slate icons" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
            Queue.Add(job);
        }
    }

    public class SettingsWindow : Window
    {
        readonly Grid main, overlay;
        readonly Border back, toast;
        readonly TextBlock toastText, announcer;
        readonly Dictionary<string, RadioButton> tabs = new Dictionary<string, RadioButton>();
        readonly DispatcherTimer toastTimer = new DispatcherTimer();
        string current = "";
        TidyPlan plan;
        string bannerText; bool bannerError;
        List<InstalledApp> installed;
        bool capturingHotkey;
        public bool CapturingHotkey { get { return capturingHotkey; } } // Slate's own shortcuts stand down while a new one is being chosen
        double appsScroll;

        public SettingsWindow()
        {
            var root = Theme.Parse<Grid>(@"
<Grid %NS%>
  <Border x:Name=""Back"" Background=""#FF0F121B""/>
  <Border>
    <Border.Background>
      <LinearGradientBrush StartPoint=""0,0"" EndPoint=""0,1"">
        <GradientStop Color=""#B80C0E15"" Offset=""0""/><GradientStop Color=""#E00C0E15"" Offset=""1""/>
      </LinearGradientBrush>
    </Border.Background>
  </Border>
  <Grid Margin=""12"">
    <Grid.ColumnDefinitions><ColumnDefinition Width=""216""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
    <Grid>
      <Border CornerRadius=""24"" Background=""#14FFFFFF"" BorderThickness=""1"">
        <Border.BorderBrush>
          <LinearGradientBrush StartPoint=""0,0"" EndPoint=""0,1"">
            <GradientStop Color=""#70FFFFFF"" Offset=""0""/><GradientStop Color=""#26FFFFFF"" Offset=""0.3""/><GradientStop Color=""#14FFFFFF"" Offset=""1""/>
          </LinearGradientBrush>
        </Border.BorderBrush>
      </Border>
      <DockPanel Margin=""12"" LastChildFill=""False"">
        <StackPanel DockPanel.Dock=""Top"" Orientation=""Horizontal"" Height=""48"" Margin=""0,0,0,14"">
          <Border Width=""44"" Height=""44"" CornerRadius=""13"" Background=""#1FFFFFFF"" BorderBrush=""{StaticResource LineStrong}"" BorderThickness=""1"">
            <Border Width=""20"" Height=""20"" CornerRadius=""6"" BorderBrush=""{StaticResource Ink}"" BorderThickness=""1.6"">
              <Border Width=""9"" CornerRadius=""1.5"" Margin=""2.4"" HorizontalAlignment=""Left"" Background=""{DynamicResource Accent}""/>
            </Border>
          </Border>
          <TextBlock Text=""Slate"" FontFamily=""{StaticResource Display}"" FontSize=""25"" FontWeight=""Bold"" Margin=""13,0,0,2"" VerticalAlignment=""Center""/>
        </StackPanel>
        <StackPanel x:Name=""Tabs"" DockPanel.Dock=""Top""/>
        <Button x:Name=""Quit"" DockPanel.Dock=""Bottom"" Style=""{StaticResource PillQuiet}"" HorizontalAlignment=""Left"" Content=""Quit Slate""/>
      </DockPanel>
    </Grid>
    <Grid x:Name=""Main"" Grid.Column=""1"" Margin=""18,26,18,4""/>
  </Grid>
  <Button x:Name=""Close"" Style=""{StaticResource IconButton}"" Width=""30"" Height=""30"" HorizontalAlignment=""Right"" VerticalAlignment=""Top"" Margin=""0,12,14,0"" Background=""{StaticResource Fill}"" BorderBrush=""{StaticResource Line}"" ToolTip=""Close"" shell:WindowChrome.IsHitTestVisibleInChrome=""True"">
    <TextBlock Text=""&#xE711;"" FontFamily=""{StaticResource Glyphs}"" FontSize=""10""/>
  </Button>
  <Grid x:Name=""Overlay"" Background=""#B306080D"" Visibility=""Collapsed""/>
  <Border x:Name=""Toast"" HorizontalAlignment=""Center"" VerticalAlignment=""Bottom"" Margin=""0,0,0,22"" Padding=""18,10"" CornerRadius=""19"" MaxWidth=""620"" Background=""#FA181C28"" BorderBrush=""{StaticResource LineStrong}"" BorderThickness=""1"" Visibility=""Collapsed"">
    <TextBlock x:Name=""ToastText"" TextWrapping=""Wrap""/>
  </Border>
</Grid>");
            Title = "Slate Settings";
            Width = 980; Height = 660;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x12, 0x1B));
            FontFamily = (FontFamily)Ui.Res("Body");
            FontSize = 13.5;
            Foreground = Ui.Brush("Ink");
            UseLayoutRounding = true;
            AllowDrop = true;
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 36, GlassFrameThickness = new Thickness(0), ResizeBorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            Content = root;

            main = (Grid)root.FindName("Main");
            overlay = (Grid)root.FindName("Overlay");
            back = (Border)root.FindName("Back");
            toast = (Border)root.FindName("Toast");
            toastText = (TextBlock)root.FindName("ToastText");
            var tabHost = (StackPanel)root.FindName("Tabs");
            var closeBtn = (Button)root.FindName("Close");
            var quitBtn = (Button)root.FindName("Quit");
            closeBtn.Click += (s, e) => Hide();
            quitBtn.Click += (s, e) => SlateApp.Quit();
            AutomationProperties.SetName(closeBtn, "Close settings");
            A11y.Help(quitBtn, "Closes Slate completely. The panel goes until you start Slate again.");

            // Keyboard order follows the eye: the tab list (one stop, arrows move between tabs), the page, Quit, then Close.
            // The page keeps its own order (Local) so Tab walks it top to bottom before leaving.
            KeyboardNavigation.SetTabNavigation(tabHost, KeyboardNavigationMode.Once);
            KeyboardNavigation.SetDirectionalNavigation(tabHost, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetTabIndex(tabHost, 1);
            KeyboardNavigation.SetTabNavigation(main, KeyboardNavigationMode.Local);
            KeyboardNavigation.SetTabIndex(main, 2);
            KeyboardNavigation.SetTabIndex(quitBtn, 3);
            KeyboardNavigation.SetTabIndex(closeBtn, 4);
            KeyboardNavigation.SetTabNavigation(overlay, KeyboardNavigationMode.Cycle); // the picker is modal: Tab stays inside it
            AutomationProperties.SetName(tabHost, "Settings pages");
            A11y.MakeLive(toastText);
            announcer = A11y.LiveText();
            ((Grid)root).Children.Add(announcer);

            AddTab(tabHost, "apps", Glyph.Apps, "Apps");
            AddTab(tabHost, "tidy", Glyph.Broom, "Tidy desktop");
            AddTab(tabHost, "prefs", Glyph.Sliders, "Preferences");
            AddTab(tabHost, "keys", Glyph.Keyboard, "Shortcuts");
            AddTab(tabHost, "about", Glyph.Info, "About");

            toastTimer.Tick += (s, e) => { toastTimer.Stop(); toast.Visibility = Visibility.Collapsed; };
            Closing += (s, e) => { e.Cancel = true; Hide(); };
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible) return;
                Capture(false); // hidden mid-choice: Slate's shortcuts come back (a key button rebuilt on the next showing starts afresh)
                if (overlay.Visibility == Visibility.Visible && pickerClose != null) pickerClose(); // never leave a half-open picker behind
                main.Children.Clear();
                installed = null;
                SlateApp.Trim();
            };
            PreviewKeyDown += OnKey;
            overlay.MouseLeftButtonDown += (s, e) => { if (e.OriginalSource == overlay && pickerClose != null) pickerClose(); };
            Drop += OnDrop;
            SourceInitialized += (s, e) => RoundCorners();
            Store.Changed += () => { if (IsVisible) Refresh(); };
            ApplyWallpaper();
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        void RoundCorners()
        {
            try { int round = 2; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, sizeof(int)); } catch { }
        }

        public void ApplyWallpaper()
        {
            back.Background = Wallpaper.Blurred != null
                ? (Brush)new ImageBrush(Wallpaper.Blurred) { Stretch = Stretch.UniformToFill }
                : new SolidColorBrush(Color.FromRgb(0x0F, 0x12, 0x1B));
        }

        void AddTab(StackPanel hostPanel, string key, string glyph, string label)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var ic = Ui.Icon(glyph, 16);
            ic.Width = 20;
            sp.Children.Add(ic);
            sp.Children.Add(new TextBlock { Text = label, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var rb = new RadioButton { Style = Ui.Style("Tab"), Content = sp, GroupName = "tabs" };
            AutomationProperties.SetName(rb, label);
            rb.Checked += (s, e) => { if (current != key) ShowTab(key); };
            // Arrowing through the tab list opens each page as it lands, as tab lists do; a click already checks the tab. Only a
            // move from another tab counts: when the window is opened on a page, WPF hands focus back to whichever tab had it
            // last, and that must not take the window off the page it was asked for.
            rb.GotKeyboardFocus += (s, e) =>
            {
                var from = e.OldFocus as DependencyObject;
                if (A11y.FromKeyboard && rb.IsChecked != true && from != null && from != rb && hostPanel.IsAncestorOf(from)) rb.IsChecked = true;
            };
            tabs[key] = rb;
            hostPanel.Children.Add(rb);
        }

        public void ShowTab(string key)
        {
            if (!tabs.ContainsKey(key)) key = "apps";
            current = key;
            tabs[key].IsChecked = true;
            // If a tab was the window's last focus, make it this one, so activating the window lands on the open page's tab.
            var last = FocusManager.GetFocusedElement(this) as RadioButton;
            if (last != null && last != tabs[key] && tabs.ContainsValue(last)) FocusManager.SetFocusedElement(this, tabs[key]);
            // Tab into the list lands on the open page's tab, not the first one.
            A11y.TabOnce(tabs[key].Parent, tabs[key]);
            if (key == "tidy") Scan(false);
            Refresh();
        }

        void Refresh()
        {
            if (overlay.Visibility == Visibility.Visible) return; // the picker is open; redraw when it closes
            // A redraw throws the page's controls away. When the keyboard was in the page, put it back on the same control
            // (matched by its name and kind, else by position), so saving a setting never drops focus to nowhere.
            var was = Keyboard.FocusedElement as FrameworkElement;
            bool restore = IsActive && was != null && main.IsAncestorOf(was) && A11y.FromKeyboard;
            string wasName = restore ? AutomationProperties.GetName(was) : null;
            Type wasType = restore ? was.GetType() : null;
            int wasIndex = restore ? Focusables(main).IndexOf(was) : -1;
            main.Children.Clear();
            UIElement page;
            switch (current)
            {
                case "tidy": page = TidyPage(); break;
                case "prefs": page = PrefsPage(); break;
                case "keys": page = KeysPage(); break;
                case "about": page = AboutPage(); break;
                default: page = AppsPage(); break;
            }
            main.Children.Add(page);
            if (restore)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var all = Focusables(main);
                    var match = !string.IsNullOrEmpty(wasName) ? all.FirstOrDefault(f => f.GetType() == wasType && AutomationProperties.GetName(f) == wasName) : null;
                    if (match == null && all.Count > 0 && wasIndex >= 0) match = all[Math.Min(wasIndex, all.Count - 1)];
                    if (match != null) match.Focus();
                }), DispatcherPriority.Loaded);
        }

        // The page's keyboard stops in visual-tree order (which is the Tab order here: nothing sets a TabIndex inside a page).
        static List<FrameworkElement> Focusables(DependencyObject root)
        {
            var found = new List<FrameworkElement>();
            var stack = new Stack<DependencyObject>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var d = stack.Pop();
                var fe = d as FrameworkElement;
                if (fe != null && fe != root && fe.Focusable && fe.IsVisible && fe.IsEnabled && KeyboardNavigation.GetIsTabStop(fe)) found.Add(fe);
                if (!(d is Visual)) continue;
                int n = VisualTreeHelper.GetChildrenCount(d);
                for (int i = n - 1; i >= 0; i--) stack.Push(VisualTreeHelper.GetChild(d, i));
            }
            return found;
        }

        // Spoken through the window's hidden live text (key capture prompts, a shortcut's new state).
        public void Announce(string text) { A11y.Announce(announcer, text); }

        public void ShowToast(string message, bool error = false)
        {
            A11y.MakeLive(toastText, error);
            toastText.Text = message;
            A11y.Raise(toastText);
            toast.BorderBrush = Ui.Brush(error ? "Danger" : "LineStrong");
            toast.Visibility = Visibility.Visible;
            toastTimer.Stop();
            toastTimer.Interval = TimeSpan.FromSeconds(error ? 6 : 2.6);
            toastTimer.Start();
        }

        static string Plural(int n, string one) { return n + " " + one + (n == 1 ? "" : "s"); }

        /* ---------- layout helpers (public: feature files build their Settings rows with them) ---------- */
        public static UIElement Head(string title, string sub, params UIElement[] actions)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel();
            left.Children.Add(new TextBlock { Text = title, FontFamily = (FontFamily)Ui.Res("Display"), FontSize = 34, FontWeight = FontWeights.Bold });
            left.Children.Add(new TextBlock { Text = sub, Foreground = Ui.Brush("Ink2"), TextWrapping = TextWrapping.Wrap, MaxWidth = 500, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(1, 4, 0, 0) });
            grid.Children.Add(left);
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 0, 0) };
            foreach (var a in actions) { WindowChrome.SetIsHitTestVisibleInChrome((IInputElement)a, true); right.Children.Add(a); }
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
            return grid;
        }

        public static Border Card(UIElement child, double minHeight = 58)
        {
            return new Border { CornerRadius = new CornerRadius(16), Background = Ui.Brush("Fill"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 6), MinHeight = minHeight, Child = child };
        }

        public static Border SetRow(string glyph, string title, string desc, UIElement control, out TextBlock descBlock, double minHeight = 58)
        {
            var grid = new Grid { Margin = new Thickness(8, 6, 14, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (glyph != null)
            {
                var t = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(12), Background = Ui.Brush("Sunk"), Child = Ui.Icon(glyph, 16, "Ink2"), Margin = new Thickness(0, 0, 12, 0) };
                grid.Children.Add(t);
            }
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(glyph == null ? 8 : 0, 0, 14, 0) };
            var titleBlock = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold };
            text.Children.Add(titleBlock);
            descBlock = new TextBlock { Text = desc, Foreground = Ui.Brush("Ink2"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
            text.Children.Add(descBlock);
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            if (control != null)
            {
                ((FrameworkElement)control).VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(control, 2);
                grid.Children.Add(control);
                A11y.LabelRow(control, titleBlock, desc); // the row's words become the control's spoken name and help
            }
            return Card(grid, minHeight);
        }

        public static Border SetRow(string glyph, string title, string desc, UIElement control, double minHeight = 58)
        {
            TextBlock unused;
            return SetRow(glyph, title, desc, control, out unused, minHeight);
        }

        public static Button Pill(string style, string text, string glyph, Action onClick)
        {
            object content = text;
            if (glyph != null)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(Ui.Icon(glyph, 13));
                if (!string.IsNullOrEmpty(text)) sp.Children.Add(new TextBlock { Text = text, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                content = sp;
            }
            var b = new Button { Style = Ui.Style(style), Content = content };
            b.Click += (s, e) => onClick();
            return b;
        }

        public static CheckBox Switch(bool on, Action<bool> changed)
        {
            var c = new CheckBox { Style = Ui.Style("Switch"), IsChecked = on };
            c.Click += (s, e) => changed(c.IsChecked == true);
            return c;
        }

        // Applies a settings change with all its side effects; a refusal (a shortcut Windows will not give) shows as a toast.
        public void SaveSettings(Action<Settings> change)
        {
            try { SlateApp.ChangeSettings(change); }
            catch (Exception ex) { ShowToast(ex.Message, true); }
        }

        /* ---------- Apps ---------- */
        UIElement AppsPage()
        {
            var st = Store.Current;
            int shown = st.Apps.Count(a => !a.Hidden);
            string sub = st.Apps.Count == 0 ? "Nothing here yet."
                : Plural(shown, "item") + " in your panel" + (shown < st.Apps.Count ? ", " + (st.Apps.Count - shown) + " hidden." : ".");

            // Split button: "Add apps" and, cut from the same pill, a toggle that drops a menu right underneath.
            var add = Pill("PillLeft", "Add apps", Glyph.Add, OpenPicker);
            var more = Pill("PillRight", "", Glyph.Chevron, () => { });
            more.Margin = new Thickness(3, 0, 0, 0);
            more.ToolTip = "More ways to add";
            AutomationProperties.SetName(more, "More ways to add");
            AutomationProperties.SetName(add, "Add apps");
            A11y.Help(add, "Choose from the apps installed on this PC.");
            var menu = new ContextMenu { PlacementTarget = more, Placement = PlacementMode.Bottom, HorizontalOffset = -150, VerticalOffset = 4 };
            // Filled on each click, so feature files (Ext.AddMenu) and the group presets are always current.
            more.Click += (s, e) =>
            {
                menu.Items.Clear();
                menu.Items.Add(Ui.MenuItem(Glyph.Page, "Browse for an app, document or shortcut", Browse));
                menu.Items.Add(Ui.MenuItem(Glyph.Desktop, "Sweep in desktop shortcuts", () => ShowTab("tidy")));
                menu.Items.Add(Ui.MenuItem(Glyph.Folder, "Add a folder from this PC", () =>
                {
                    using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose a folder to keep in your panel" })
                        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) AddPaths(new[] { dlg.SelectedPath });
                }));
                foreach (var f in Ext.AddMenu.ToList())
                {
                    MenuItem mi = null;
                    Ext.Safely("add menu", () => mi = f(this));
                    if (mi != null) menu.Items.Add(mi);
                }
                menu.Items.Add(GroupSubmenu());
                menu.IsOpen = true;
            };

            var page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition());
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.Children.Add(Head("Apps", sub, add, more));

            // group chips
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            foreach (var g in st.Groups)
            {
                var group = g;
                var box = new TextBox { Style = Ui.Style("InlineBox"), Text = g.Name, MaxLength = 24, Height = 28, Padding = new Thickness(6, 0, 6, 0), MinWidth = 40, FontSize = 12.5 };
                Action commit = () => { var n = box.Text.Trim(); if (n.Length == 0) { box.Text = group.Name; return; } if (n != group.Name) { group.Name = n; Dispatcher.BeginInvoke(new Action(Store.Commit), DispatcherPriority.Background); } }; // deferred so the click that ended the edit still lands
                box.LostKeyboardFocus += (s, e) => commit();
                box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Keyboard.ClearFocus(); e.Handled = true; } };
                AutomationProperties.SetName(box, "Name of group " + g.Name); // one name per chip: a reader tells them apart, and a redraw finds the moved one
                A11y.Help(box, "Type to rename the group. Alt+Left and Alt+Right move it.");
                // The keyboard's way to reorder (the grip is mouse-only): Alt+Left or Alt+Right swaps the group with its neighbour.
                box.PreviewKeyDown += (s, e) =>
                {
                    if (e.Key != Key.System || (e.SystemKey != Key.Left && e.SystemKey != Key.Right)) return;
                    var list = Store.Current.Groups;
                    int i = list.IndexOf(group), j = i + (e.SystemKey == Key.Left ? -1 : 1);
                    e.Handled = true;
                    if (i < 0 || j < 0 || j >= list.Count) return;
                    commit();
                    AutomationProperties.SetName(box, "Name of group " + group.Name); // a rename just committed: the redraw looks for the new name
                    list[i] = list[j]; list[j] = group;
                    Store.Commit();
                    Announce(group.Name + ", moved to " + A11y.Of(j, list.Count));
                };
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                var chipGrip = new Border { Background = Brushes.Transparent, Width = 16, Cursor = Cursors.SizeAll, ToolTip = "Drag to reorder groups", Child = Ui.Icon(Glyph.Grip, 11, "Ink3") };
                sp.Children.Add(chipGrip);
                sp.Children.Add(box);
                if (g.Id != "apps")
                {
                    var del = Pill("IconButton", "", Glyph.Close, () => { Store.Current.Groups.Remove(group); Store.Commit(); });
                    del.Width = 22; del.Height = 22; del.FontSize = 8; del.ToolTip = "Delete group (its items go back to the loose list)";
                    AutomationProperties.SetName(del, "Delete group " + g.Name);
                    A11y.Help(del, "Its items go back to the loose list.");
                    del.Margin = new Thickness(0, 0, 3, 0);
                    sp.Children.Add(del);
                }
                var chip = new Border { CornerRadius = new CornerRadius(15), Height = 30, Background = Ui.Brush("Fill"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(4, 0, 0, 0), Child = sp, Tag = group };
                chipGrip.MouseLeftButtonDown += (s, e) => StartChipDrag(chip, chips, e);
                chips.Children.Add(chip);
            }
            var newGroup = Pill("PillQuiet", "Group", Glyph.Add, () => { });
            newGroup.Height = 30;
            AutomationProperties.SetName(newGroup, "New group");
            var groupMenu = new ContextMenu { PlacementTarget = newGroup, Placement = PlacementMode.Bottom, VerticalOffset = 4 };
            newGroup.Click += (s, e) =>
            {
                groupMenu.Items.Clear();
                foreach (var mi in GroupPresets.Items(false, (g, custom) => { if (current != "apps") ShowTab("apps"); })) groupMenu.Items.Add(mi);
                groupMenu.IsOpen = true;
            };
            chips.Children.Add(newGroup);
            Grid.SetRow(chips, 1);
            page.Children.Add(chips);

            if (st.Apps.Count == 0)
            {
                var blank = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 360 };
                blank.Children.Add(new TextBlock { Text = "Your panel is empty", FontFamily = (FontFamily)Ui.Res("Display"), FontSize = 22, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center });
                blank.Children.Add(new TextBlock { Text = "Add apps you have installed, or let Slate sweep in the shortcuts sitting on your desktop.", Foreground = Ui.Brush("Ink2"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 14) });
                var go = Pill("PillPrimary", "Tidy my desktop", Glyph.Broom, () => ShowTab("tidy"));
                go.HorizontalAlignment = HorizontalAlignment.Center;
                blank.Children.Add(go);
                Grid.SetRow(blank, 2);
                page.Children.Add(blank);
            }
            else
            {
                var listPanel = new StackPanel { Background = Brushes.Transparent };
                var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listPanel, Focusable = false, Padding = new Thickness(0, 0, 8, 0) };
                foreach (var app in st.Apps) listPanel.Children.Add(AppRow(app, listPanel));
                sv.Loaded += (s, e) => sv.ScrollToVerticalOffset(appsScroll);
                sv.ScrollChanged += (s, e) => { if (sv.IsLoaded) appsScroll = sv.VerticalOffset; };
                Grid.SetRow(sv, 2);
                page.Children.Add(sv);
            }
            var hint = new TextBlock { Text = "A group shows in the panel as one icon that opens to its members. Drag a handle to reorder apps or groups, or drop apps and documents anywhere on this window.", Foreground = Ui.Brush("Ink3"), FontSize = 12, Margin = new Thickness(0, 8, 0, 6) };
            Grid.SetRow(hint, 3);
            page.Children.Add(hint);
            return page;
        }

        UIElement AppRow(AppEntry app, StackPanel listPanel)
        {
            var grid = new Grid { Height = 54 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var grip = new Border { Background = Brushes.Transparent, Cursor = Cursors.SizeNS, ToolTip = "Drag to reorder", Child = Ui.Icon(Glyph.Grip, 14, "Ink3") };
            grid.Children.Add(grip);

            var tile = Ui.AppTile(Shell.LoadIcon(app), app.Name);
            tile.Opacity = app.Hidden ? 0.4 : 1;
            Grid.SetColumn(tile, 1);
            grid.Children.Add(tile);

            var name = new TextBox { Style = Ui.Style("InlineBox"), Text = app.Name, MaxLength = 60, Margin = new Thickness(2, 0, 10, 0), FontSize = 14, Opacity = app.Hidden ? 0.5 : 1 };
            Action commit = () => { var n = name.Text.Trim(); if (n.Length == 0) { name.Text = app.Name; return; } if (n != app.Name) { app.Name = n; Dispatcher.BeginInvoke(new Action(Store.Commit), DispatcherPriority.Background); } };
            name.LostKeyboardFocus += (s, e) => commit();
            name.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Keyboard.ClearFocus(); e.Handled = true; } };
            AutomationProperties.SetName(name, "Name of " + app.Name + (app.Hidden ? ", hidden" : ""));
            A11y.Help(name, "Type to rename. Alt+Up and Alt+Down move it in the list.");
            // The keyboard's way to reorder (the grip is mouse-only): Alt+Up or Alt+Down swaps the item with its neighbour.
            name.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.System || (e.SystemKey != Key.Up && e.SystemKey != Key.Down)) return;
                var list = Store.Current.Apps;
                int i = list.IndexOf(app), j = i + (e.SystemKey == Key.Up ? -1 : 1);
                e.Handled = true;
                if (i < 0 || j < 0 || j >= list.Count) return;
                commit();
                AutomationProperties.SetName(name, "Name of " + app.Name + (app.Hidden ? ", hidden" : "")); // a rename just committed: the redraw looks for the new name
                list[i] = list[j]; list[j] = app;
                Store.Commit();
                Announce(app.Name + ", moved to " + A11y.Of(j, list.Count));
            };
            Grid.SetColumn(name, 2);
            grid.Children.Add(name);

            var groups = Store.Current.Groups;
            if (groups.Count > 1)
            {
                var g = groups.FirstOrDefault(x => x.Id == app.GroupId) ?? groups[0];
                var gb = Pill("Pill", g.Name, null, () => { });
                gb.Height = 30; gb.FontSize = 12.5; gb.FontWeight = FontWeights.Normal; gb.Foreground = Ui.Brush("Ink2"); gb.Margin = new Thickness(0, 0, 6, 0); gb.MaxWidth = 150;
                var menu = new ContextMenu { PlacementTarget = gb, Placement = PlacementMode.Bottom, VerticalOffset = 2 };
                foreach (var x in groups)
                {
                    if (GroupMembers.IsSmart(x)) continue; // smart groups fill themselves; nothing can be put in one
                    var target = x;
                    menu.Items.Add(Ui.MenuItem(target.Id == app.GroupId ? Glyph.Check : "", target.Name, () => { app.GroupId = target.Id; Store.Commit(); }));
                }
                gb.Click += (s, e) => { menu.IsOpen = true; };
                AutomationProperties.SetName(gb, "Group: " + g.Name);
                A11y.Help(gb, "Choose which group " + app.Name + " sits in.");
                Grid.SetColumn(gb, 3);
                grid.Children.Add(gb);
            }

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };
            var eye = Pill("IconButton", "", app.Hidden ? Glyph.EyeOff : Glyph.Eye, () => { app.Hidden = !app.Hidden; Store.Commit(); });
            eye.ToolTip = app.Hidden ? "Show in panel" : "Hide from panel";
            var del = Pill("IconButton", "", Glyph.Delete, () => { Organiser.RemoveApp(app); ShowToast("Removed " + app.Name + "."); });
            del.ToolTip = "Remove from Slate";
            AutomationProperties.SetName(eye, app.Hidden ? "Show " + app.Name + " in panel" : "Hide " + app.Name + " from panel");
            AutomationProperties.SetName(del, "Remove " + app.Name + " from Slate");
            buttons.Children.Add(eye);
            buttons.Children.Add(del);
            Grid.SetColumn(buttons, 4);
            grid.Children.Add(buttons);

            var card = Card(grid, 54);
            card.Tag = app;
            grip.MouseLeftButtonDown += (s, e) => StartDrag(card, listPanel, e);
            return card;
        }

        // Groups reorder the same way as apps: drag a chip by its grip and it swaps places as it passes its neighbours.
        // The order here is the order the groups appear in the panel ("Apps" is where the loose items sit).
        void StartChipDrag(Border chip, WrapPanel panel, MouseButtonEventArgs e)
        {
            e.Handled = true;
            Keyboard.ClearFocus();
            chip.BorderBrush = (Brush)Ui.Res("Accent");
            bool moved = false, finished = false;
            MouseEventHandler move = null, lost = null;
            MouseButtonEventHandler up = null;
            Action finish = () =>
            {
                if (finished) return;
                finished = true;
                panel.MouseMove -= move;
                panel.MouseLeftButtonUp -= up;
                panel.LostMouseCapture -= lost;
                panel.ReleaseMouseCapture();
                chip.BorderBrush = Ui.Brush("Line");
                if (!moved) return;
                var order = panel.Children.OfType<Border>().Select(b => b.Tag as Group).Where(g => g != null).ToList();
                var rest = Store.Current.Groups.Where(g => !order.Contains(g)).ToList();
                Store.Current.Groups = order.Concat(rest).ToList();
                Store.Commit();
            };
            move = (s, ev) =>
            {
                if (ev.LeftButton != MouseButtonState.Pressed) { finish(); return; }
                var p = ev.GetPosition(panel);
                int from = panel.Children.IndexOf(chip);
                if (from < 0) { finish(); return; }
                for (int i = 0; i < panel.Children.Count; i++)
                {
                    var other = panel.Children[i] as Border;
                    if (other == null || other == chip || !(other.Tag is Group)) continue;
                    var at = other.TranslatePoint(new Point(0, 0), panel);
                    if (p.X >= at.X && p.X <= at.X + other.ActualWidth && p.Y >= at.Y && p.Y <= at.Y + other.ActualHeight)
                    {
                        // swap only once the pointer is past the neighbour's middle, so chips of different widths do not flip back and forth
                        bool pastMiddle = i > from ? p.X > at.X + other.ActualWidth / 2 : p.X < at.X + other.ActualWidth / 2;
                        if (pastMiddle) { panel.Children.RemoveAt(from); panel.Children.Insert(i, chip); moved = true; }
                        break;
                    }
                }
            };
            up = (s, ev) => finish();
            lost = (s, ev) => { if (ev.OriginalSource == panel) finish(); };
            panel.MouseMove += move;
            panel.MouseLeftButtonUp += up;
            panel.LostMouseCapture += lost;
            panel.CaptureMouse();
        }

        // Reorder by dragging the handle: the row swaps places live as the pointer passes its neighbours.
        void StartDrag(Border card, StackPanel panel, MouseButtonEventArgs e)
        {
            e.Handled = true;
            card.BorderBrush = (Brush)Ui.Res("Accent");
            bool moved = false, finished = false;
            double step = Math.Max(1, card.ActualHeight + card.Margin.Top + card.Margin.Bottom); // the real row pitch
            MouseEventHandler move = null, lost = null;
            MouseButtonEventHandler up = null;
            Action finish = () =>
            {
                if (finished) return;
                finished = true;
                panel.MouseMove -= move;
                panel.MouseLeftButtonUp -= up;
                panel.LostMouseCapture -= lost;
                panel.ReleaseMouseCapture();
                card.BorderBrush = Ui.Brush("Line");
                if (!moved) return;
                var order = panel.Children.OfType<Border>().Select(b => b.Tag as AppEntry).Where(a => a != null).ToList();
                var rest = Store.Current.Apps.Where(a => !order.Contains(a)).ToList();
                Store.Current.Apps = order.Concat(rest).ToList();
                Store.Commit();
            };
            move = (s, ev) =>
            {
                if (ev.LeftButton != MouseButtonState.Pressed) { finish(); return; }
                double y = ev.GetPosition(panel).Y;
                int from = panel.Children.IndexOf(card);
                if (from < 0) { finish(); return; }
                int to = Math.Max(0, Math.Min(panel.Children.Count - 1, (int)(y / step)));
                if (to != from) { panel.Children.RemoveAt(from); panel.Children.Insert(to, card); moved = true; }
            };
            up = (s, ev) => finish();
            lost = (s, ev) => { if (ev.OriginalSource == panel) finish(); }; // Alt+Tab or another window taking the mouse ends the drag cleanly
            panel.MouseMove += move;
            panel.MouseLeftButtonUp += up;
            panel.LostMouseCapture += lost;
            panel.CaptureMouse();
        }

        // "New group" with the presets (feature B) as a submenu; the stub offers only "Custom name".
        MenuItem GroupSubmenu()
        {
            var sub = new MenuItem { Header = "New group", Icon = Ui.Icon(Glyph.Tag, 15, "Ink2") };
            foreach (var mi in GroupPresets.Items(false, (g, custom) => { if (current != "apps") ShowTab("apps"); })) sub.Items.Add(mi);
            return sub;
        }

        void Browse()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Add to Slate", Multiselect = true, DereferenceLinks = false,
                Filter = "Apps and shortcuts|*.exe;*.lnk;*.url;*.bat;*.cmd;*.appref-ms|All files|*.*",
            };
            if (dlg.ShowDialog(this) == true) AddPaths(dlg.FileNames);
        }

        void AddPaths(IEnumerable<string> paths)
        {
            var items = paths.Where(p => File.Exists(p) || Directory.Exists(p))
                             .Select(p => Tuple.Create(Shell.IsShortcut(p) ? "lnk" : "file", p, (string)null)).ToList();
            int added = Organiser.AddApps(items, "manual");
            ShowToast(added > 0 ? "Added " + Plural(added, "app") + "." : "Already in your panel.");
            if (current != "apps") ShowTab("apps");
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            // Drops (feature) understands links and shortcuts from browsers; the stub accepts nothing, so files go the 0.3 way.
            if (Drops.CanAccept(e.Data))
            {
                int n = Drops.Accept(e.Data, "apps");
                ShowToast(n > 0 ? "Added " + Plural(n, "item") + "." : "Already in your panel.");
                if (current != "apps") ShowTab("apps");
                return;
            }
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0) AddPaths(files);
        }

        /* ---------- installed apps picker ---------- */
        void OpenPicker()
        {
            try
            {
                if (installed == null)
                {
                    Mouse.OverrideCursor = Cursors.Wait;
                    installed = Shell.InstalledApps();
                }
            }
            catch (Exception ex) { ShowToast("Slate could not read the list of installed apps: " + ex.Message, true); return; }
            finally { Mouse.OverrideCursor = null; }

            int generation = ++IconWorker.Generation;
            var picked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var have = new HashSet<string>(Store.Current.Apps.Where(a => a.Kind == "aumid").Select(a => a.Target), StringComparer.OrdinalIgnoreCase);
            var haveNames = new HashSet<string>(Store.Current.Apps.Select(a => a.Name), StringComparer.CurrentCultureIgnoreCase);
            var iconCache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

            var search = new TextBox { Style = Ui.Style("Box"), Tag = "Search installed apps", Height = 38 };
            var wrap = new WrapPanel();
            var count = new TextBlock { Foreground = Ui.Brush("Ink2"), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            Button addBtn = null;
            Action close = () => { IconWorker.Generation++; overlay.Visibility = Visibility.Collapsed; overlay.Children.Clear(); Refresh(); };
            Action foot = () =>
            {
                addBtn.IsEnabled = picked.Count > 0;
                addBtn.Content = picked.Count > 0 ? "Add " + Plural(picked.Count, "app") : "Add";
                count.Text = picked.Count > 0 ? picked.Count + " selected" : "Pick the apps you want in your panel.";
            };
            addBtn = Pill("PillPrimary", "Add", null, () =>
            {
                var items = installed.Where(a => picked.Contains(a.Aumid)).Select(a => Tuple.Create("aumid", a.Aumid, a.Name)).ToList();
                close();
                Mouse.OverrideCursor = Cursors.Wait;
                int added;
                try { added = Organiser.AddApps(items, "installed"); } finally { Mouse.OverrideCursor = null; }
                ShowToast("Added " + Plural(added, "app") + ".");
            });

            Action fill = () =>
            {
                wrap.Children.Clear();
                var term = search.Text.Trim();
                foreach (var a in installed.Where(a => term.Length == 0 || a.Name.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0))
                {
                    var appRef = a;
                    bool already = have.Contains(a.Aumid) || haveNames.Contains(a.Name);
                    var img = new Image { Width = 28, Height = 28 };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    var holder = new Grid { Width = 44, Height = 44 };
                    holder.Children.Add(img);
                    var row = new StackPanel { Orientation = Orientation.Horizontal };
                    row.Children.Add(holder);
                    row.Children.Add(new TextBlock { Text = a.Name, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 200 });
                    var tb = new ToggleButton { Style = Ui.Style("Pick"), Content = row, Width = 300, IsChecked = picked.Contains(a.Aumid), IsEnabled = !already, ToolTip = already ? a.Name + " (already in your panel)" : a.Name, HorizontalContentAlignment = HorizontalAlignment.Left };
                    tb.Click += (s, e) => { if (tb.IsChecked == true) picked.Add(appRef.Aumid); else picked.Remove(appRef.Aumid); foot(); };
                    AutomationProperties.SetName(tb, already ? a.Name + ", already in your panel" : a.Name);
                    wrap.Children.Add(tb);

                    ImageSource cached;
                    if (iconCache.TryGetValue(a.Aumid, out cached)) img.Source = cached;
                    else IconWorker.Post(() =>
                    {
                        if (generation != IconWorker.Generation) return;
                        var bmp = Shell.IconFor("aumid", appRef.Aumid, 48);
                        if (bmp == null) return;
                        Dispatcher.BeginInvoke(new Action(() => { iconCache[appRef.Aumid] = bmp; img.Source = bmp; }), DispatcherPriority.Background);
                    });
                }
                if (wrap.Children.Count == 0) wrap.Children.Add(new TextBlock { Text = "No installed app matches that.", Foreground = Ui.Brush("Ink2"), Margin = new Thickness(12, 30, 0, 0) });
            };
            search.TextChanged += (s, e) => fill();
            AutomationProperties.SetName(search, "Search installed apps");
            A11y.Help(search, "Type to filter. Tab moves to the list; arrows move through it and Space picks an app. Escape cancels.");
            // The list is one Tab stop (arrows move inside it), so Tab goes search, list, Cancel, Add rather than through every app.
            KeyboardNavigation.SetTabNavigation(wrap, KeyboardNavigationMode.Once);
            AutomationProperties.SetName(wrap, "Installed apps");
            A11y.MakeLive(count);
            // Closed from the keyboard: the focus goes back to the Add apps button rather than into the hidden sheet.
            var closeInner = close;
            close = () =>
            {
                bool kb = overlay.IsKeyboardFocusWithin;
                closeInner();
                if (kb) Dispatcher.BeginInvoke(new Action(() =>
                {
                    var to = Focusables(main).FirstOrDefault(f => AutomationProperties.GetName(f) == "Add apps");
                    if (to != null) to.Focus();
                }), DispatcherPriority.Loaded);
            };

            var sheet = new Grid { Width = 660, Height = 530 };
            sheet.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sheet.RowDefinitions.Add(new RowDefinition());
            sheet.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var headGrid = new Grid { Margin = new Thickness(24, 20, 22, 12) };
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition());
            headGrid.Children.Add(new TextBlock { Text = "Add apps", FontFamily = (FontFamily)Ui.Res("Display"), FontSize = 22, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) });
            Grid.SetColumn(search, 1);
            headGrid.Children.Add(search);
            sheet.Children.Add(headGrid);
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = wrap, Focusable = false, Margin = new Thickness(18, 0, 10, 0) };
            Grid.SetRow(sv, 1);
            sheet.Children.Add(sv);
            var footGrid = new DockPanel { Margin = new Thickness(24, 12, 18, 16), LastChildFill = true };
            DockPanel.SetDock(addBtn, Dock.Right);
            var cancel = Pill("PillQuiet", "Cancel", null, close);
            DockPanel.SetDock(cancel, Dock.Right);
            footGrid.Children.Add(addBtn);
            footGrid.Children.Add(cancel);
            footGrid.Children.Add(count);
            Grid.SetRow(footGrid, 2);
            sheet.Children.Add(footGrid);

            var frame = new Border { CornerRadius = new CornerRadius(26), Background = new SolidColorBrush(Color.FromArgb(0xFA, 0x18, 0x1C, 0x28)), BorderBrush = Ui.Brush("LineStrong"), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = sheet };
            overlay.Children.Clear();
            overlay.Children.Add(frame);
            overlay.Visibility = Visibility.Visible;
            pickerClose = close;
            foot();
            fill();
            search.Focus();
        }
        Action pickerClose;

        public void DebugPicker() { OpenPicker(); }
        public void DebugTidy() { Scan(false); if (plan != null) Report(Organiser.Apply(plan), "filed away"); Scan(true); }

        /* ---------- Tidy ---------- */
        void Scan(bool refresh)
        {
            try { plan = Organiser.Plan(); }
            catch (Exception ex) { plan = null; bannerText = ex.Message; bannerError = true; }
            if (refresh) Refresh();
        }

        void Report(TidyResult r, string movedVerb)
        {
            var parts = new List<string>();
            if (r.Imported > 0) parts.Add(Plural(r.Imported, "shortcut") + " moved into your panel");
            if (r.Moved > 0) parts.Add(Plural(r.Moved, "item") + " " + movedVerb);
            if (r.Restored > 0) parts.Add(Plural(r.Restored, "item") + " put back on the desktop");
            var text = parts.Count > 0 ? string.Join(", ", parts) + "." : "Nothing needed doing.";
            if (r.Errors.Count > 0) text += "\n" + string.Join("\n", r.Errors.Take(3)) + (r.Errors.Count > 3 ? "\nand " + (r.Errors.Count - 3) + " more." : "");
            bannerText = text;
            bannerError = r.Errors.Count > 0;
            Announce(text); // the banner is redrawn with the page, so its news is spoken once here
        }

        UIElement TidyPage()
        {
            int todo = plan == null ? 0 : plan.ImportCount + plan.MoveCount;
            var go = Pill("PillPrimary", todo > 0 ? "Tidy " + Plural(todo, "item") : "Tidy desktop", Glyph.Broom, () =>
            {
                Mouse.OverrideCursor = Cursors.Wait;
                try
                {
                    // Apply exactly what was previewed. Anything that has gone since the scan is skipped.
                    if (plan != null) Report(Organiser.Apply(plan), "filed away");
                }
                catch (Exception ex) { bannerText = ex.Message; bannerError = true; }
                finally { Mouse.OverrideCursor = null; }
                Scan(true);
            });
            go.IsEnabled = todo > 0;
            go.Margin = new Thickness(6, 0, 0, 0);
            var rescan = Pill("PillQuiet", "Rescan", null, () => { bannerText = null; Scan(true); });

            var page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { MinHeight = 60 });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.Children.Add(Head("Tidy desktop", "Shortcuts move into your panel. Files and folders are filed away. Nothing is ever deleted, and every tidy can be undone.", rescan, go));

            var stats = new UniformGrid { Columns = 3, Margin = new Thickness(-3, 0, -3, 2) };
            stats.Children.Add(Stat(plan == null ? 0 : plan.ImportCount, "shortcuts into your panel"));
            stats.Children.Add(Stat(plan == null ? 0 : plan.MoveCount, "files and folders filed away"));
            stats.Children.Add(Stat(plan == null ? 0 : plan.SkipCount, "left alone"));
            Grid.SetRow(stats, 1);
            page.Children.Add(stats);

            // banner: last result, plus the administrator step for the shared desktop when it applies
            var leftovers = Organiser.PublicLeftovers();
            string text = bannerText;
            bool admin = leftovers.Count > 0;
            if (admin)
            {
                string note = Plural(leftovers.Count, "shortcut") + " on the shared (all users) desktop " + (leftovers.Count == 1 ? "is" : "are") + " already in your panel, but Windows needs administrator approval to take " + (leftovers.Count == 1 ? "it" : "them") + " off the desktop.";
                text = string.IsNullOrEmpty(text) ? note : text + "\n" + note;
            }
            if (!string.IsNullOrEmpty(text))
            {
                var dock = new DockPanel { Margin = new Thickness(16, 9, 10, 9) };
                if (admin)
                {
                    var approve = Pill("PillPrimary", "Approve and move", Glyph.Shield, () =>
                    {
                        try { Report(Organiser.MovePublicWithAdmin(), "moved off the shared desktop"); }
                        catch (Exception ex) { bannerText = ex.Message; bannerError = true; }
                        Scan(true);
                    });
                    approve.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(approve, Dock.Right);
                    dock.Children.Add(approve);
                }
                else
                {
                    var dismiss = Pill("IconButton", "", Glyph.Close, () => { bannerText = null; Refresh(); });
                    dismiss.FontSize = 9;
                    AutomationProperties.SetName(dismiss, "Dismiss");
                    DockPanel.SetDock(dismiss, Dock.Right);
                    dock.Children.Add(dismiss);
                }
                dock.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
                var accent = bannerError && !admin ? ((SolidColorBrush)Ui.Brush("Danger")).Color : ((SolidColorBrush)Ui.Res("Accent")).Color;
                var banner = new Border { CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 4, 0, 2), Background = new SolidColorBrush(Color.FromArgb(0x26, accent.R, accent.G, accent.B)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x73, accent.R, accent.G, accent.B)), BorderThickness = new Thickness(1), Child = dock };
                Grid.SetRow(banner, 2);
                page.Children.Add(banner);
            }

            // plan preview
            var listPanel = new StackPanel();
            if (plan == null || plan.Items.Count == 0 || todo == 0 && plan.SkipCount == 0)
            {
                listPanel.Children.Add(new TextBlock { Text = "Your desktop is clear", FontFamily = (FontFamily)Ui.Res("Display"), FontSize = 20, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 2) });
                listPanel.Children.Add(new TextBlock { Text = "There is nothing to put away.", Foreground = Ui.Brush("Ink2"), HorizontalAlignment = HorizontalAlignment.Center });
            }
            else
            {
                var order = new Dictionary<string, int> { { "import", 0 }, { "move", 1 }, { "skip", 2 } };
                foreach (var it in plan.Items.OrderBy(i => order[i.Action]))
                {
                    var row = new DockPanel { Margin = new Thickness(12, 0, 10, 0), Opacity = it.Action == "skip" ? 0.5 : 1 };
                    var tag = new Border { CornerRadius = new CornerRadius(10), Background = Ui.Brush("Sunk"), Padding = new Thickness(8, 2, 8, 3), VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = (it.Action == "import" ? "Panel" : it.Action == "move" ? (it.Category ?? "Files") : "Skip").ToUpper(), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = it.Action == "import" ? (Brush)Ui.Res("Accent") : Ui.Brush("Ink2") } };
                    DockPanel.SetDock(tag, Dock.Right);
                    row.Children.Add(tag);
                    string detail = it.Action == "skip" ? it.Reason : it.Location == "public" ? "shared desktop" : null;
                    if (detail != null)
                    {
                        var d = new TextBlock { Text = detail, Foreground = Ui.Brush("Ink3"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                        DockPanel.SetDock(d, Dock.Right);
                        row.Children.Add(d);
                    }
                    var ic = Ui.Icon(it.Action == "import" ? Glyph.Apps : it.Action == "skip" ? Glyph.EyeOff : it.Category == "Folders" ? Glyph.Folder : Glyph.Page, 14, "Ink3");
                    ic.Margin = new Thickness(0, 0, 10, 0);
                    row.Children.Add(ic);
                    var shownName = Shell.IsShortcut(it.Name) ? Path.GetFileNameWithoutExtension(it.Name) : it.Name;
                    row.Children.Add(new TextBlock { Text = shownName, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                    var card = Card(row, 38);
                    card.CornerRadius = new CornerRadius(12);
                    card.Margin = new Thickness(0, 0, 0, 4);
                    card.ToolTip = it.Dest != null ? it.Source + "\nto " + it.Dest : it.Source;
                    listPanel.Children.Add(card);
                }
            }
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listPanel, Focusable = false, Padding = new Thickness(0, 0, 8, 0), Margin = new Thickness(0, 4, 0, 6) };
            Grid.SetRow(sv, 3);
            page.Children.Add(sv);

            // options
            var s = Store.Current.Settings;
            var rows = new StackPanel();
            rows.Children.Add(SetRow(Glyph.Folder, "Files go to", s.ArchiveDir, Pill("Pill", "Change", null, () =>
            {
                using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose where Slate files things from your desktop", SelectedPath = Directory.Exists(s.ArchiveDir) ? s.ArchiveDir : "" })
                {
                    if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                    var dir = dlg.SelectedPath;
                    if (Paths.IsInside(dir, Paths.UserDesktop) || Paths.Full(dir).Equals(Paths.UserDesktop, StringComparison.OrdinalIgnoreCase)) { ShowToast("That folder is on the desktop itself. Choose a folder somewhere else.", true); return; }
                    bannerText = null;
                    SaveSettings(x => x.ArchiveDir = dir);
                    Scan(true);
                }
            }), 48));

            var last = Organiser.LastUndoable();
            DateTime at;
            string lastText = last == null ? "Nothing to undo."
                : (DateTime.TryParse(last.At, out at) ? at.ToString("d MMM yyyy, h:mm tt") : "Recently") + ", " + Plural(Organiser.UndoableCount(last), "item") + " put away.";
            var undo = Pill("Pill", "Undo", null, () =>
            {
                Mouse.OverrideCursor = Cursors.Wait;
                try { Report(Organiser.UndoLast(), ""); }
                catch (Exception ex) { bannerText = ex.Message; bannerError = true; }
                finally { Mouse.OverrideCursor = null; }
                Scan(true);
            });
            undo.IsEnabled = last != null;
            rows.Children.Add(SetRow(Glyph.Undo, "Last tidy", lastText, undo, 48));
            rows.Children.Add(SetRow(Glyph.Broom, "Keep it clear automatically", "Anything new that lands on the desktop is put away a few seconds later.", Switch(s.AutoTidy, v => SaveSettings(x => x.AutoTidy = v)), 48));
            rows.Children.Add(SetRow(Glyph.EyeOff, "Hide desktop icons", "Uses the Windows \"Show desktop icons\" switch, so even items Slate may not move stay out of sight.", Switch(s.HideDesktopIcons, v => SaveSettings(x => x.HideDesktopIcons = v)), 48));
            Grid.SetRow(rows, 4);
            page.Children.Add(rows);
            return page;
        }

        static UIElement Stat(int n, string label)
        {
            var sp = new StackPanel { Margin = new Thickness(16, 9, 16, 11) };
            sp.Children.Add(new TextBlock { Text = n.ToString(), FontFamily = (FontFamily)Ui.Res("Display"), FontSize = 30, FontWeight = FontWeights.Bold });
            sp.Children.Add(new TextBlock { Text = label, Foreground = Ui.Brush("Ink2"), FontSize = 12 });
            var c = Card(sp, 0);
            c.Margin = new Thickness(3, 0, 3, 6);
            return c;
        }

        /* ---------- Preferences ---------- */
        public static UIElement Segmented(string groupName, string value, string[] values, string[] labels, Action<string> changed)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < values.Length; i++)
            {
                var v = values[i];
                var rb = new RadioButton { Style = Ui.Style("Seg"), Content = labels[i], GroupName = groupName, IsChecked = v == value, MinWidth = 76 };
                rb.Click += (s, e) => changed(v);
                sp.Children.Add(rb);
            }
            return new Border { CornerRadius = new CornerRadius(18), Background = Ui.Brush("Sunk"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1), Padding = new Thickness(2), Child = sp };
        }

        UIElement PrefsPage()
        {
            var s = Store.Current.Settings;
            var page = new StackPanel();
            page.Children.Add(Head("Preferences", "How the panel sits on your screen."));
            page.Children.Add(SetRow(null, "Screen edge", "Which side of the panel's display it lives on.",
                Segmented("side", s.Side, new[] { "left", "right" }, new[] { "Left", "Right" }, v => SaveSettings(x => x.Side = v))));
            foreach (var row in Ext.BuildRows(this, "prefs", int.MinValue, 100)) page.Children.Add(row); // e.g. which display (feature 14)
            page.Children.Add(SetRow(null, "At rest", "A slim rail of icons, hidden until the pointer touches the edge, or a small floating icon you can drag anywhere that the rail unrolls from.",
                Segmented("mode", s.Mode, new[] { "rail", "autohide", "widget" }, new[] { "Slim rail", "Hidden", "Widget" }, v => SaveSettings(x => x.Mode = v))));
            var glassSeg = Segmented("glass", s.GlassStyle, new[] { "clear", "frosted", "dark" }, new[] { "Clear", "Frosted", "Dark" }, v => SaveSettings(x =>
                {
                    x.GlassStyle = v;
                    x.GlassBlur = v == "clear" ? 40 : 100;
                    x.GlassTint = v == "clear" ? 30 : v == "dark" ? 70 : 34;
                }));
            page.Children.Add(SetRow(null, "Glass", "Frosted blurs what is behind the panel. Clear lets more of it show through sharp. Dark is the easiest to read.", glassSeg));
            // Once a dial moves, the look is no longer one of the presets, so none of them stays lit.
            Action noPreset = () => { foreach (var rb in ((StackPanel)((Border)glassSeg).Child).Children.OfType<RadioButton>()) rb.IsChecked = false; };
            // Fine tuning applies live while dragging, without redrawing this page.
            Func<string, int, Action<int>, FrameworkElement> dial = (label, value, apply) =>
            {
                var sp = new StackPanel { Width = 170, Margin = new Thickness(10, 0, 0, 0) };
                var caption = new TextBlock { Text = label + "  " + value, FontSize = 12, Foreground = Ui.Brush("Ink2") };
                var slider = new Slider { Minimum = 0, Maximum = 100, Value = value, IsMoveToPointEnabled = true, Margin = new Thickness(0, 2, 0, 0) };
                slider.ValueChanged += (o, e) => { int v = (int)Math.Round(slider.Value); caption.Text = label + "  " + v; apply(v); };
                slider.SmallChange = 1; slider.LargeChange = 10; // arrows step by 1, Page Up and Page Down by 10
                AutomationProperties.SetName(slider, label);
                sp.Children.Add(caption);
                sp.Children.Add(slider);
                return sp;
            };
            var dials = new StackPanel { Orientation = Orientation.Horizontal };
            dials.Children.Add(dial("Frost", s.GlassBlur, v => { noPreset(); SlateApp.TuneGlass(v, null); }));
            dials.Children.Add(dial("Tint", s.GlassTint, v => { noPreset(); SlateApp.TuneGlass(null, v); }));
            page.Children.Add(SetRow(null, "Fine tune", "Drag to taste. The panel updates as you move.", dials));
            page.Children.Add(SetRow(null, "Edge refraction", "A clear ring around the glass that bends what is behind it, like the edge of a lens.", Switch(s.EdgeLens, v => SaveSettings(x => x.EdgeLens = v))));
            page.Children.Add(SetRow(null, "Open windows", "An Open folder at the top of the panel holds the windows you have open. Apps in your panel also show a small bar when they are running.", Switch(s.ShowOpenWindows, v => SaveSettings(x => x.ShowOpenWindows = v))));
            page.Children.Add(SetRow(null, "Open folder shows everything", "Off: only windows whose app is not already in your panel. On: every open window, including apps that also sit in your groups.", Switch(s.OpenShowsAll, v => SaveSettings(x => x.OpenShowsAll = v))));
            page.Children.Add(SetRow(null, "Hide the Windows taskbar", "Slate stands in for it: Start, the clock, volume, network and battery move into the panel, with a button that brings the system tray up when you need it. The taskbar comes back whenever Slate is closed.", Switch(s.HideTaskbar, v => SaveSettings(x => x.HideTaskbar = v))));
            page.Children.Add(SetRow(null, "Clock, volume and network in the panel", "They always show while the taskbar is hidden. Turn this on to have them in the panel all the time. Media controls and tray icons appear with them.", Switch(s.ShowStatusAlways, v => SaveSettings(x => x.ShowStatusAlways = v))));
            page.Children.Add(SetRow(null, "Start with Windows", "Slate is ready as soon as you sign in.", Switch(s.Autostart, v => SaveSettings(x => x.Autostart = v))));
            page.Children.Add(SetRow(null, "Open groups", "Whether a group in the panel opens as the pointer rests on it, or only when you click it.",
                Segmented("groupopen", s.GroupOpen, new[] { "hover", "click" }, new[] { "On hover", "On click" }, v => SaveSettings(x => x.GroupOpen = v))));

            // The swatches are a radio group (they were plain dots): one Tab stop, arrows move between colours, the chosen
            // one is announced as selected. They look as before; only a keyboard focus ring is new.
            var swatches = new StackPanel { Orientation = Orientation.Horizontal };
            KeyboardNavigation.SetTabNavigation(swatches, KeyboardNavigationMode.Once);
            KeyboardNavigation.SetDirectionalNavigation(swatches, KeyboardNavigationMode.Cycle);
            foreach (var hex in new[] { "#7CC4FF", "#8FE3B0", "#FFC66B", "#FF8FA3", "#C7A6FF", "#F4F6FB" })
            {
                var c = hex;
                bool on = string.Equals(s.Accent, c, StringComparison.OrdinalIgnoreCase);
                var dot = new RadioButton { Style = Ui.Style("Swatch"), GroupName = "accent", IsChecked = on, Background = new SolidColorBrush(Ui.ParseColor(c, Colors.White)), ToolTip = c };
                AutomationProperties.SetName(dot, "Accent: " + A11y.ColourName(c));
                dot.Click += (sender, e) => SaveSettings(x => x.Accent = c);
                // Arrows only move the focus in a radio group; choosing the colour stays with Space or a click, so walking
                // past the colours does not repaint everything on each step.
                if (on) A11y.TabOnce(swatches, dot);
                swatches.Children.Add(dot);
            }
            page.Children.Add(SetRow(null, "Accent", "The glow and highlights.", swatches));
            foreach (var row in Ext.BuildRows(this, "prefs", 100)) page.Children.Add(row);
            return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = page, Focusable = false, Padding = new Thickness(0, 0, 8, 0) };
        }

        /* ---------- Shortcuts ---------- */
        UIElement KeysPage()
        {
            var s = Store.Current.Settings;
            var page = new StackPanel();
            page.Children.Add(Head("Shortcuts", "Keys that work from anywhere. Click a shortcut, then press the new keys."));
            foreach (var a in Hotkey.Actions)
            {
                var action = a;
                var desc = new StackPanel();
                desc.Children.Add(new TextBlock { Text = a.Description, Foreground = Ui.Brush("Ink2"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
                var state = Hotkey.State(a.Id);
                desc.Children.Add(new TextBlock
                {
                    Text = state == HotkeyState.Off ? "Off" : state == HotkeyState.Active ? "Active" : "Not available: another app or Windows has it",
                    Foreground = Ui.Brush(state == HotkeyState.Unavailable ? "Danger" : "Ink3"), FontSize = 12, Margin = new Thickness(0, 3, 0, 0),
                });
                var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                controls.Children.Add(KeyButton(a.Id));
                var reset = Pill("PillQuiet", "Reset", null, () => { SaveSettings(x => Hotkey.SetBinding(x, action.Id, action.Default)); AnnounceState(action.Id); });
                reset.Margin = new Thickness(6, 0, 0, 0); reset.ToolTip = string.IsNullOrEmpty(a.Default) ? "Back to no shortcut" : "Back to " + Hotkey.Display(a.Default);
                var off = Pill("PillQuiet", "Off", null, () => { SaveSettings(x => Hotkey.SetBinding(x, action.Id, "")); AnnounceState(action.Id); });
                off.Margin = new Thickness(6, 0, 0, 0);
                AutomationProperties.SetName(reset, "Reset " + a.Label);
                A11y.Help(reset, (string)reset.ToolTip);
                AutomationProperties.SetName(off, "Turn off " + a.Label);
                controls.Children.Add(reset);
                controls.Children.Add(off);
                page.Children.Add(KeyRow(a.Label, desc, controls));
            }
            // The hook itself belongs to the keyboard-launch unit; this page only reports whether it took (critique 11).
            var altDesc = new StackPanel();
            altDesc.Children.Add(new TextBlock { Text = "Alt+Tab opens Slate's switcher instead of Windows'. It does not work while an app running as administrator is in front, or on the sign-in and lock screens.", Foreground = Ui.Brush("Ink2"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
            if (s.AltTabReplace && !KeyboardHook.Active)
                altDesc.Children.Add(new TextBlock { Text = "Windows would not let Slate take Alt+Tab, so it could not be turned on.", Foreground = Ui.Brush("Danger"), FontSize = 12, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
            page.Children.Add(KeyRow("Replace Alt+Tab", altDesc, Switch(s.AltTabReplace, v => SaveSettings(x => x.AltTabReplace = v))));
            foreach (var row in Ext.BuildRows(this, "keys")) page.Children.Add(row);
            return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = page, Focusable = false, Padding = new Thickness(0, 0, 8, 0) };
        }

        // A settings row whose description is any element (here: text plus a status line), laid out like SetRow.
        static Border KeyRow(string title, UIElement desc, UIElement control)
        {
            var grid = new Grid { Margin = new Thickness(16, 10, 14, 10) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            var titleBlock = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold };
            text.Children.Add(titleBlock);
            text.Children.Add(desc);
            grid.Children.Add(text);
            if (control != null) { Grid.SetColumn(control, 1); grid.Children.Add(control); A11y.LabelRow(control, titleBlock, A11y.ContentText(desc)); }
            return Card(grid);
        }

        // A button that shows one action's shortcut and, when clicked, waits for the next key press to replace it.
        // A pick is checked before it is saved: keys Windows keeps, keys another Slate action has, and (asked twice)
        // keys most apps use for themselves.
        Button KeyButton(string actionId)
        {
            var binding = Hotkey.Binding(Store.Current.Settings, actionId);
            var key = Pill("Pill", string.IsNullOrEmpty(binding) ? "Not set" : Hotkey.Display(binding), null, () => { });
            key.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            key.FontSize = 12.5;
            key.MinWidth = 160;
            var act = Hotkey.Find(actionId);
            string label = act != null ? act.Label : actionId;
            // The row's "Not available" line is only seen (the button's own name and help keep the row text off it), so the state goes in the name.
            AutomationProperties.SetName(key, "Shortcut for " + label + ": " + (string.IsNullOrEmpty(binding) ? "not set" : Hotkey.Display(binding)
                + (Hotkey.State(actionId) == HotkeyState.Unavailable ? ", not available: another app or Windows has it" : "")));
            A11y.Help(key, "Press Enter, then the new keys. Escape cancels.");
            bool listening = false;
            string warned = null; // a common app shortcut pressed once; pressing it again saves it
            bool officeWarned = false; // the Hyper key warning, once per capture
            // Every prompt on the button is also spoken: a screen reader user cannot see the face change.
            Action<string> say = t => { key.Content = t; Announce(t); };
            key.Click += (sender, e) =>
            {
                listening = true; Capture(true); warned = null; officeWarned = false;
                say("Press keys...");
                key.BorderBrush = (Brush)Ui.Res("Accent");
                key.Focus();
            };
            key.PreviewKeyDown += (sender, e) =>
            {
                if (!listening) return;
                e.Handled = true;
                var k = e.Key == Key.System ? e.SystemKey : e.Key;
                if (k == Key.Escape) { listening = false; Capture(false); Announce("Cancelled"); Refresh(); return; }
                if (k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LeftShift || k == Key.RightShift || k == Key.LWin || k == Key.RWin)
                {
                    // All four held is a Hyper key. Windows takes some letters on it before this window can see them
                    // (and opens an Office app), so the warning has to come now, while only the modifiers are down.
                    if (!officeWarned && Hotkey.OfficeKeyHeld(Hotkey.HeldModifiers()))
                    {
                        officeWarned = true;
                        say("Not " + Hotkey.OfficeKeysText.Replace(" and Space", ""));
                        ShowToast("With Ctrl, Alt, Shift and Win all held, Windows keeps " + Hotkey.OfficeKeysText + " to open Office apps. Any other key works.");
                    }
                    return;
                }
                var combo = Hotkey.Describe(Hotkey.HeldModifiers(), k);
                if (combo == null) { say("Add Ctrl, Alt or Shift"); return; }
                if (Hotkey.ReservedByWindows(combo))
                {
                    say("Windows keeps that one");
                    if (combo == "Alt+Tab") ShowToast("Windows keeps Alt+Tab. Turn on Replace Alt+Tab below to have it open Slate's switcher.");
                    return;
                }
                var clash = Hotkey.ConflictWith(Store.Current.Settings, actionId, combo);
                if (clash != null) { var other = Hotkey.Find(clash); say("Already used for " + (other != null ? other.Label : clash)); return; }
                if (Hotkey.CommonAppShortcut(combo) && warned != combo)
                {
                    warned = combo;
                    say("Most apps use that. Press again to keep it");
                    return;
                }
                listening = false; Capture(false); // every shortcut back first; the save then moves this one to its new keys
                SaveSettings(x => Hotkey.SetBinding(x, actionId, combo));
                AnnounceState(actionId);
            };
            key.LostKeyboardFocus += (sender, e) => { if (listening) { listening = false; Capture(false); Refresh(); } };
            return key;
        }

        // After a shortcut is saved, reset or turned off: say what it is now and whether Windows gave it to Slate
        // (the page's "Not available" line is only seen, so it is spoken here too).
        void AnnounceState(string actionId)
        {
            var b = Hotkey.Binding(Store.Current.Settings, actionId);
            var st = Hotkey.State(actionId);
            Announce((string.IsNullOrEmpty(b) ? "No shortcut" : Hotkey.Display(b)) + ", "
                + (st == HotkeyState.Off ? "off" : st == HotkeyState.Active ? "active" : "not available: another app or Windows has it"));
        }

        // While a shortcut is being chosen Slate lets go of its own. Otherwise Windows turns a key Slate holds into a hotkey
        // message for the panel before this window sees it, so "Already used for" could never show and the button would
        // just wait. The Alt+Tab hook passes every key through meanwhile, so Alt+Tab does not bring up Slate's switcher.
        void Capture(bool on)
        {
            if (capturingHotkey == on) return;
            capturingHotkey = on;
            KeyboardHook.Suspended = on;
            if (on) Hotkey.Release();
            else foreach (var id in Hotkey.RegisterAll()) Log.Write("shortcut " + id + " not available after choosing a shortcut: " + Hotkey.Binding(Store.Current.Settings, id));
        }

        /* ---------- About ---------- */
        UIElement AboutPage()
        {
            var page = new StackPanel();
            page.Children.Add(Head("About", "Slate " + typeof(SettingsWindow).Assembly.GetName().Version.ToString(3)));
            page.Children.Add(SetRow(Glyph.Shield, "Your files stay yours", "Slate only moves things. It never deletes or overwrites, and it keeps a log of every move so a tidy can be reversed.", null));
            page.Children.Add(SetRow(Glyph.Folder, "Where Slate keeps its data", Paths.DataDir, Pill("Pill", "Open folder", null, () => { try { System.Diagnostics.Process.Start(Paths.DataDir); } catch { } })));
            page.Children.Add(SetRow(Glyph.Search, "Tips", "Hover the rail to spread it open and click an app to launch it. To search, press your keyboard shortcut or click the search icon, type, then press Enter. Right-click an app for more. Click the Slate mark to pin the panel open. From the keyboard: arrows move, Enter opens, the menu key or Shift+F10 gives the right-click menu, and Escape closes.", null));
            foreach (var row in Ext.BuildRows(this, "about")) page.Children.Add(row);
            return page;
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            // Ctrl+Tab and Ctrl+Shift+Tab step through the pages from anywhere in the window, as in most tabbed windows.
            if (e.Key == Key.Tab && (Keyboard.Modifiers & ModifierKeys.Control) != 0 && !capturingHotkey && overlay.Visibility != Visibility.Visible)
            {
                var keys = tabs.Keys.ToList();
                int i = A11y.ListStep(keys.IndexOf(current), keys.Count, (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? Key.Up : Key.Down);
                ShowTab(keys[i]);
                tabs[keys[i]].Focus();
                e.Handled = true;
                return;
            }
            if (e.Key != Key.Escape || capturingHotkey) return;
            if (overlay.Visibility == Visibility.Visible && pickerClose != null) pickerClose();
            else Hide();
            e.Handled = true;
        }
    }
}

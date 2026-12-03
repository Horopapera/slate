// Slate: entry point, tray icon, global hotkey, auto-tidy watcher and the built-in self-test.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

[assembly: System.Reflection.AssemblyTitle("Slate")]
[assembly: System.Reflection.AssemblyProduct("Slate")]
[assembly: System.Reflection.AssemblyDescription("A glass side panel for your apps, and a clear desktop")]
[assembly: System.Reflection.AssemblyVersion("0.3.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.3.0.0")]

namespace Slate
{
    public static class Hotkey
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        const int Id = 0x51A7;
        static IntPtr hwnd;
        static bool registered;
        public static Action Pressed;

        // "Ctrl+Alt+Space" from a key press; null when the combination is not usable as a global shortcut.
        public static string Describe(ModifierKeys mods, Key key)
        {
            bool fn = key >= Key.F1 && key <= Key.F24;
            bool ok = fn || key == Key.Space || (key >= Key.A && key <= Key.Z) || (key >= Key.D0 && key <= Key.D9);
            if (!ok) return null;
            if (mods == ModifierKeys.None && !fn) return null;
            if (mods == ModifierKeys.Shift && !fn) return null;
            var parts = new List<string>();
            if ((mods & ModifierKeys.Control) != 0) parts.Add("Ctrl");
            if ((mods & ModifierKeys.Alt) != 0) parts.Add("Alt");
            if ((mods & ModifierKeys.Shift) != 0) parts.Add("Shift");
            if ((mods & ModifierKeys.Windows) != 0) parts.Add("Win");
            parts.Add(key >= Key.D0 && key <= Key.D9 ? ((int)(key - Key.D0)).ToString() : key.ToString());
            return string.Join("+", parts);
        }

        static bool Parse(string text, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            foreach (var raw in text.Split('+'))
            {
                var p = raw.Trim();
                if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) mods |= 0x2;
                else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase)) mods |= 0x1;
                else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase)) mods |= 0x4;
                else if (p.Equals("Win", StringComparison.OrdinalIgnoreCase)) mods |= 0x8;
                else
                {
                    Key key;
                    if (p.Length == 1 && char.IsDigit(p[0])) key = Key.D0 + (p[0] - '0');
                    else if (!Enum.TryParse(p, true, out key)) return false;
                    vk = (uint)KeyInterop.VirtualKeyFromKey(key);
                }
            }
            return vk != 0;
        }

        public static void Attach(Window w)
        {
            hwnd = new WindowInteropHelper(w).EnsureHandle();
            HwndSource.FromHwnd(hwnd).AddHook(Hook);
        }

        static IntPtr Hook(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == 0x0312 && wParam.ToInt32() == Id) { handled = true; var p = Pressed; if (p != null) p(); }
            if (msg == 0x0312 && wParam.ToInt32() == SwitcherId) { handled = true; var p = SwitcherPressed; if (p != null) p(); }
            return IntPtr.Zero;
        }

        // Returns false when Windows refused the shortcut (usually because another app owns it).
        public static bool Register(string text)
        {
            if (hwnd == IntPtr.Zero) return false;
            if (registered) { UnregisterHotKey(hwnd, Id); registered = false; }
            uint mods, vk;
            if (!Parse(text, out mods, out vk)) return string.IsNullOrWhiteSpace(text);
            registered = RegisterHotKey(hwnd, Id, mods | 0x4000, vk); // MOD_NOREPEAT
            return registered;
        }

        public static void Release()
        {
            if (registered && hwnd != IntPtr.Zero) { UnregisterHotKey(hwnd, Id); registered = false; }
            if (switcherRegistered && hwnd != IntPtr.Zero) { UnregisterHotKey(hwnd, SwitcherId); switcherRegistered = false; }
        }

        // The second shortcut: the window switcher. Repeats are allowed, so holding or tapping the key steps down its list.
        const int SwitcherId = 0x51A8;
        static bool switcherRegistered;
        public static Action SwitcherPressed;
        public static bool RegisterSwitcher(string text)
        {
            if (hwnd == IntPtr.Zero) return false;
            if (switcherRegistered) { UnregisterHotKey(hwnd, SwitcherId); switcherRegistered = false; }
            uint mods, vk;
            if (!Parse(text, out mods, out vk)) return string.IsNullOrWhiteSpace(text);
            switcherRegistered = RegisterHotKey(hwnd, SwitcherId, mods, vk);
            return switcherRegistered;
        }
    }

    public static class SlateApp
    {
        static SidebarWindow sidebar;
        static SettingsWindow settings;
        static SwitcherWindow switcher;
        static System.Windows.Forms.NotifyIcon tray;
        static readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        static DispatcherTimer tidyTimer;
        static int tidyRetries;
        static DispatcherTimer glassSave;
        static Mutex mutex;

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length >= 4 && args[0] == "--admin-move") return Organiser.AdminMoveMain(args[1], args[2], args[3]);
            if (args.Length >= 2 && args[0] == "--selftest") return SelfTest.Run(args[1]);
            if (args.Length >= 1 && args[0] == "--glasslab") return GlassLab.Run();
            if (args.Length >= 1 && args[0] == "--quit") { Installer.AskRunningSlateToQuit(8000); return 0; }
            if (args.Length >= 1 && args[0] == "--where") { Console.WriteLine(Outside.Package() ?? "outside any package"); return Outside.Package() == null ? 0 : 3; }
            // Started from inside another app's package: the files and registry it would see are not the real ones (see Outside.cs).
            if (!Paths.TestMode)
            {
                var package = Outside.Package();
                if (package != null)
                {
                    if (Outside.Relaunch(args)) return 0;
                    Log.Write("running inside the package " + package + " and could not restart outside it: saved apps may not be the real ones");
                }
            }
            // Puts the Windows taskbar back if an earlier Slate was stopped while hiding it. Used by the installer.
            if (args.Length >= 1 && args[0] == "--restore-taskbar") { try { Store.Load(); TaskbarControl.Enforce(false); } catch { } return 0; }
            if (args.Length >= 1 && args[0] == "--uninstall") return Installer.Uninstall(args.Contains("/quiet"));
            if (args.Length >= 2 && args[0] == "--make-icon") return Installer.MakeIcon(args[1]);

            string suffix = Paths.TestMode ? ".Test" : "";
            bool first;
            mutex = new Mutex(true, "Slate.Launcher.Instance" + suffix, out first);
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "Slate.Launcher.ShowSettings" + suffix);
            if (!first) { signal.Set(); return 0; }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (s, e) => { Log.Write("unhandled: " + e.Exception); e.Handled = true; };
            // If Slate ever dies from a fault outside the window code, it still hands the taskbar back first.
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { try { if (TaskbarControl.Hidden) TaskbarControl.Restore(); } catch { } };
            try
            {
                // Software rendering keeps Slate small: creating a graphics-card device costs about 150 MB for a panel this size.
                if (Environment.GetEnvironmentVariable("SLATE_RENDER") != "gpu")
                    System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
                Mem("start");
                app.Resources.MergedDictionaries.Add(Theme.Load());
                Mem("theme");
                Store.Load(45); // waits, rather than starting empty, if the saved list cannot be read yet (seen straight after a restart)
                Ui.ApplyAccent(Store.Current.Settings.Accent);
                Mem("store");
                Wallpaper.Refresh();
                Mem("wallpaper");

                sidebar = new SidebarWindow();
                Mem("sidebar built");
                sidebar.Show();
                Mem("sidebar shown");
                var memTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
                memTimer.Tick += (s, e) => { memTimer.Stop(); Mem("after 6s"); Trim(); };
                memTimer.Start();
                Hotkey.Attach(sidebar);
                Func<bool> choosingShortcut = () => settings != null && settings.IsVisible && settings.CapturingHotkey;
                Hotkey.Pressed = () => { if (!choosingShortcut()) sidebar.ToggleFromHotkey(); };
                Hotkey.SwitcherPressed = () =>
                {
                    try
                    {
                        if (choosingShortcut()) return;
                        if (switcher == null) switcher = new SwitcherWindow();
                        switcher.Shortcut = Store.Current.Settings.SwitcherHotkey;
                        switcher.Summon();
                    }
                    catch (Exception ex) { Log.Write("switcher failed to open: " + ex); }
                };
                if (!Hotkey.Register(Store.Current.Settings.Hotkey))
                {
                    // The saved shortcut belongs to another app on this PC: fall back to the first free one.
                    var free = new[] { "Ctrl+Alt+Space", "Alt+Shift+Space", "Ctrl+Shift+Space" }.FirstOrDefault(Hotkey.Register);
                    Log.Write("hotkey " + Store.Current.Settings.Hotkey + " not available, using " + (free ?? "none"));
                    Store.Current.Settings.Hotkey = free ?? "";
                    if (free == null) Hotkey.Register("");
                    Store.Commit();
                }

                // Registered after the main shortcut, so if the two ever clash it is this newer one that gives way.
                bool switcherKeyOk = Hotkey.RegisterSwitcher(Store.Current.Settings.SwitcherHotkey);
                if (!switcherKeyOk) Log.Write("switcher shortcut not available: " + Store.Current.Settings.SwitcherHotkey);
                else if (Environment.GetEnvironmentVariable("SLATE_DIAG") == "1") Log.Write("switcher shortcut registered: " + Store.Current.Settings.SwitcherHotkey);
                BuildTray();
                tidyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                tidyTimer.Tick += (s, e) => AutoTidy();
                SetWatching(Store.Current.Settings.AutoTidy);
                if (Store.Current.Settings.HideDesktopIcons) Shell.SetDesktopIconsHidden(true);
                SyncAutostart();
                TaskbarControl.Enforce(Store.Current.Settings.HideTaskbar); // hides it if asked; otherwise heals a run that ended badly

                ThreadPool.RegisterWaitForSingleObject(signal, (state, timedOut) => app.Dispatcher.BeginInvoke(new Action(() => ShowSettings("apps"))), null, -1, false);
                // A polite way to close Slate from outside (the installer, an update, the uninstaller): it restores the taskbar on the way out.
                var quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Installer.QuitEventName + suffix);
                ThreadPool.RegisterWaitForSingleObject(quitSignal, (state, timedOut) => app.Dispatcher.BeginInvoke(new Action(Quit)), null, -1, true);

                var snapDir = Environment.GetEnvironmentVariable("SLATE_SNAPSHOT_DIR");
                if (Paths.TestMode && !string.IsNullOrWhiteSpace(snapDir)) Snapshots(snapDir);
                else if (Store.Protected)
                {
                    // The saved list exists but cannot be read. Say so, change nothing, and keep trying.
                    sidebar.ShowToast("Slate cannot read your saved apps yet. Nothing has been changed. Trying again...", true);
                    int recoverTries = 0;
                    var recover = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                    recover.Tick += (s, e) =>
                    {
                        if (!Store.Recover())
                        {
                            if (++recoverTries % 20 == 0) sidebar.ShowToast("Still cannot read your saved apps. Nothing has been changed.", true);
                            return;
                        }
                        recover.Stop();
                        var st = Store.Current.Settings;
                        if (!Hotkey.Register(st.Hotkey)) Log.Write("hotkey " + st.Hotkey + " not available after recovery");
                        Hotkey.RegisterSwitcher(st.SwitcherHotkey);
                        SetWatching(st.AutoTidy);
                        if (st.HideDesktopIcons) Shell.SetDesktopIconsHidden(true);
                        TaskbarControl.Enforce(st.HideTaskbar);
                        sidebar.ShowToast("Your apps and groups are back.", false);
                    };
                    recover.Start();
                }
                else if (!Store.Current.Settings.FirstRunDone)
                {
                    Store.Current.Settings.FirstRunDone = true;
                    Store.Commit();
                    ShowSettings("tidy");
                }
            }
            catch (Exception ex)
            {
                Log.Write("startup failed: " + ex);
                MessageBox.Show("Slate could not start.\n\n" + ex.Message, "Slate");
                return 1;
            }
            int code = app.Run();
            Cleanup();
            return code;
        }

        /* ---- test-mode snapshots: Slate draws its own windows to PNG files, then exits ---- */
        static void Snap(Window w, string file)
        {
            var v = w.Content as FrameworkElement;
            if (v == null || v.ActualWidth < 1 || v.ActualHeight < 1) return;
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(v.ActualWidth * 1.5), (int)(v.ActualHeight * 1.5), 144, 144, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(v);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using (var fs = File.Create(file)) enc.Save(fs);
        }

        static void Snapshots(string dir)
        {
            Directory.CreateDirectory(dir);
            var steps = new Queue<Action>();
            Func<string, string> f = name => Path.Combine(dir, name + ".png");
            steps.Enqueue(() => Snap(sidebar, f("01-rail-empty")));
            steps.Enqueue(() => sidebar.DebugOpen(true));
            steps.Enqueue(() => { Snap(sidebar, f("02-open-empty")); ShowSettings("tidy"); });
            steps.Enqueue(() => { Snap(settings, f("03-tidy-plan")); settings.DebugTidy(); });
            steps.Enqueue(() =>
            {
                Snap(settings, f("04-tidy-done"));
                // put four apps in the Favourites group and open it, to picture a group in the panel
                var fav = Store.Current.Groups.FirstOrDefault(g => g.Id == "favourites");
                if (fav != null) { foreach (var a in Store.Current.Apps.Skip(2).Take(4)) a.GroupId = fav.Id; fav.Collapsed = false; Store.Commit(); }
            });
            FlyoutWindow popped = null;
            steps.Enqueue(() => { Snap(sidebar, f("05-open-apps")); popped = sidebar.DebugFlyout("favourites"); });
            steps.Enqueue(() =>
            {
                if (popped != null) { Snap(popped, f("05b-folder-popout")); Log.Write("snapshot pop-out at " + popped.Left.ToString("0") + "," + popped.Top.ToString("0") + " size " + popped.ActualWidth.ToString("0") + "x" + popped.ActualHeight.ToString("0") + " sidebar at " + sidebar.Left.ToString("0") + "," + sidebar.Top.ToString("0")); }
                else Log.Write("snapshot: the folder pop-out did not open");
                Snap(sidebar, f("05c-open-with-popout"));
                sidebar.DebugOpen(false); settings.ShowTab("apps");
            });
            steps.Enqueue(() => { Snap(sidebar, f("06-rail-apps")); Snap(settings, f("07-apps")); settings.ShowTab("prefs"); });
            steps.Enqueue(() => { Snap(settings, f("08-prefs")); settings.ShowTab("apps"); settings.DebugPicker(); });
            steps.Enqueue(() => { });
            steps.Enqueue(() => { Snap(settings, f("09-picker")); var p = System.Diagnostics.Process.GetCurrentProcess(); Log.Write("memory MB working=" + p.WorkingSet64 / 1048576 + " private=" + p.PrivateMemorySize64 / 1048576); });
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1300) };
            timer.Tick += (s, e) =>
            {
                if (steps.Count == 0) { timer.Stop(); Quit(); return; }
                try { steps.Dequeue()(); } catch (Exception ex) { Log.Write("snapshot step failed: " + ex); }
            };
            timer.Start();
        }

        // Hand back memory that was only needed while starting up or while Settings was open.
        [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr process);
        public static void Trim()
        {
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle);
            }
            catch { }
        }

        static void Mem(string label)
        {
            if (Environment.GetEnvironmentVariable("SLATE_DIAG") != "1") return;
            var p = System.Diagnostics.Process.GetCurrentProcess();
            Log.Write("mem " + label + ": private=" + p.PrivateMemorySize64 / 1048576 + " working=" + p.WorkingSet64 / 1048576 + " managed=" + GC.GetTotalMemory(false) / 1048576 + " tier=" + (System.Windows.Media.RenderCapability.Tier >> 16));
        }

        // Windows' own startup entry is the truth for "Start with Windows" (the installer can set it too).
        static void SyncAutostart()
        {
            if (Paths.TestMode) return;
            var registered = Shell.AutostartPath();
            var s = Store.Current.Settings;
            bool on = registered != null;
            // The entry points at a copy that has gone: point it here, but only if this is the installed copy (never a development build).
            bool installedCopy = Paths.IsInside(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName, Installer.InstallDir);
            if (on && !File.Exists(registered) && installedCopy) { try { Shell.SetAutostart(true); } catch { } }
            if (s.Autostart != on) { s.Autostart = on; try { Store.Save(); } catch { } }
        }

        static void Cleanup()
        {
            if (TaskbarControl.Hidden) TaskbarControl.Restore(); // never leave the PC without a taskbar when Slate is not running
            Hotkey.Release();
            if (switcher != null) { switcher.CloseForGood(); switcher = null; }
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            foreach (var w in watchers) w.Dispose();
            watchers.Clear();
        }

        public static void Quit()
        {
            Cleanup();
            Application.Current.Shutdown();
        }

        public static void ShowSettings(string tab)
        {
            if (settings == null) settings = new SettingsWindow();
            settings.ShowTab(tab);
            if (!settings.IsVisible) settings.Show();
            if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
            settings.Activate();
        }

        public static void WallpaperChanged() { if (settings != null) settings.ApplyWallpaper(); }

        // Live glass tuning from the Preferences dials: applied and saved straight away, without the full
        // "settings changed" round trip that would rebuild the page under the pointer mid-drag.
        public static void TuneGlass(int? blur, int? tint)
        {
            var s = Store.Current.Settings;
            if (blur.HasValue) s.GlassBlur = Math.Max(0, Math.Min(100, blur.Value));
            if (tint.HasValue) s.GlassTint = Math.Max(0, Math.Min(100, tint.Value));
            s.GlassStyle = "custom";
            if (sidebar != null) sidebar.RefreshGlass();
            // Save once the dial stops moving, not on every step of the drag.
            if (glassSave == null)
            {
                glassSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                glassSave.Tick += (o, e) => { glassSave.Stop(); try { Store.Save(); } catch (Exception ex) { Log.Write("save failed: " + ex.Message); } };
            }
            glassSave.Stop();
            glassSave.Start();
        }

        // Every settings change goes through here so side effects (startup entry, desktop icons, shortcut) stay in step.
        public static void ChangeSettings(Action<Settings> change)
        {
            var s = Store.Current.Settings;
            bool autostart = s.Autostart, hide = s.HideDesktopIcons, auto = s.AutoTidy, noBar = s.HideTaskbar;
            string hotkey = s.Hotkey, switchKey = s.SwitcherHotkey;
            change(s);
            string problem = null;
            if (s.Autostart != autostart)
            {
                try { Shell.SetAutostart(s.Autostart); }
                catch (Exception ex) { s.Autostart = autostart; problem = "Could not change the startup setting: " + ex.Message; }
            }
            if (s.HideDesktopIcons != hide) Shell.SetDesktopIconsHidden(s.HideDesktopIcons);
            if (s.AutoTidy != auto) SetWatching(s.AutoTidy);
            if (s.HideTaskbar != noBar) TaskbarControl.Enforce(s.HideTaskbar);
            if (s.SwitcherHotkey != switchKey && !Hotkey.RegisterSwitcher(s.SwitcherHotkey))
            {
                problem = s.SwitcherHotkey + " is already used by Windows or another app. Pick a different shortcut.";
                s.SwitcherHotkey = switchKey;
                Hotkey.RegisterSwitcher(switchKey);
            }
            if (s.Hotkey != hotkey && !Hotkey.Register(s.Hotkey))
            {
                problem = s.Hotkey + " is already used by Windows or another app. Pick a different shortcut.";
                s.Hotkey = hotkey;
                Hotkey.Register(hotkey);
            }
            Store.Commit();
            if (problem != null) throw new InvalidOperationException(problem);
        }

        /* ---- tray ---- */
        static void BuildTray()
        {
            System.Drawing.Icon icon;
            using (var bmp = new System.Drawing.Bitmap(32, 32))
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.Transparent);
                using (var path = new System.Drawing.Drawing2D.GraphicsPath())
                {
                    int r = 9; var rect = new System.Drawing.Rectangle(2, 2, 27, 27);
                    path.AddArc(rect.X, rect.Y, r, r, 180, 90);
                    path.AddArc(rect.Right - r, rect.Y, r, r, 270, 90);
                    path.AddArc(rect.Right - r, rect.Bottom - r, r, r, 0, 90);
                    path.AddArc(rect.X, rect.Bottom - r, r, r, 90, 90);
                    path.CloseFigure();
                    using (var fill = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 22, 26, 38))) g.FillPath(fill, path);
                    using (var pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(255, 244, 246, 251), 2.2f)) g.DrawPath(pen, path);
                }
                using (var bar = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 124, 196, 255))) g.FillRectangle(bar, 8, 8, 6, 15);
                icon = System.Drawing.Icon.FromHandle(bmp.GetHicon());
            }
            tray = new System.Windows.Forms.NotifyIcon { Icon = icon, Text = "Slate", Visible = true };
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Open settings", null, (s, e) => ShowSettings("apps"));
            menu.Items.Add("Tidy desktop...", null, (s, e) => ShowSettings("tidy"));
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("Quit Slate", null, (s, e) => Quit());
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) ShowSettings("apps"); };
        }

        /* ---- auto tidy ---- */
        static void SetWatching(bool on)
        {
            foreach (var w in watchers) w.Dispose();
            watchers.Clear();
            tidyTimer.Stop();
            if (!on) return;
            foreach (var dir in new[] { Paths.UserDesktop, Paths.PublicDesktop })
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                try
                {
                    var w = new FileSystemWatcher(dir) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
                    FileSystemEventHandler poke = (s, e) => Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!Store.Current.Settings.AutoTidy) return; // a late event after the watcher was switched off
                        tidyRetries = 0;
                        tidyTimer.Stop();
                        tidyTimer.Interval = TimeSpan.FromSeconds(4);
                        tidyTimer.Start();
                    }));
                    w.Created += poke;
                    w.Changed += poke;
                    w.Renamed += (s, e) => poke(s, e);
                    w.EnableRaisingEvents = true;
                    watchers.Add(w);
                }
                catch (Exception ex) { Log.Write("watch failed for " + dir + ": " + ex.Message); }
            }
            tidyTimer.Start(); // catch anything already sitting there
        }

        static void AutoTidy()
        {
            tidyTimer.Stop();
            if (Store.Protected) return; // the list could not be read: do not import or move anything on top of that
            if (!Store.Current.Settings.AutoTidy) return;
            try
            {
                var plan = Organiser.Plan();
                bool waiting = false;
                var cutoff = DateTime.UtcNow.AddSeconds(-3);
                Func<TidyItem, bool> settled = item =>
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(item.Source) > cutoff) { waiting = true; return false; }
                        if (File.Exists(item.Source)) { using (File.Open(item.Source, FileMode.Open, FileAccess.Read, FileShare.None)) { } }
                        return true;
                    }
                    catch { waiting = true; return false; } // still being written or in use: try again shortly
                };
                // Anything the user just had put back with Undo stays on the desktop until they tidy by hand.
                var result = Organiser.Apply(plan, i => !Organiser.Restored.Contains(i.Source) && settled(i));
                if (result.Imported + result.Moved > 0 && sidebar != null)
                    sidebar.ShowToast("Desktop tidied: " + (result.Imported + result.Moved) + (result.Imported + result.Moved == 1 ? " item" : " items") + " put away.", false);
                if (waiting)
                {
                    // Something is still in use: check again, backing off from 4 seconds up to about 4 minutes.
                    tidyTimer.Interval = TimeSpan.FromSeconds(Math.Min(256, 4 << Math.Min(tidyRetries++, 6)));
                    tidyTimer.Start();
                }
            }
            catch (Exception ex) { Log.Write("auto tidy failed: " + ex.Message); }
        }
    }

    // Exercises the organiser against throwaway folders. Never touches the real desktop or the real data folder.
    public static class SelfTest
    {
        static readonly List<string> lines = new List<string>();
        static int failures;

        static void Check(bool ok, string what)
        {
            lines.Add((ok ? "PASS  " : "FAIL  ") + what);
            if (!ok) failures++;
        }

        public static int Run(string reportFile)
        {
            var root = Path.Combine(Path.GetTempPath(), "slate-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                string desk = Path.Combine(root, "desk"), pub = Path.Combine(root, "public"), data = Path.Combine(root, "data"), archive = Path.Combine(root, "archive");
                foreach (var d in new[] { desk, pub, data, archive }) Directory.CreateDirectory(d);
                Paths.Init(data, new[] { desk, pub });
                Check(Paths.TestMode && Paths.UserDesktop == Paths.Full(desk), "test mode uses the throwaway desktop");

                // state: missing fields fall back to defaults, a corrupt file is kept aside
                File.WriteAllText(Paths.StateFile, "{\"Apps\":[{\"Id\":\"a1\",\"Name\":\"Old\",\"Kind\":\"file\",\"Target\":\"C:\\\\x.exe\",\"GroupId\":\"gone\"}]}");
                Store.Load();
                Check(Store.Current.Apps.Count == 1 && Store.Current.Apps[0].GroupId == "apps", "app with an unknown group falls back to Apps");
                Check(Store.Current.Groups.Any(g => g.Id == "apps") && Store.Current.Settings.Side == "left" && Store.Current.Settings.Hotkey == "Ctrl+Alt+Space", "missing settings get defaults");
                File.WriteAllText(Paths.StateFile, "{ this is not json");
                Store.Load();
                Check(Store.Current.Apps.Count == 0 && Directory.GetFiles(data, "state.corrupt-*.json").Length == 1, "corrupt state is set aside, not lost");
                Store.Current.Settings.ArchiveDir = archive;
                Store.Save();
                Store.Load();
                Check(Store.Current.Settings.ArchiveDir == archive, "state round trip");

                // the saved list survives a file that cannot be read (what happened once straight after a restart)
                Store.Current.Apps.Add(new AppEntry { Id = "keep1", Name = "Keep me", Kind = "file", Target = "C:\\keep.exe", GroupId = "apps" });
                Store.Save();
                Store.Save(); // the second save leaves the first behind as state.bak.json
                Check(File.Exists(Path.Combine(data, "state.bak.json")) && Directory.GetFiles(Path.Combine(data, "backups"), "state-2*.json").Length == 1, "every save keeps the previous file and a daily copy");
                using (new FileStream(Paths.StateFile, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    Store.Load();
                    Check(!Store.Protected && Store.Current.Apps.Count == 1 && Store.Current.Apps[0].Id == "keep1", "an unreadable file falls back to the previous save");
                }
                File.Delete(Path.Combine(data, "state.bak.json"));
                Directory.Delete(Path.Combine(data, "backups"), true);
                var realBytes = File.ReadAllBytes(Paths.StateFile);
                using (new FileStream(Paths.StateFile, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    Store.Load(1);
                    Check(Store.Protected && Store.Current.Apps.Count == 0, "with no copy to fall back on, Slate starts protected instead of starting over");
                    Store.Commit();
                    Check(!Store.Recover(), "still protected while the file cannot be read");
                }
                Check(File.ReadAllBytes(Paths.StateFile).SequenceEqual(realBytes), "a protected Slate never writes over the saved list");
                Check(Store.Recover() && !Store.Protected && Store.Current.Apps.Count == 1 && Store.Current.Apps[0].Id == "keep1", "the list comes back as soon as the file can be read");
                Store.Current.Apps.Clear();
                Store.Save();
                Check(Directory.GetFiles(Path.Combine(data, "backups"), "state-before-empty-*.json").Length == 1, "an empty list never replaces a full one without a copy being kept");
                Store.Load();

                // animated group icons
                Check(GroupIcons.Names.All(n => { var sh = GroupIcons.Sheet(n); return sh != null && sh.PixelWidth == GroupIcons.Cols * GroupIcons.Cell && sh.PixelHeight == GroupIcons.Rows * GroupIcons.Cell; }), "every animated icon is built in, at the size the player expects");
                Check(GroupIcons.Sheet("nothing") == null && GroupIcons.Cols * GroupIcons.Rows == GroupIcons.Frames, "an unknown icon is simply absent, and the sheet holds exactly the frames");
                Check(GroupIcons.FrameBox(0) == new Rect(0, 0, 0.1, 1.0 / 6) && GroupIcons.FrameBox(59).Right > 0.999 && GroupIcons.FrameBox(59).Bottom > 0.999 && GroupIcons.FrameBox(60) == GroupIcons.FrameBox(0) && GroupIcons.FrameBox(10).X == 0, "frames are found in reading order and wrap around");
                Check(GroupIcons.For(new Group { Id = "g1", Name = "Favourites" }) == "star" && GroupIcons.For(new Group { Id = "g2", Name = "Productivity" }) == "bolt" && GroupIcons.For(new Group { Id = "g3", Name = "Misc" }) == "cube" && GroupIcons.For(new Group { Id = "g4", Name = "Games" }) == null, "a group's icon is guessed from its name");
                Check(GroupIcons.For(new Group { Id = "g1", Name = "Favourites", Icon = "none" }) == null && GroupIcons.For(new Group { Id = "g4", Name = "Games", Icon = "Cube" }) == "cube" && GroupIcons.For(new Group { Id = "g4", Name = "Misc", Icon = null }) == "cube" && GroupIcons.For(new Group { Id = "g4", Name = "Games", Icon = "bogus" }) == null, "a chosen icon wins over the guess, and a bad choice is ignored");
                {
                    var keepIcon = Store.Current.Groups.First();
                    keepIcon.Icon = "bolt";
                    Store.Save(); Store.Load();
                    Check(Store.Current.Groups.First().Icon == "bolt", "a group's chosen icon survives a save");
                    Store.Current.Groups.First().Icon = ""; Store.Save();
                }

                // categories and collision names
                Check(Organiser.CategoryOf("a.PDF", false) == "Documents" && Organiser.CategoryOf("a.png", false) == "Images" && Organiser.CategoryOf("x", true) == "Folders" && Organiser.CategoryOf("a.weird", false) == "Other", "categories");
                Directory.CreateDirectory(Path.Combine(archive, "Documents"));
                File.WriteAllText(Path.Combine(archive, "Documents", "notes.txt"), "already here");
                Check(Path.GetFileName(Paths.Unique(Path.Combine(archive, "Documents"), "notes.txt")) == "notes (2).txt", "collision gets a numbered name");

                // a fake desktop
                File.WriteAllText(Path.Combine(desk, "notes.txt"), "desktop copy");
                File.WriteAllText(Path.Combine(desk, "photo.png"), "png");
                File.WriteAllText(Path.Combine(desk, "desktop.ini"), "[x]");
                File.WriteAllText(Path.Combine(desk, "movie.crdownload"), "partial");
                Directory.CreateDirectory(Path.Combine(desk, "Old plans", "inner"));
                File.WriteAllText(Path.Combine(desk, "Old plans", "inner", "deep.txt"), "deep");
                File.WriteAllText(Path.Combine(desk, "Site.url"), "[InternetShortcut]\r\nURL=https://example.com/\r\n");
                Shell.CreateLink(Path.Combine(desk, "Notepad.lnk"), Path.Combine(Environment.SystemDirectory, "notepad.exe"));
                Shell.CreateLink(Path.Combine(pub, "Calc.lnk"), Path.Combine(Environment.SystemDirectory, "calc.exe"));
                File.WriteAllText(Path.Combine(pub, "shared.txt"), "not ours to move");

                var li = Shell.ResolveLink(Path.Combine(desk, "Notepad.lnk"));
                Check(li.Target.EndsWith("notepad.exe", StringComparison.OrdinalIgnoreCase), "shortcut target resolves");
                var bmp = Shell.IconFor("lnk", Path.Combine(desk, "Notepad.lnk"), 128);
                Check(bmp != null && bmp.PixelWidth >= 32, "icon extraction returns an image");

                var plan = Organiser.Plan();
                Check(plan.ImportCount == 3 && plan.MoveCount == 3 && plan.SkipCount == 3, "plan counts: 3 imports, 3 moves, 3 skips (got " + plan.ImportCount + "/" + plan.MoveCount + "/" + plan.SkipCount + ")");
                Check(plan.Items.First(i => i.Name == "shared.txt").Action == "skip", "non-shortcut on the shared desktop is left alone");

                var res = Organiser.Apply(plan);
                Check(res.Errors.Count == 0, "apply reports no errors" + (res.Errors.Count > 0 ? ": " + string.Join("; ", res.Errors) : ""));
                Check(res.Imported == 3 && res.Moved == 3, "apply moved everything planned");
                Check(!File.Exists(Path.Combine(desk, "notes.txt")) && File.ReadAllText(Path.Combine(archive, "Documents", "notes (2).txt")) == "desktop copy"
                      && File.ReadAllText(Path.Combine(archive, "Documents", "notes.txt")) == "already here", "existing file was not overwritten");
                Check(File.Exists(Path.Combine(archive, "Folders", "Old plans", "inner", "deep.txt")), "folder moved with its contents");
                Check(File.Exists(Path.Combine(desk, "desktop.ini")) && File.Exists(Path.Combine(desk, "movie.crdownload")) && File.Exists(Path.Combine(pub, "shared.txt")), "skipped items untouched");
                Check(Directory.GetFileSystemEntries(desk).Length == 2, "desktop holds only the two skipped files");
                Check(Store.Current.Apps.Count == 3 && Store.Current.Apps.All(a => a.Kind == "lnk" && File.Exists(a.Target) && Paths.IsInside(a.Target, Paths.Shortcuts)), "three apps imported into the library");
                Check(Store.Current.Apps.All(a => File.Exists(Shell.IconFile(a.Id))) || Store.Current.Apps.Count(a => File.Exists(Shell.IconFile(a.Id))) >= 2, "icons cached for imported apps");
                Check(Organiser.History().Count == 1 && Organiser.History()[0].Entries.Count == 6 && Organiser.History()[0].Entries.All(e => e.Done), "manifest records all six moves");

                // importing the same shortcut again must not duplicate the app
                Shell.CreateLink(Path.Combine(desk, "Notepad again.lnk"), Path.Combine(Environment.SystemDirectory, "notepad.exe"));
                Thread.Sleep(1100);
                var res2 = Organiser.Apply(Organiser.Plan());
                Check(res2.Imported == 1 && Store.Current.Apps.Count == 3, "same target is not added twice");

                // archive inside the desktop is refused
                Store.Current.Settings.ArchiveDir = Path.Combine(desk, "Tidy");
                bool refused = false;
                try { Organiser.Plan(); } catch (InvalidOperationException) { refused = true; }
                Check(refused, "archive folder on the desktop is refused");
                Store.Current.Settings.ArchiveDir = archive;

                // undo the newest tidy, then the first one
                var u1 = Organiser.UndoLast();
                Check(u1.Restored == 1 && File.Exists(Path.Combine(desk, "Notepad again.lnk")), "undo restores the newest tidy");
                var u2 = Organiser.UndoLast();
                Check(u2.Errors.Count == 0 && u2.Restored == 6, "undo restores all six items (got " + u2.Restored + (u2.Errors.Count > 0 ? ", " + string.Join("; ", u2.Errors) : "") + ")");
                Check(File.ReadAllText(Path.Combine(desk, "notes.txt")) == "desktop copy" && File.Exists(Path.Combine(desk, "Old plans", "inner", "deep.txt")) && File.Exists(Path.Combine(pub, "Calc.lnk")), "files are back where they were");
                Check(File.ReadAllText(Path.Combine(archive, "Documents", "notes.txt")) == "already here", "the unrelated archive file is still intact");
                Check(Store.Current.Apps.Count == 3 && Store.Current.Apps.All(a => File.Exists(a.Target)), "apps stay in the panel after undo");
                var u3 = Organiser.UndoLast();
                Check(u3.Restored == 0 && u3.Errors.Count == 1, "nothing left to undo");

                // undo never overwrites something that has since taken the old name
                var res3 = Organiser.Apply(Organiser.Plan());
                File.WriteAllText(Path.Combine(desk, "photo.png"), "newer file");
                var u4 = Organiser.UndoLast();
                Check(res3.Moved == 3 && File.ReadAllText(Path.Combine(desk, "photo.png")) == "newer file" && File.ReadAllText(Path.Combine(desk, "photo (2).png")) == "png"
                      && !File.Exists(Path.Combine(archive, "Images", "photo.png")) && u4.Errors.Count == 1, "undo never overwrites: a taken name gets a numbered copy beside it");
                Check(Organiser.LastUndoable() == null, "that undo is complete, so older tidies stay reachable");
                Check(Organiser.Restored.Contains(Path.Combine(Paths.UserDesktop, "photo (2).png")) && Store.Current.Settings.RestoredPaths.Count == Organiser.Restored.Count, "restored items are remembered (and saved) so auto-tidy leaves them alone");
                Store.Load();
                Check(Organiser.Restored.Contains(Path.Combine(Paths.UserDesktop, "notes.txt")), "the remembered list survives a restart");

                // removing an app sets its shortcut aside
                var victim = Store.Current.Apps[0];
                Organiser.RemoveApp(victim);
                Check(Store.Current.Apps.Count == 2 && !File.Exists(victim.Target) && Directory.GetFiles(Path.Combine(Paths.Shortcuts, "removed")).Length == 1, "removed app's shortcut is set aside, not deleted");

                // status readings: read-only, nothing is changed on the PC
                int level; bool muted;
                bool hasSound = Audio.Get(out level, out muted);
                Check(!hasSound || (level >= 0 && level <= 100), "volume reads as a sensible number (" + (hasSound ? level + "%, muted " + muted : "no sound device") + ")");
                var net = Network.Read();
                Check(net != null && (!net.Online || net.Connected), "network state reads (" + (net.Connected ? (net.Wireless ? "wireless" : "wired") + ", " + (net.Online ? "online" : "no internet") + ", name present: " + (net.Name.Length > 0) : "not connected") + ")");
                int battery; bool charging;
                bool hasBattery = Power.Battery(out battery, out charging);
                Check(!hasBattery || (battery >= 0 && battery <= 100), "battery reads (" + (hasBattery ? battery + "%" : "no battery") + ")");
                var open = OpenWindows.Snapshot();
                Check(open != null && open.All(w => w.Title.Length > 0), "open windows can be listed (" + open.Count + " found, " + open.Count(w => w.AppId.Length > 0) + " with an app identity)");

                // hotkey text
                Check(Hotkey.Describe(ModifierKeys.Control | ModifierKeys.Alt, Key.Space) == "Ctrl+Alt+Space" && Hotkey.Describe(ModifierKeys.None, Key.A) == null, "hotkey description");
                Check(FlyoutWindow.ColumnsFor(1) == 1 && FlyoutWindow.ColumnsFor(3) == 3 && FlyoutWindow.ColumnsFor(4) == 2 && FlyoutWindow.ColumnsFor(7) == 3 && FlyoutWindow.ColumnsFor(12) == 4 && FlyoutWindow.ColumnsFor(40) == 5, "folder pop-out columns");
            }
            catch (Exception ex) { Check(false, "self-test crashed: " + ex); }
            finally
            {
                lines.Add(failures == 0 ? "ALL PASSED" : failures + " FAILED");
                try { File.WriteAllLines(reportFile, lines, Encoding.UTF8); } catch { }
                try { Directory.Delete(root, true); } catch { }
            }
            return failures == 0 ? 0 : 1;
        }
    }
}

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
// Updates.Running reads this: it must match the release tag, or every copy offers itself the update it already is.
// setup\Setup.cs carries the same number.
[assembly: System.Reflection.AssemblyVersion("0.4.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.4.1.0")]

namespace Slate
{
    public static class SlateApp
    {
        static SidebarWindow sidebar;
        static SettingsWindow settings;
        static SwitcherWindow switcher;
        static System.Windows.Forms.NotifyIcon tray;
        static System.Windows.Forms.ContextMenuStrip trayMenu;
        static readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();

        // For the feature files: the panel (null before it is built, and in --selftest) and the switcher (null until first used).
        public static SidebarWindow Sidebar { get { return sidebar; } }
        public static SwitcherWindow Switcher { get { return switcher; } }

        // Brings the window switcher up. heldShortcut names the keys being held, so letting go of them switches.
        public static void SummonSwitcher(string heldShortcut)
        {
            try
            {
                if (switcher == null) switcher = new SwitcherWindow();
                switcher.Shortcut = heldShortcut ?? "";
                switcher.Summon();
            }
            catch (Exception ex) { Log.Write("switcher failed to open: " + ex); }
        }
        static DispatcherTimer tidyTimer;
        static int tidyRetries;
        static DispatcherTimer glassSave;
        static Mutex mutex;

        [STAThread]
        public static int Main(string[] args)
        {
            // Slate.exe is built by csc alone, with no TargetFramework attribute and no app.config, so .NET may treat it as an
            // old app and keep WPF's 4.7.1+ accessibility features (live region announcements among them) switched off. Opt in
            // before any WPF type reads the switches. Each level needs the ones before it.
            AppContext.SetSwitch("Switch.UseLegacyAccessibilityFeatures", false);
            AppContext.SetSwitch("Switch.UseLegacyAccessibilityFeatures.2", false);
            AppContext.SetSwitch("Switch.UseLegacyAccessibilityFeatures.3", false);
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
            // The tray host (when on) answers to the taskbar's window class, so it goes first: otherwise Windows would send the restore to it.
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                try { TrayHost.Shutdown(); } catch { }
                try { if (TaskbarControl.Hidden) TaskbarControl.Restore(); } catch { }
            };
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
                Hotkey.Suspended = () => settings != null && settings.IsVisible && settings.CapturingHotkey; // a shortcut being chosen does nothing
                Hotkey.SetHandler("panel", () => sidebar.ToggleFromHotkey());
                Hotkey.SetHandler("switcher", () => SummonSwitcher(Hotkey.Binding(Store.Current.Settings, "switcher")));
                Hotkey.SetHandler("launcher", () => Launcher.Summon());
                // With the tray host on and the status rows on show, the tray lives in the panel, so the shortcut opens that.
                // Otherwise (host off, or the clock not in the panel) it shows Explorer's tray. The Peek button in the panel always does.
                Hotkey.SetHandler("tray", () => { if (TrayHost.Active && sidebar.StatusShown) { if (!sidebar.IsPanelOpen) sidebar.ToggleFromHotkey(); } else TaskbarControl.Peek(); });
                var refused = Hotkey.RegisterAll();
                if (refused.Contains("panel"))
                {
                    // The saved shortcut belongs to another app on this PC: fall back to the first free one that is not another Slate shortcut.
                    var st0 = Store.Current.Settings;
                    var was = st0.Hotkey;
                    string free = null;
                    foreach (var c in new[] { "Ctrl+Alt+Space", "Ctrl+Shift+Space", "Ctrl+Alt+P" })
                    {
                        if (c == was || Hotkey.ConflictWith(st0, "panel", c) != null) continue;
                        Hotkey.SetBinding(st0, "panel", c);
                        if (Hotkey.Register("panel")) { free = c; break; }
                    }
                    // Nothing free (another app may hold the keys only briefly, as at sign-in): put the user's own key back and save nothing,
                    // so the page says "Not available" rather than "Off" and the next start tries it again.
                    if (free == null) { Hotkey.SetBinding(st0, "panel", was); Hotkey.Register("panel"); }
                    Log.Write("hotkey " + was + " not available, using " + (free ?? "none"));
                    refused.Remove("panel");
                    if (free != null) Store.Commit(); // only a fallback that was actually registered is kept
                }
                foreach (var id in refused) Log.Write("shortcut " + id + " not available: " + Hotkey.Binding(Store.Current.Settings, id));
                if (Environment.GetEnvironmentVariable("SLATE_DIAG") == "1") Log.Write("shortcuts: " + string.Join(", ", Hotkey.Actions.Select(a => a.Id + "=" + Hotkey.Binding(Store.Current.Settings, a.Id) + " " + Hotkey.State(a.Id))));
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
                Features.Init(); // every feature file, once the panel, the shortcuts and the tray icon exist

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
                        foreach (var id in Hotkey.RegisterAll()) Log.Write("shortcut " + id + " not available after recovery: " + Hotkey.Binding(st, id));
                        KeyboardHook.Apply(st.AltTabReplace);
                        TrayHost.Apply(st.TrayIcons);
                        Ext.RunSettingsChanged(st); // the features were set up from the stand-in settings: give them the real ones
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
            steps.Enqueue(() => { Snap(settings, f("08-prefs")); settings.ShowTab("keys"); });
            steps.Enqueue(() => { Snap(settings, f("08b-shortcuts")); settings.ShowTab("apps"); settings.DebugPicker(); });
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
            Features.Shutdown(); // first: the tray host must be gone before the taskbar is asked to come back (it shares the taskbar's window class)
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
            bool autostart = s.Autostart, hide = s.HideDesktopIcons, auto = s.AutoTidy, noBar = s.HideTaskbar, altTab = s.AltTabReplace, trayIcons = s.TrayIcons;
            var keysBefore = Hotkey.Actions.ToDictionary(a => a.Id, a => Hotkey.Binding(s, a.Id));
            var storedBefore = Hotkey.Actions.ToDictionary(a => a.Id, a => Hotkey.Stored(s, a.Id));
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
            if (s.AltTabReplace != altTab) KeyboardHook.Apply(s.AltTabReplace);
            if (s.TrayIcons != trayIcons) TrayHost.Apply(s.TrayIcons);
            // Shortcuts: each changed one is checked and registered; one Windows will not give is put back as it was.
            foreach (var a in Hotkey.Actions)
            {
                var now = Hotkey.Binding(s, a.Id);
                if (now == keysBefore[a.Id]) continue;
                string other = now.Length > 0 ? Hotkey.ConflictWith(s, a.Id, now) : null;
                if (now.Length > 0 && Hotkey.ReservedByWindows(now)) problem = "Windows keeps " + Hotkey.Display(now) + " for itself. Pick a different shortcut.";
                else if (other != null) problem = Hotkey.Display(now) + " is already used for " + Hotkey.Find(other).Label + ". Pick a different shortcut.";
                else if (Hotkey.Register(a.Id)) continue;
                else problem = Hotkey.Display(now) + " is already used by Windows or another app. Pick a different shortcut.";
                Hotkey.Restore(s, a.Id, storedBefore[a.Id]);
                Hotkey.Register(a.Id);
            }
            Store.Commit();
            Ext.RunSettingsChanged(s);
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
            var menu = trayMenu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Open settings", null, (s, e) => ShowSettings("apps"));
            menu.Items.Add("Tidy desktop...", null, (s, e) => ShowSettings("tidy"));
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("Quit Slate", null, (s, e) => Quit());
            menu.Opening += (s, e) => Ext.ExtendTray(menu); // features add their entries (Tag "ext") each time it opens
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

                Foundation(root);
                Features.SelfTest(Check, root);
                A11y.SelfTest(Check, root);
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

        // 0.4: saved data from older versions, shortcuts, smart groups, displays and the extension points.
        static void Foundation(string root)
        {
            var json = new System.Web.Script.Serialization.JavaScriptSerializer();
            Func<string, State> load = text => { File.WriteAllText(Paths.StateFile, text); Store.Load(); return Store.Current; };

            // a 0.3 file keeps both of its shortcuts; only a fresh install gets the new switcher default
            var old = load("{\"Settings\":{\"Hotkey\":\"Ctrl+Alt+Space\",\"SwitcherHotkey\":\"Ctrl+Alt+Shift+Win+S\"}}");
            Check(Hotkey.Binding(old.Settings, "panel") == "Ctrl+Alt+Space" && Hotkey.Binding(old.Settings, "switcher") == "Ctrl+Alt+Shift+Win+S", "a 0.3 file keeps its panel and switcher shortcuts");
            Check(new Settings().SwitcherHotkey == Hotkey.SwitcherDefault && Hotkey.DefaultSwitcherFor(new[] { "en-NZ", "fr-FR" }) == "Alt+Oem3" && Hotkey.DefaultSwitcherFor(new[] { "en-US", "ja-JP" }) == "Ctrl+Alt+Oem3", "fresh installs get Alt+` for the switcher (Ctrl+Alt+` where an input method uses Alt+`): " + Hotkey.SwitcherDefault);
            Check(Hotkey.Binding(old.Settings, "launcher") == "Alt+Shift+Space" && Hotkey.Binding(old.Settings, "tray") == "" && old.Settings.Hotkeys.Count == 0, "a shortcut with nothing saved uses its default, also in a 0.3 file (existing users get the launcher key on purpose, see decisions)");
            Check(old.Settings.DataVersion == 1 && old.Settings.GroupOpen == "hover" && old.Settings.CheckForUpdates && old.Settings.TrackUsage && !old.Settings.AltTabReplace && !old.Settings.TrayIcons && old.Settings.Monitor == "", "new settings start at their defaults, and the data is marked as this version");

            old.Settings.Hotkeys["launcher"] = "";
            Store.Save(); Store.Load();
            Check(Store.Current.Settings.Hotkeys.ContainsKey("launcher") && Hotkey.Binding(Store.Current.Settings, "launcher") == "", "a shortcut turned off stays off after a restart");
            var nulls = load("{\"Settings\":{\"Hotkeys\":null,\"GroupOpen\":\"sideways\",\"Monitor\":null,\"SwitcherHotkey\":null}}");
            Check(nulls.Settings.Hotkeys != null && nulls.Settings.Hotkeys.Count == 0 && nulls.Settings.GroupOpen == "hover" && nulls.Settings.Monitor == "" && nulls.Settings.SwitcherHotkey == "", "missing or odd values are mended");
            var pinned = load("{\"Settings\":{\"Hotkey\":\"Ctrl+Alt+Space\",\"Hotkeys\":{\"panel\":\"Ctrl+P\",\"switcher\":\"Ctrl+S\",\"launcher\":\"Ctrl+Alt+L\"}}}");
            Check(!pinned.Settings.Hotkeys.ContainsKey("panel") && !pinned.Settings.Hotkeys.ContainsKey("switcher") && Hotkey.Binding(pinned.Settings, "launcher") == "Ctrl+Alt+L" && Hotkey.Binding(pinned.Settings, "panel") == "Ctrl+Alt+Space", "the panel and switcher shortcuts are only ever kept in their own fields");
            // 0.3 could move the panel to Alt+Shift+Space when its own key was taken: the launcher then starts off instead of clashing
            var moved = load("{\"Settings\":{\"Hotkey\":\"Alt+Shift+Space\",\"SwitcherHotkey\":\"Ctrl+Alt+Shift+Win+S\"}}");
            Check(Hotkey.Binding(moved.Settings, "launcher") == "" && Hotkey.Binding(moved.Settings, "panel") == "Alt+Shift+Space", "a new shortcut whose default is already one of the user's own starts off");

            // unknown things in the file are ignored or made ordinary, and no app is ever dropped
            var odd = load("{\"Bogus\":1,\"Settings\":{\"Nope\":true},\"Groups\":[{\"Id\":\"w\",\"Name\":\"Weird\",\"Kind\":\"weird\"},{\"Id\":\"r\",\"Name\":\"Recent\",\"Kind\":\"recent\"}],"
                + "\"Apps\":[{\"Id\":\"a1\",\"Name\":\"One\",\"Kind\":\"file\",\"Target\":\"C:\\\\one.exe\",\"GroupId\":\"w\"},{\"Id\":\"a2\",\"Name\":\"Two\",\"Kind\":\"file\",\"Target\":\"C:\\\\two.exe\",\"GroupId\":\"r\"}]}");
            var weird = odd.Groups.FirstOrDefault(g => g.Id == "w");
            var recent = odd.Groups.FirstOrDefault(g => g.Id == "r");
            Check(odd.Apps.Count == 2 && weird != null && weird.Kind == "" && recent != null && recent.Kind == "recent", "a file with unknown fields loads, keeps every app, and an unknown group kind becomes ordinary");
            Check(odd.Apps.First(a => a.Id == "a1").GroupId == "w" && odd.Apps.First(a => a.Id == "a2").GroupId == "apps", "an app saved in a smart group goes back to Apps");
            var visible = odd.Apps.ToList();
            Check(GroupMembers.IsSmart(recent) && !GroupMembers.IsSmart(weird) && GroupMembers.For(recent, visible).Count == 0 && GroupMembers.For(weird, visible).Select(a => a.Id).SequenceEqual(new[] { "a1" }), "a smart group with nothing to work it out is empty; an ordinary one lists its members");
            GroupMembers.Resolvers["recent"] = (g, v) => v.Take(1).ToList();
            bool raised = false;
            Action onChange = () => raised = true;
            GroupMembers.Changed += onChange;
            GroupMembers.RaiseChanged();
            GroupMembers.Changed -= onChange;
            Check(GroupMembers.For(recent, visible).Count == 1 && raised, "a smart group shows what its resolver picks, and can say when that changes");
            GroupMembers.Resolvers.Remove("recent");
            var once = json.Serialize(Store.Current);
            Store.Normalise(); Store.Normalise();
            Check(json.Serialize(Store.Current) == once, "tidying the saved data twice changes nothing the second time");

            // new entries can go straight into a group, but never into a smart one
            var adds = Path.Combine(root, "adds");
            Directory.CreateDirectory(adds);
            string f1 = Path.Combine(adds, "one.txt"), f2 = Path.Combine(adds, "two.txt");
            File.WriteAllText(f1, "1"); File.WriteAllText(f2, "2");
            int n1 = Organiser.AddApps(new[] { Tuple.Create("file", f1, (string)null) }, "manual", "w");
            int n2 = Organiser.AddApps(new[] { Tuple.Create("file", f2, (string)null) }, "manual", "r");
            Check(n1 == 1 && n2 == 1 && Store.Current.Apps.First(a => a.Target == f1).GroupId == "w" && Store.Current.Apps.First(a => a.Target == f2).GroupId == "apps", "added apps land in the chosen group, and a smart group sends them to Apps");
            AppEntry heard = null;
            Action<AppEntry> listen = a => heard = a;
            Shell.Launched += listen;
            try { Shell.Launch(new AppEntry { Id = "", Name = "Gone", Kind = "file", Target = Path.Combine(adds, "missing.exe") }); } catch (FileNotFoundException) { }
            Shell.Launched -= listen;
            Check(heard == null, "a launch that fails is not reported as a launch");

            // shortcut names, including the wider key set
            Func<ModifierKeys, Key, string, bool> round = (m, k, text) =>
            {
                uint mods, vk;
                return Hotkey.Describe(m, k) == text && Hotkey.TryParse(text, out mods, out vk) && vk == (uint)KeyInterop.VirtualKeyFromKey(k);
            };
            Check(round(ModifierKeys.Control | ModifierKeys.Alt, Key.Space, "Ctrl+Alt+Space") && round(ModifierKeys.Alt, Key.Tab, "Alt+Tab") && round(ModifierKeys.Alt, Key.Oem3, "Alt+Oem3")
                  && round(ModifierKeys.Control | ModifierKeys.Shift, Key.Left, "Ctrl+Shift+Left") && round(ModifierKeys.Windows, Key.PageUp, "Win+PageUp") && round(ModifierKeys.None, Key.F13, "F13")
                  && round(ModifierKeys.Control, Key.NumPad5, "Ctrl+NumPad5") && round(ModifierKeys.Control | ModifierKeys.Alt, Key.D7, "Ctrl+Alt+7") && round(ModifierKeys.Alt, Key.OemTilde, "Alt+Oem3"), "shortcut names round trip, PageUp and the OEM keys by their own names");
            Check(Hotkey.Describe(ModifierKeys.Shift, Key.Tab) == null && Hotkey.Describe(ModifierKeys.None, Key.A) == null && Hotkey.Describe(ModifierKeys.Control, Key.Escape) == null && Hotkey.Describe(ModifierKeys.Shift, Key.F5) == "Shift+F5", "keys that cannot be a shortcut on their own are refused");
            uint om, ov;
            Check(Hotkey.TryParse("Ctrl+Alt+Shift+Win+S", out om, out ov) && om == 0xF && ov == 0x53 && Hotkey.TryParse("ctrl+alt+space", out om, out ov) && !Hotkey.TryParse("Ctrl+Nonsense", out om, out ov) && !Hotkey.TryParse("", out om, out ov), "saved shortcuts from older versions still read");
            Check(Hotkey.ReservedByWindows("Alt+Tab") && Hotkey.ReservedByWindows("Alt+Space") && Hotkey.ReservedByWindows("Alt+F4") && Hotkey.ReservedByWindows("Ctrl+Alt+Delete") && Hotkey.ReservedByWindows("Win+L") && !Hotkey.ReservedByWindows("Ctrl+Alt+Space"), "keys Windows keeps for itself are known");
            Check(Hotkey.ReservedByWindows("Ctrl+Alt+Shift+Win+D") && Hotkey.ReservedByWindows("Ctrl+Alt+Shift+Win+Space") && Hotkey.ReservedByWindows("Ctrl+Alt+Shift+Win+W") && !Hotkey.ReservedByWindows("Ctrl+Alt+Shift+Win+S") && !Hotkey.ReservedByWindows("Ctrl+Alt+Shift+D")
                  && Hotkey.OfficeKeyHeld(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows) && !Hotkey.OfficeKeyHeld(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift), "the letters Windows keeps on Ctrl+Alt+Shift+Win (the Office key) are refused, the rest are free");
            var meh = ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift;
            Check(Hotkey.Describe(Hotkey.WithWin(meh, true), Key.A) == "Ctrl+Alt+Shift+Win+A" && Hotkey.Describe(Hotkey.WithWin(meh, false), Key.A) == "Ctrl+Alt+Shift+A"
                  && Hotkey.OfficeKeyHeld(Hotkey.WithWin(meh, true)) && Hotkey.WithWin(meh | ModifierKeys.Windows, false) == meh && (Hotkey.HeldModifiers() & ~(meh | ModifierKeys.Windows)) == 0,
                  "a shortcut described with the Win key keeps it, and the live modifier read runs (that it sees Win can only be checked by hand)");
            Check(Hotkey.CommonAppShortcut("Ctrl+C") && Hotkey.CommonAppShortcut("Ctrl+Tab") && Hotkey.CommonAppShortcut("Alt+Left") && !Hotkey.CommonAppShortcut("Ctrl+Alt+C"), "keys most apps use get a warning");
            var ks = new Settings { Hotkey = "Ctrl+Alt+Space", SwitcherHotkey = "Alt+Oem3" };
            Check(Hotkey.ConflictWith(ks, "launcher", "ctrl+alt+space") == "panel" && Hotkey.ConflictWith(ks, "panel", "Ctrl+Alt+Space") == null && Hotkey.ConflictWith(ks, "tray", "Alt+Oem3") == "switcher" && Hotkey.ConflictWith(ks, "tray", "Ctrl+Alt+T") == null, "a shortcut already used by another Slate action is found, never the action itself");
            Hotkey.SetBinding(ks, "tray", "Ctrl+Alt+T"); Hotkey.SetBinding(ks, "switcher", "Alt+F2");
            Check(ks.Hotkeys["tray"] == "Ctrl+Alt+T" && ks.SwitcherHotkey == "Alt+F2" && Hotkey.Stored(ks, "launcher") == null, "each shortcut is saved in its own place");
            Hotkey.Restore(ks, "tray", null);
            Check(!ks.Hotkeys.ContainsKey("tray") && Hotkey.Binding(ks, "tray") == "", "a refused change is put back exactly as it was");
            var shown = Hotkey.Display("Alt+Oem3");
            Check(shown.StartsWith("Alt+") && shown.Length > 4 && shown.IndexOf("Oem", StringComparison.OrdinalIgnoreCase) < 0 && Hotkey.Display("Ctrl+NumPad5") == "Ctrl+Num 5" && Hotkey.Display("") == "", "shortcuts read the way the keyboard shows them (" + shown + ")");
            Check(Hotkey.Actions.Select(a => a.NativeId).Distinct().Count() == Hotkey.Actions.Count && Hotkey.Actions.Select(a => a.Id).SequenceEqual(new[] { "panel", "launcher", "switcher", "tray" })
                  && Hotkey.Actions.Where(a => a.Default != "").All(a => Hotkey.ConflictWith(new Settings(), a.Id, a.Default) == null && !Hotkey.ReservedByWindows(a.Default)), "every shortcut has its own id, and the defaults never clash with each other or with Windows");

            // displays: read-only
            var mons = Monitors.All();
            var wa = SystemParameters.WorkArea;
            var primary = mons.FirstOrDefault(m => m.Primary);
            Func<Rect, bool> nearWork = r => Math.Abs(r.Left - wa.Left) < 1.5 && Math.Abs(r.Top - wa.Top) < 1.5 && Math.Abs(r.Width - wa.Width) < 1.5 && Math.Abs(r.Height - wa.Height) < 1.5;
            Check(mons.Count >= 1 && mons.Count(m => m.Primary) == 1 && mons.All(m => m.R > m.L && m.B > m.T && m.Dpi >= 96 && m.Device.Length > 0 && m.Label.StartsWith("Display ")), "displays are listed (" + string.Join("; ", mons.Select(m => m.Label + " " + (m.R - m.L) + "x" + (m.B - m.T) + " at " + m.Dpi + " dpi")) + ")");
            Check(Monitors.WorkAreaDips("") == wa && Monitors.WorkAreaDips("\\\\.\\NOPE") == wa && (primary == null || nearWork(Monitors.WorkAreaDips(primary.Device))), "the main display's work area matches Windows' own figure, an unknown display falls back to it (" + (primary == null ? "?" : Monitors.WorkAreaDips(primary.Device).ToString()) + " vs " + wa + ")");
            WindowSpot spot;
            Check(!Placement.Get(IntPtr.Zero, out spot) && !Placement.Set(IntPtr.Zero, new WindowSpot()) && Monitors.Find("\\\\.\\NOPE") == null, "window placement refuses nonsense quietly");
            Check(Screens.WorkArea.Width > 0 && Screens.Bounds.Width > 0, "the panel's display has a size");

            // the tray menu: what features add is taken out again before the next opening
            var strip = new System.Windows.Forms.ContextMenuStrip();
            strip.Items.Add("Quit Slate");
            Action<System.Windows.Forms.ContextMenuStrip> extra = m => m.Items.Insert(0, new System.Windows.Forms.ToolStripMenuItem("Update") { Tag = "ext" });
            Ext.TrayMenu.Add(extra);
            Ext.TrayMenu.Add(m => { throw new InvalidOperationException("a broken feature"); });
            Ext.ExtendTray(strip); Ext.ExtendTray(strip);
            Check(strip.Items.Count == 2 && strip.Items[0].Text == "Update" && strip.Items[1].Text == "Quit Slate", "tray menu entries from features are added once per opening, and a broken one is skipped");
            Ext.TrayMenu.Clear();
            strip.Dispose();
            Ext.AddSettingsRow("test", 5, w => null);
            Ext.AddSettingsRow("test", 1, w => { throw new InvalidOperationException("broken row"); });
            Check(Ext.BuildRows(null, "test").Count == 0, "a settings row that fails is left out");
            Ext.SettingsRows.RemoveAll(r => r.Page == "test");
        }
    }
}

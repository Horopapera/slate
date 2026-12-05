// SlateSetup: installs Slate for the current user. No administrator rights needed, nothing downloaded.
// Slate.exe travels inside this file. Installing means:
//   1. asking any running Slate to close (it restores the taskbar as it goes)
//   2. copying Slate.exe to %LOCALAPPDATA%\Programs\Slate
//   3. a Start menu shortcut, and an entry under Settings > Apps > Installed apps (with an Uninstall button)
//   4. optionally starting Slate each time you sign in
// Your Slate data (%LOCALAPPDATA%\Slate) is never touched, so installing over an older Slate keeps everything.
//
// Options: /quiet (no window)  /autostart or /noautostart (default: leave as it is)  /norun (do not start Slate after)
//          /dir <folder> /test (copy the program only, for checking the installer itself)
//          /fromupdate (with /quiet, from Slate's "Update now": a failure is shown, and Slate is started again)
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

[assembly: AssemblyTitle("Slate Setup")]
[assembly: AssemblyProduct("Slate")]
[assembly: AssemblyVersion("0.4.0.0")] // the same number as src\Program.cs
[assembly: AssemblyFileVersion("0.4.0.0")]

namespace SlateSetup
{
    public static class Program
    {
        // Read from the attribute above, so the Uninstall entry and the window can never disagree with it.
        static readonly string Version = typeof(Program).Assembly.GetName().Version.ToString(3);
        const string QuitEventName = "Slate.Launcher.Quit";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Slate";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        static string DefaultDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Slate"); } }

        static bool AutostartIsOn()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey, false)) return k != null && k.GetValue("Slate") != null; } catch { return false; }
        }

        static byte[] Payload()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Slate.Payload"))
            {
                if (s == null) throw new InvalidOperationException("This installer is missing its copy of Slate.");
                using (var ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
            }
        }

        // Returns true if a copy had to be stopped by force (it then had no chance to put the taskbar back itself).
        static bool StopRunningSlate(string targetExe)
        {
            bool killed = false;
            EventWaitHandle signal;
            if (EventWaitHandle.TryOpenExisting(QuitEventName, out signal)) { signal.Set(); signal.Dispose(); }
            var until = DateTime.UtcNow.AddSeconds(8);
            while (Process.GetProcessesByName("Slate").Length > 0 && DateTime.UtcNow < until) Thread.Sleep(150);
            // Anything still holding the installed file open has to go, or the copy cannot be replaced.
            foreach (var p in Process.GetProcessesByName("Slate"))
            {
                try { if (string.Equals(p.MainModule.FileName, targetExe, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(3000); killed = true; } } catch { }
            }
            return killed;
        }

        static void CreateShortcut(string lnk, string target)
        {
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            try
            {
                dynamic sc = ((dynamic)shell).CreateShortcut(lnk);
                sc.TargetPath = target;
                sc.WorkingDirectory = Path.GetDirectoryName(target);
                sc.Description = "Slate app panel";
                sc.Save();
                Marshal.ReleaseComObject(sc);
            }
            finally { Marshal.ReleaseComObject(shell); }
        }

        // autostart: true = on, false = off, null = leave as it is.
        public static string Install(string dir, bool? autostart, bool run, bool testOnly)
        {
            var target = Path.Combine(dir, "Slate.exe");
            var bytes = Payload();
            bool killed = !testOnly && StopRunningSlate(target);
            Directory.CreateDirectory(dir);
            var temp = target + ".new";
            File.WriteAllBytes(temp, bytes);
            if (new FileInfo(temp).Length != bytes.Length) throw new IOException("The copy of Slate did not arrive complete.");
            // Swap the new program in. The old one is only let go once the new one is in its place, and a file that is
            // briefly busy (antivirus scanning the new copy, the old Slate still closing) gets a few more tries.
            Exception last = null;
            bool swapped = false;
            for (int attempt = 0; attempt < 12 && !swapped; attempt++)
            {
                try
                {
                    if (File.Exists(target)) File.Replace(temp, target, target + ".old", true);
                    else File.Move(temp, target);
                    swapped = true;
                }
                catch (Exception ex) { last = ex; Thread.Sleep(300); }
            }
            if (!swapped)
            {
                try { File.Delete(temp); } catch { }
                throw new IOException("Slate could not be updated because its program file is in use. The existing Slate was left as it is.", last);
            }
            try { File.Delete(target + ".old"); } catch { }
            if (testOnly) return target;

            CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Slate.lnk"), target);
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "Slate");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "Slate");
                k.SetValue("InstallLocation", dir);
                k.SetValue("DisplayIcon", target);
                k.SetValue("UninstallString", "\"" + target + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + target + "\" --uninstall /quiet");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(bytes.Length / 1024), RegistryValueKind.DWord);
            }
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (k != null)
                {
                    if (autostart == true || (autostart == null && k.GetValue("Slate") != null)) k.SetValue("Slate", "\"" + target + "\""); // on, or already on: point it at this copy
                    else if (autostart == false) k.DeleteValue("Slate", false);
                }
            }
            if (run) Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, WorkingDirectory = dir });
            else if (killed) Process.Start(new ProcessStartInfo(target, "--restore-taskbar") { UseShellExecute = true, WorkingDirectory = dir }); // nobody else will put the taskbar back
            return target;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            bool quiet = args.Contains("/quiet", StringComparer.OrdinalIgnoreCase), test = args.Contains("/test", StringComparer.OrdinalIgnoreCase);
            bool run = !args.Contains("/norun", StringComparer.OrdinalIgnoreCase);
            bool? autostart = args.Contains("/autostart", StringComparer.OrdinalIgnoreCase) ? true : args.Contains("/noautostart", StringComparer.OrdinalIgnoreCase) ? false : (bool?)null;
            string dir = DefaultDir;
            int at = Array.FindIndex(args, a => a.Equals("/dir", StringComparison.OrdinalIgnoreCase));
            if (at >= 0 && at + 1 < args.Length) dir = args[at + 1];

            // Started from inside another app's package, the install would land in that app's private copy of AppData
            // and the registry, not the real ones (see src\Outside.cs). Hand over to a copy started outside it.
            if (!test && Slate.Outside.Package() != null && Slate.Outside.Relaunch(args)) return 0;

            if (quiet || test)
            {
                try { Install(dir, autostart, run && !test, test); return 0; }
                catch (Exception ex)
                {
                    try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "SlateSetup.log"), DateTime.Now.ToString("s") + " " + ex + Environment.NewLine); } catch { }
                    // Started by Slate's own "Update now", which quit Slate (or was stopped above): nobody else would bring it
                    // back or say why it went. Start whichever copy is in place (the old one if the swap failed) and say so.
                    if (args.Contains("/fromupdate", StringComparer.OrdinalIgnoreCase) && !test)
                    {
                        bool back = false;
                        try
                        {
                            var exe = Path.Combine(dir, "Slate.exe");
                            if (Process.GetProcessesByName("Slate").Length == 0 && File.Exists(exe)) { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = dir }); back = true; }
                        }
                        catch { }
                        try { MessageBox.Show("Slate could not be updated.\n\n" + ex.Message + (back ? "\n\nSlate has been started again." : ""), "Slate Setup", MessageBoxButton.OK, MessageBoxImage.Warning); } catch { }
                    }
                    return 1;
                }
            }

            var app = new Application();
            var ink = new SolidColorBrush(Color.FromRgb(0xF4, 0xF6, 0xFB));
            var soft = new SolidColorBrush(Color.FromArgb(0xB8, 0xF4, 0xF6, 0xFB));
            var accent = new SolidColorBrush(Color.FromRgb(0x7C, 0xC4, 0xFF));
            var body = new StackPanel { Margin = new Thickness(30, 26, 30, 24) };
            body.Children.Add(new TextBlock { Text = "Install Slate", FontSize = 30, FontWeight = FontWeights.Bold, Foreground = ink, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") });
            var blurb = new TextBlock { Text = "A glass side panel for your apps and open windows, and a clear desktop. Version " + Version + ".\n\nSlate installs for you only, with no administrator rights. If Slate is already here, this updates it and keeps all your apps, groups and settings.", Foreground = soft, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 18) };
            body.Children.Add(blurb);
            var auto = new CheckBox { Content = "Start Slate when I sign in to Windows", IsChecked = File.Exists(Path.Combine(dir, "Slate.exe")) ? AutostartIsOn() : true /* an update keeps your choice */, Foreground = ink, FontSize = 13.5, Margin = new Thickness(0, 0, 0, 8) };
            var start = new CheckBox { Content = "Open Slate when this finishes", IsChecked = true, Foreground = ink, FontSize = 13.5, Margin = new Thickness(0, 0, 0, 22) };
            body.Children.Add(auto);
            body.Children.Add(start);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "Cancel", MinWidth = 96, Height = 34, Margin = new Thickness(0, 0, 10, 0), IsCancel = true };
            var go = new Button { Content = "Install", MinWidth = 120, Height = 34, IsDefault = true, Background = accent, FontWeight = FontWeights.SemiBold };
            buttons.Children.Add(cancel);
            buttons.Children.Add(go);
            body.Children.Add(buttons);

            var win = new Window
            {
                Title = "Slate Setup", Width = 500, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = new SolidColorBrush(Color.FromRgb(0x16, 0x1A, 0x26)),
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), Content = body,
            };
            int result = 1;
            cancel.Click += (s, e) => win.Close();
            go.Click += (s, e) =>
            {
                if ((string)go.Content == "Close") { win.Close(); return; }
                go.IsEnabled = false; cancel.IsEnabled = false;
                try
                {
                    var target = Install(dir, auto.IsChecked == true, start.IsChecked == true, false);
                    result = 0;
                    blurb.Text = "Slate is installed.\n\nYou will find it in the Start menu, and under Settings, Apps, Installed apps if you ever want to remove it.\n\nInstalled to " + Path.GetDirectoryName(target);
                    auto.Visibility = Visibility.Collapsed; start.Visibility = Visibility.Collapsed; cancel.Visibility = Visibility.Collapsed;
                    go.Content = "Close";
                }
                catch (Exception ex)
                {
                    blurb.Text = "Slate could not be installed.\n\n" + ex.Message;
                    cancel.Content = "Close";
                    cancel.IsEnabled = true;
                }
                go.IsEnabled = true;
            };
            app.Run(win);
            return result;
        }
    }
}

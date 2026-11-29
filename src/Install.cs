// Slate: the parts of installing that live inside Slate itself.
//   --quit        asks a running Slate to close politely (it restores the taskbar on the way out)
//   --uninstall   removes Slate from this PC; your apps list, shortcuts and tidy history are kept
//   --make-icon   draws Slate's icon to an .ico file (used when building)
// The installer proper is a separate small program, SlateSetup.exe (setup\Setup.cs), which carries Slate.exe inside it.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Slate
{
    public static class Installer
    {
        public const string QuitEventName = "Slate.Launcher.Quit";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Slate";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string InstallDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Slate"); } }
        static string StartMenuShortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Slate.lnk"); } }

        static int OtherSlateProcesses()
        {
            int me = Process.GetCurrentProcess().Id;
            return Process.GetProcessesByName("Slate").Count(p => p.Id != me);
        }

        // Returns true when no other Slate is left running.
        public static bool AskRunningSlateToQuit(int waitMilliseconds)
        {
            EventWaitHandle signal;
            if (EventWaitHandle.TryOpenExisting(QuitEventName, out signal)) { signal.Set(); signal.Dispose(); }
            var until = DateTime.UtcNow.AddMilliseconds(waitMilliseconds);
            while (OtherSlateProcesses() > 0 && DateTime.UtcNow < until) Thread.Sleep(150);
            return OtherSlateProcesses() == 0;
        }

        public static int Uninstall(bool quiet)
        {
            try
            {
                if (!quiet)
                {
                    var answer = MessageBox.Show(
                        "Remove Slate from this PC?\n\n" +
                        "Your apps list, the shortcuts Slate tidied away and your tidy history are kept in\n" + Paths.DataDir + "\n\n" +
                        "If you want your shortcuts back on the desktop, cancel, open Slate, and use Undo on the Tidy page first.",
                        "Uninstall Slate", MessageBoxButton.OKCancel, MessageBoxImage.Question);
                    if (answer != MessageBoxResult.OK) return 1;
                }
                AskRunningSlateToQuit(8000);
                // If Slate was not running (or did not answer) the taskbar may still be hidden from an earlier run.
                try
                {
                    Store.Load();
                    TaskbarControl.Enforce(false);
                    if (Store.Current.Settings.HideDesktopIcons) Shell.SetDesktopIconsHidden(false); // do not leave the desktop icons hidden with no Slate to show them
                }
                catch { }

                try { using (var run = Registry.CurrentUser.OpenSubKey(RunKey, true)) { if (run != null) run.DeleteValue("Slate", false); } } catch { }
                try { if (File.Exists(StartMenuShortcut)) File.Delete(StartMenuShortcut); } catch { }
                try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }

                // The program folder cannot delete itself while this copy is running, so a short-lived command does it just after.
                var me = Process.GetCurrentProcess().MainModule.FileName;
                if (Paths.IsInside(me, InstallDir))
                {
                    // Say so first: this program has to have closed before its own folder can be removed.
                    if (!quiet) MessageBox.Show("Slate has been removed.\n\nYour Slate data is still in\n" + Paths.DataDir, "Uninstall Slate", MessageBoxButton.OK, MessageBoxImage.Information);
                    var psi = new ProcessStartInfo("cmd.exe", "/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"" + InstallDir + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden };
                    Process.Start(psi);
                    return 0;
                }
                if (!quiet) MessageBox.Show("Slate has been removed.\n\nYour Slate data is still in\n" + Paths.DataDir, "Uninstall Slate", MessageBoxButton.OK, MessageBoxImage.Information);
                return 0;
            }
            catch (Exception ex)
            {
                if (!quiet) MessageBox.Show("Slate could not be removed completely.\n\n" + ex.Message, "Uninstall Slate", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 2;
            }
        }

        // Slate's icon: a dark rounded tile, a light rounded outline, and the accent bar on its left.
        public static int MakeIcon(string path)
        {
            try
            {
                const int size = 256;
                var tile = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(58), Background = new SolidColorBrush(Color.FromRgb(0x16, 0x1A, 0x26)) };
                var outline = new Border { Width = 150, Height = 150, CornerRadius = new CornerRadius(42), BorderBrush = new SolidColorBrush(Color.FromRgb(0xF4, 0xF6, 0xFB)), BorderThickness = new Thickness(13) };
                outline.Child = new Border { Width = 34, CornerRadius = new CornerRadius(12), Margin = new Thickness(17), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Color.FromRgb(0x7C, 0xC4, 0xFF)) };
                tile.Child = outline;
                tile.Measure(new Size(size, size));
                tile.Arrange(new Rect(0, 0, size, size));
                var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(tile);
                byte[] png;
                using (var ms = new MemoryStream())
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(rtb));
                    enc.Save(ms);
                    png = ms.ToArray();
                }
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                using (var fs = File.Create(path))
                using (var w = new BinaryWriter(fs))
                {
                    w.Write((short)0); w.Write((short)1); w.Write((short)1);   // icon file, one picture
                    w.Write((byte)0); w.Write((byte)0);                       // 256 by 256
                    w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(png.Length); w.Write(22);
                    w.Write(png);
                }
                return 0;
            }
            catch (Exception ex) { Log.Write("make icon failed: " + ex.Message); return 1; }
        }
    }
}

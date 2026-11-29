// Some apps (the packaged Claude desktop app is one) run the programs they start inside their own "package". Windows
// then quietly redirects those programs' AppData files and registry writes into the package's private storage. A Slate
// started that way reads and saves a different copy of its list from the Slate that Windows starts at sign-in, which
// once made the whole list seem to vanish after a restart. So Slate never runs inside someone else's package: if it
// finds itself in one, it starts a fresh copy of itself outside (through the Windows management service) and steps aside.
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Slate
{
    public static class Outside
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetCurrentPackageFullName(ref int length, StringBuilder name);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int GetFinalPathNameByHandleW(Microsoft.Win32.SafeHandles.SafeFileHandle file, StringBuilder path, int length, int flags);

        // The package this process is running inside, or null when it is running normally.
        // A program started by a packaged app does not always carry the package's name, yet its files are still
        // redirected. So besides asking Windows, write a small probe file to AppData and see where it really landed.
        public static string Package()
        {
            try
            {
                int n = 0;
                int rc = GetCurrentPackageFullName(ref n, null);
                if (rc == 122 && n > 0) // 15700: not in a package. 122: "here is how long the name is"
                {
                    var sb = new StringBuilder(n);
                    if (GetCurrentPackageFullName(ref n, sb) == 0) return sb.ToString();
                }
            }
            catch { } // Windows without this call: fall through to the probe
            try
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var probe = System.IO.Path.Combine(local, "Slate-probe-" + Guid.NewGuid().ToString("N") + ".tmp");
                string landed;
                using (var f = new System.IO.FileStream(probe, System.IO.FileMode.CreateNew, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None, 16, System.IO.FileOptions.DeleteOnClose))
                {
                    var sb = new StringBuilder(1024);
                    int len = GetFinalPathNameByHandleW(f.SafeFileHandle, sb, sb.Capacity, 0);
                    landed = len > 0 && len < sb.Capacity ? sb.ToString() : "";
                }
                if (landed.StartsWith(@"\\?\")) landed = landed.Substring(4);
                if (landed.Length == 0 || landed.Equals(probe, StringComparison.OrdinalIgnoreCase)) return null;
                // e.g. ...\AppData\Local\Packages\<package>\LocalCache\Local\Slate-probe-....tmp
                int at = landed.IndexOf(@"\Packages\", StringComparison.OrdinalIgnoreCase);
                if (at < 0 || landed.IndexOf(@"\LocalCache\", at, StringComparison.OrdinalIgnoreCase) < 0) return null; // some other alias for the same place
                var rest = landed.Substring(at + 10);
                return rest.Substring(0, rest.IndexOf('\\'));
            }
            catch { return null; }
        }

        static string Quote(string a) { return a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0 ? a : "\"" + a.Replace("\"", "\\\"") + "\""; }

        // Starts this same program, with the same arguments, outside the package. True when the new copy was started.
        public static bool Relaunch(string[] args)
        {
            try
            {
                var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                var line = Quote(exe) + (args.Length > 0 ? " " + string.Join(" ", args.Select(Quote)) : "");
                dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator"));
                dynamic service = locator.ConnectServer(".", "root\\cimv2");
                dynamic cls = service.Get("Win32_Process");
                dynamic input = cls.Methods_.Item("Create").InParameters.SpawnInstance_();
                input.CommandLine = line;
                dynamic result = cls.ExecMethod_("Create", input);
                return (int)result.ReturnValue == 0;
            }
            catch { return false; }
        }
    }
}

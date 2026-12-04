// Slate core: data model, storage, shell integration, desktop organiser, wallpaper glass.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Slate
{
    public class AppEntry
    {
        public string Id = "";
        public string Name = "";
        public string Kind = "lnk";      // lnk | file | aumid
        public string Target = "";       // lnk: shortcut kept in Slate's library; file: any path; aumid: app id
        public string GroupId = "apps";
        public string Source = "manual"; // desktop | manual | installed
        public bool Hidden;
    }

    public class Group
    {
        public string Id = "";
        public string Name = "";
        public bool Collapsed;
        public string Icon = "";         // the animated icon on its tile: "" = chosen from the name, "none", or star | bolt | cube | grid
        public string Kind = "";         // "" = ordinary | "recent" | "frequent": a smart group, whose members are worked out (GroupMembers), never stored
        public bool RestoreLayout;       // "Open all" puts the windows back where Layout says
        public List<WindowSpot> Layout;  // null = no positions remembered
    }

    // Where one window of a group's app sat: WINDOWPLACEMENT.rcNormalPosition in workspace pixels, its display and that display's DPI.
    public class WindowSpot
    {
        public string AppId = "";
        public int Index;                // the app's nth window, in the order they were found
        public int ShowCmd;
        public int Left, Top, Right, Bottom;
        public string Monitor = "";
        public int Dpi;
    }

    public class Settings
    {
        public string Side = "left";     // left | right
        public string Mode = "rail";     // rail | autohide | widget (a small floating icon the rail unrolls from)
        public double WidgetX = -1, WidgetY = -1; // where the floating icon sits, in screen units; -1 = not placed yet
        public bool Autostart;
        public bool AutoTidy;
        public bool HideDesktopIcons;
        public string ArchiveDir = "";
        public string Hotkey = "Ctrl+Alt+Space";
        // Brings the window switcher up at the pointer. Alt+` on a fresh install (Ctrl+Alt+` where an input method uses Alt+`).
        // Every file saved by 0.3 already holds this field (0.3's default was "Ctrl+Alt+Shift+Win+S"), so those users keep theirs.
        public string SwitcherHotkey = global::Slate.Hotkey.SwitcherDefault;
        public string Accent = "#7CC4FF";
        public string GlassStyle = "frosted"; // clear | frosted | dark | custom (a preset name; the two numbers below are what is applied)
        public int GlassBlur = 100;      // 0 = clear, 100 = fully frosted
        public int GlassTint = 34;       // 0 = no tint, 100 = darkest
        public bool EdgeLens = true;     // the clear, slightly bent ring around the frosted glass
        public bool ShowOpenWindows = true; // stage two: list open windows in the panel, like a taskbar
        public bool OpenCollapsed = true;   // the Open folder is closed until clicked, like any other group
        public bool ShowStatusAlways;       // clock, volume and network in the panel even while the Windows taskbar is showing
        public bool OpenShowsAll;           // false: only windows whose app is not in the panel. true: everything that is open
        public bool HideTaskbar;            // stage two: hide the Windows taskbar while Slate runs
        public int TaskbarStateBefore = -1; // the taskbar's own auto-hide setting before Slate hid it (-1 = Slate has not touched it)
        public bool FirstRunDone;
        public bool SeededFavourites;
        public List<string> RestoredPaths = new List<string>(); // items put back by Undo that auto-tidy must leave alone
        public Dictionary<string, string> Hotkeys = new Dictionary<string, string>(); // shortcut action id -> keys. Missing = the action's default, "" = off. "panel" and "switcher" live in the two fields above
        public bool AltTabReplace;          // a low-level hook takes Alt+Tab for Slate's switcher (off by default)
        public string GroupOpen = "hover";  // hover | click: how a group's pop-out opens
        public bool TrayIcons;              // experimental: other apps' tray icons drawn in the panel (off by default)
        public bool CheckForUpdates = true; // once a day, nothing about the user or the PC is sent
        public bool MediaControls = true;
        public bool WindowPreviews = true;
        public bool TrackUsage = true;      // remember launches for Recent and Frequent groups (kept on this PC only)
        public string Monitor = "";         // the panel's display (device name such as \\.\DISPLAY2); "" = the main display
        public int DataVersion;             // 0 = written by 0.3 or earlier; Normalise sets the current version
    }

    public class State
    {
        public List<AppEntry> Apps = new List<AppEntry>();
        public List<Group> Groups = new List<Group>();
        public Settings Settings = new Settings();
    }

    public static class Paths
    {
        public static string DataDir;
        public static string UserDesktop;
        public static string PublicDesktop;   // may be null in test mode
        public static bool TestMode;

        static Paths()
        {
            var data = Environment.GetEnvironmentVariable("SLATE_DATA_DIR");
            var desks = Environment.GetEnvironmentVariable("SLATE_DESKTOP_DIRS");
            Init(string.IsNullOrWhiteSpace(data) ? null : data,
                 string.IsNullOrWhiteSpace(desks) ? null : desks.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
        }

        public static void Init(string dataDir, string[] desktops)
        {
            DataDir = dataDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Slate");
            if (desktops != null && desktops.Length > 0)
            {
                TestMode = true;
                UserDesktop = Full(desktops[0]);
                PublicDesktop = desktops.Length > 1 ? Full(desktops[1]) : null;
            }
            else
            {
                TestMode = false;
                UserDesktop = Full(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                PublicDesktop = Full(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            }
        }

        public static string Full(string p) { return Path.GetFullPath(p).TrimEnd('\\'); }
        public static string Shortcuts { get { return Dir("shortcuts"); } }
        public static string Icons { get { return Dir("icons"); } }
        public static string TidyLog { get { return Dir("tidy-log"); } }
        public static string PublicHold { get { return Dir("public-desktop"); } }
        public static string StateFile { get { Directory.CreateDirectory(DataDir); return Path.Combine(DataDir, "state.json"); } }
        public static string DefaultArchive { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Desktop Files"); } }

        static string Dir(string name)
        {
            var d = Path.Combine(DataDir, name);
            Directory.CreateDirectory(d);
            return d;
        }

        public static bool IsInside(string child, string parent)
        {
            if (string.IsNullOrEmpty(parent)) return false;
            var c = Full(child) + "\\";
            var p = Full(parent) + "\\";
            return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        }

        // "name (2).ext", "name (3).ext"... never returns an existing path.
        public static string Unique(string dir, string fileName)
        {
            var path = Path.Combine(dir, fileName);
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var ext = Path.GetExtension(fileName);
            for (int i = 2; ; i++)
            {
                path = Path.Combine(dir, stem + " (" + i + ")" + ext);
                if (!File.Exists(path) && !Directory.Exists(path)) return path;
            }
        }
    }

    public static class Log
    {
        public static void Write(string msg)
        {
            var line = DateTime.Now.ToString("s") + " " + msg + Environment.NewLine;
            try { File.AppendAllText(Path.Combine(Paths.DataDir, "slate.log"), line); }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "Slate-fallback.log"), DateTime.Now.ToString("s") + " (slate.log could not be written: " + ex.GetType().Name + " " + ex.Message + ") " + msg + Environment.NewLine); } catch { }
            }
        }
    }

    public static class Store
    {
        public static State Current = new State();
        public static event Action Changed;
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        /* ---- never lose the list ----
           Once, straight after a restart, Windows would not let Slate see its own saved file for a while. Slate took that
           for a first run, came up empty, and only luck stopped it saving the empty list over the real one. So:
           - Slate remembers, outside its data folder, how many apps it last saved. If it expects apps and cannot read
             them, it waits and tries again instead of starting empty.
           - If they still cannot be read it runs "protected": nothing is saved, nothing is tidied, and it keeps trying
             in the background until the list is back (see Recover).
           - Every save keeps the previous file (state.bak.json) and one copy a day (backups folder). An empty list is
             never written over a full one without a dated copy being kept first. */
        public static bool Protected;           // saved apps exist but could not be read: do not write anything over them
        public static string LoadProblem = "";  // what went wrong, in plain words, for the log
        static int lastSavedApps = -1;
        static bool protectedLogged;
        const string MarkerKey = @"Software\Slate";

        static string BackupFile { get { return Path.Combine(Paths.DataDir, "state.bak.json"); } }
        static string BackupDir { get { return Path.Combine(Paths.DataDir, "backups"); } }

        // How many apps the last successful save held, kept in the registry so it does not depend on the data folder. -1: never saved.
        static int ExpectedApps()
        {
            if (Paths.TestMode) return lastSavedApps;
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(MarkerKey)) { var v = k == null ? null : k.GetValue("SavedApps"); return v is int ? (int)v : -1; } }
            catch { return -1; }
        }

        static void RememberSaved(int apps)
        {
            lastSavedApps = apps;
            if (Paths.TestMode) return;
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(MarkerKey)) { if (k != null) k.SetValue("SavedApps", apps, Microsoft.Win32.RegistryValueKind.DWord); } }
            catch { }
        }

        // Reads one state file. null when it cannot be used; "why" then says "missing", "unreadable: ..." or "corrupt: ...".
        static State TryRead(string file, out string why)
        {
            why = null;
            try
            {
                if (!File.Exists(file)) { why = "missing"; return null; }
                var s = Json.Deserialize<State>(File.ReadAllText(file, Encoding.UTF8));
                if (s == null) why = "corrupt: nothing in it";
                return s;
            }
            catch (IOException ex) { why = "unreadable: " + ex.GetType().Name + " " + ex.Message; }
            catch (UnauthorizedAccessException ex) { why = "unreadable: " + ex.Message; }
            catch (System.Security.SecurityException ex) { why = "unreadable: " + ex.Message; }
            catch (Exception ex) { why = "corrupt: " + ex.Message; }
            return null;
        }

        // The newest older copy that can be read: the previous save, then the daily copies.
        static State FromBackups(out string used)
        {
            used = null;
            var candidates = new List<string> { BackupFile };
            try { if (Directory.Exists(BackupDir)) candidates.AddRange(Directory.GetFiles(BackupDir, "state-*.json").OrderByDescending(f => File.GetLastWriteTimeUtc(f))); } catch { }
            foreach (var f in candidates)
            {
                string why;
                var s = TryRead(f, out why);
                if (s != null && s.Apps != null) { used = f; return s; }
            }
            return null;
        }

        // waitSeconds: how long to keep trying when saved apps are expected but the file cannot be read (used at startup).
        public static void Load(int waitSeconds = 0)
        {
            var file = Paths.StateFile;
            int expected = ExpectedApps();
            string why;
            var s = TryRead(file, out why);
            var until = DateTime.UtcNow.AddSeconds(waitSeconds);
            int tries = 1;
            while (s == null && expected > 0 && !why.StartsWith("corrupt") && DateTime.UtcNow < until)
            {
                System.Threading.Thread.Sleep(500);
                s = TryRead(file, out why);
                tries++;
            }
            if (tries > 1) Log.Write("state.json took " + tries + " tries to read" + (s == null ? ", and still could not be: " + why : ""));
            Protected = false;
            LoadProblem = "";
            if (s == null && why != "missing")
            {
                Log.Write("state.json " + why);
                if (why.StartsWith("corrupt")) { try { File.Copy(file, Path.Combine(Paths.DataDir, "state.corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json"), true); } catch { } }
            }
            if (s == null && (expected > 0 || why != "missing"))
            {
                string used;
                s = FromBackups(out used);
                if (s != null) Log.Write("restored the list from " + Path.GetFileName(used));
                else if (expected > 0 && !why.StartsWith("corrupt")) // a corrupt file has been copied aside; there is nothing left to protect
                {
                    // There should be apps, and neither the file nor any copy of it can be read. Run empty but touch nothing.
                    Protected = true;
                    LoadProblem = why;
                    Log.Write("PROTECTED: " + expected + " saved apps expected, state.json is " + why + ". Nothing will be saved until it can be read.");
                }
            }
            Current = s ?? new State();
            if (!Protected)
            {
                int have = Current.Apps == null ? 0 : Current.Apps.Count(a => a != null);
                if (s != null && have != expected) RememberSaved(have); // also teaches a copy of Slate from before this safeguard what to expect
                lastSavedApps = have;
            }
            Normalise();
            Organiser.Restored.Clear();
            foreach (var p in Current.Settings.RestoredPaths) if (!string.IsNullOrEmpty(p)) Organiser.Restored.Add(p);
        }

        public static void Normalise()
        {
            var s = Current;
            if (s.Apps == null) s.Apps = new List<AppEntry>();
            if (s.Groups == null) s.Groups = new List<Group>();
            if (s.Settings == null) s.Settings = new Settings();
            s.Apps.RemoveAll(a => a == null || string.IsNullOrEmpty(a.Id));
            s.Groups.RemoveAll(g => g == null || string.IsNullOrEmpty(g.Id));
            if (!s.Groups.Any(g => g.Id == "apps")) s.Groups.Insert(0, new Group { Id = "apps", Name = "Apps" });
            // Every group except "apps" shows in the panel as a folder. Start people off with one, at the top.
            if (!s.Settings.SeededFavourites)
            {
                s.Settings.SeededFavourites = true;
                if (s.Groups.Count == 1) s.Groups.Insert(0, new Group { Id = "favourites", Name = "Favourites", Collapsed = true });
            }
            if (s.Settings.GlassStyle != "clear" && s.Settings.GlassStyle != "dark" && s.Settings.GlassStyle != "custom") s.Settings.GlassStyle = "frosted";
            s.Settings.GlassBlur = Math.Max(0, Math.Min(100, s.Settings.GlassBlur));
            s.Settings.GlassTint = Math.Max(0, Math.Min(100, s.Settings.GlassTint));
            if (s.Settings.RestoredPaths == null) s.Settings.RestoredPaths = new List<string>();
            foreach (var g in s.Groups)
            {
                if (string.IsNullOrWhiteSpace(g.Name)) g.Name = "Group";
                if (g.Kind != "recent" && g.Kind != "frequent") g.Kind = ""; // a kind this version does not know is an ordinary group
                if (g.Id == "apps") g.Kind = "";
            }
            // Apps are never stored in a smart group: one that points at one goes back to the loose list.
            var ids = new HashSet<string>(s.Groups.Where(g => !GroupMembers.IsSmart(g)).Select(g => g.Id));
            foreach (var a in s.Apps)
            {
                if (a.GroupId == null || !ids.Contains(a.GroupId)) a.GroupId = "apps";
                if (string.IsNullOrWhiteSpace(a.Name)) a.Name = "App";
            }
            var st = s.Settings;
            if (st.Side != "right") st.Side = "left";
            if (st.Mode != "autohide" && st.Mode != "widget") st.Mode = "rail";
            if (string.IsNullOrWhiteSpace(st.ArchiveDir)) st.ArchiveDir = Paths.DefaultArchive;
            if (st.Hotkey == null) st.Hotkey = "";
            if (st.SwitcherHotkey == null) st.SwitcherHotkey = "";
            if (string.IsNullOrWhiteSpace(st.Accent)) st.Accent = "#7CC4FF";
            if (st.GroupOpen != "click") st.GroupOpen = "hover";
            if (st.Monitor == null) st.Monitor = "";
            if (st.Hotkeys == null) st.Hotkeys = new Dictionary<string, string>();
            foreach (var k in st.Hotkeys.Where(p => p.Key == null || p.Value == null || p.Key == "panel" || p.Key == "switcher").Select(p => p.Key).ToList()) st.Hotkeys.Remove(k);
            // A new shortcut whose default is already one of this user's own Slate shortcuts (0.3 could fall back to
            // Alt+Shift+Space for the panel) starts switched off, rather than showing as taken by another app.
            foreach (var act in Hotkey.Actions)
            {
                if (act.Id == "panel" || act.Id == "switcher" || st.Hotkeys.ContainsKey(act.Id) || string.IsNullOrEmpty(act.Default)) continue;
                var clash = Hotkey.ConflictWith(st, act.Id, act.Default);
                if (clash == null) continue;
                st.Hotkeys[act.Id] = "";
                Log.Write("shortcut " + act.Id + " starts off: its default " + act.Default + " is already used for " + clash);
            }
            st.DataVersion = 1;
        }

        // Protected mode only: try the real file again. True when the list is back (the caller then refreshes everything).
        public static bool Recover()
        {
            if (!Protected) return false;
            string why;
            var s = TryRead(Paths.StateFile, out why);
            if (s == null) { string used; s = FromBackups(out used); if (s != null) Log.Write("restored the list from " + Path.GetFileName(used)); }
            if (s == null) return false;
            Current = s;
            Protected = false;
            LoadProblem = "";
            lastSavedApps = Current.Apps == null ? 0 : Current.Apps.Count(a => a != null);
            Normalise();
            Organiser.Restored.Clear();
            foreach (var p in Current.Settings.RestoredPaths) if (!string.IsNullOrEmpty(p)) Organiser.Restored.Add(p);
            Log.Write("the saved list could be read again: " + Current.Apps.Count + " apps");
            var h = Changed;
            if (h != null) h();
            return true;
        }

        public static void Save()
        {
            if (Protected)
            {
                if (!protectedLogged) { protectedLogged = true; Log.Write("a save was skipped: the saved list could not be read, so it is not being written over"); }
                return;
            }
            var file = Paths.StateFile;
            var tmp = file + ".tmp";
            int apps = Current.Apps == null ? 0 : Current.Apps.Count;
            File.WriteAllText(tmp, Json.Serialize(Current), Encoding.UTF8);
            if (File.Exists(file))
            {
                // An empty list about to replace a full one: keep a dated copy of the full one, whatever the reason.
                if (apps == 0 && lastSavedApps > 0)
                {
                    try { Directory.CreateDirectory(BackupDir); File.Copy(file, Path.Combine(BackupDir, "state-before-empty-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json"), true); }
                    catch (Exception ex) { Log.Write("could not keep a copy before saving an empty list: " + ex.Message); }
                }
                try { File.Replace(tmp, file, BackupFile, true); } // the file it replaces becomes state.bak.json
                catch (IOException) { File.Replace(tmp, file, null); }
            }
            else File.Move(tmp, file);
            RememberSaved(apps);
            DailyCopy(file);
        }

        // One copy a day, the last fourteen kept.
        static string copiedOn = "";
        static void DailyCopy(string file)
        {
            var day = DateTime.Now.ToString("yyyyMMdd");
            if (copiedOn == day) return;
            try
            {
                Directory.CreateDirectory(BackupDir);
                var copy = Path.Combine(BackupDir, "state-" + day + ".json");
                if (!File.Exists(copy)) File.Copy(file, copy, false);
                copiedOn = day;
                foreach (var old in Directory.GetFiles(BackupDir, "state-2*.json").OrderByDescending(f => f, StringComparer.Ordinal).Skip(14)) { try { File.Delete(old); } catch { } }
            }
            catch (Exception ex) { Log.Write("daily copy failed: " + ex.Message); }
        }

        public static void Commit()
        {
            Normalise();
            try { Save(); } catch (Exception ex) { Log.Write("save failed: " + ex.Message); }
            var h = Changed;
            if (h != null) h();
        }

        public static T ReadJson<T>(string file) where T : class
        {
            try { return Json.Deserialize<T>(File.ReadAllText(file, Encoding.UTF8)); } catch { return null; }
        }

        public static void WriteJson(string file, object value)
        {
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(value), Encoding.UTF8);
            if (File.Exists(file)) File.Replace(tmp, file, null);
            else File.Move(tmp, file);
        }
    }

    public class LinkInfo
    {
        public string Target = "";
        public string Args = "";
        public string IconPath = "";
        public int IconIndex;
        public string Signature(string fallbackName)
        {
            if (string.IsNullOrEmpty(Target)) return "name:" + (fallbackName ?? "").ToLowerInvariant();
            return (Target + "|" + Args).ToLowerInvariant();
        }
    }

    public class InstalledApp
    {
        public string Name;
        public string Aumid;
    }

    public static class Shell
    {
        public static readonly string[] ShortcutExts = { ".lnk", ".url", ".appref-ms" };
        public static bool IsShortcut(string path)
        {
            var e = Path.GetExtension(path);
            return ShortcutExts.Any(x => x.Equals(e, StringComparison.OrdinalIgnoreCase));
        }

        /* ---- shortcuts ---- */
        public static LinkInfo ResolveLink(string path)
        {
            var info = new LinkInfo();
            if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) return info;
            object shell = null, sc = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                sc = ((dynamic)shell).CreateShortcut(path);
                dynamic d = sc;
                try { info.Target = (string)d.TargetPath ?? ""; } catch { }
                try { info.Args = (string)d.Arguments ?? ""; } catch { }
                try
                {
                    string loc = (string)d.IconLocation ?? "";
                    int comma = loc.LastIndexOf(',');
                    if (comma > 0)
                    {
                        info.IconPath = Environment.ExpandEnvironmentVariables(loc.Substring(0, comma).Trim());
                        int idx;
                        int.TryParse(loc.Substring(comma + 1).Trim(), out idx);
                        info.IconIndex = idx;
                    }
                    else info.IconPath = Environment.ExpandEnvironmentVariables(loc.Trim());
                }
                catch { }
            }
            catch (Exception ex) { Log.Write("resolve link failed for " + path + ": " + ex.Message); }
            finally
            {
                if (sc != null) Marshal.ReleaseComObject(sc);
                if (shell != null) Marshal.ReleaseComObject(shell);
            }
            return info;
        }

        public static void CreateLink(string lnkPath, string target)
        {
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            try
            {
                dynamic sc = ((dynamic)shell).CreateShortcut(lnkPath);
                sc.TargetPath = target;
                sc.Save();
                Marshal.ReleaseComObject(sc);
            }
            finally { Marshal.ReleaseComObject(shell); }
        }

        /* ---- launching ---- */
        // Raised after every successful start, whatever started it (panel, launcher, group launch). Entries made up on
        // the spot, such as a Start menu item from the launcher, have Id "".
        public static event Action<AppEntry> Launched;

        public static void Launch(AppEntry app)
        {
            if (app.Kind == "aumid")
                Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + app.Target) { UseShellExecute = true });
            else
            {
                if (!File.Exists(app.Target) && !Directory.Exists(app.Target))
                    throw new FileNotFoundException("Slate could not find " + app.Name + ". It may have been moved or uninstalled.");
                var psi = new ProcessStartInfo(app.Target) { UseShellExecute = true };
                if (app.Kind == "file")
                {
                    try { psi.WorkingDirectory = Path.GetDirectoryName(app.Target); } catch { }
                }
                Process.Start(psi);
            }
            var h = Launched;
            if (h != null) try { h(app); } catch (Exception ex) { Log.Write("after launch: " + ex.Message); }
        }

        /* ---- installed apps (everything the Start menu knows about) ---- */
        public static List<InstalledApp> InstalledApps()
        {
            var list = new List<InstalledApp>();
            object shell = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                dynamic folder = ((dynamic)shell).NameSpace("shell:AppsFolder");
                if (folder != null)
                {
                    foreach (dynamic item in folder.Items())
                    {
                        string name = item.Name, id = item.Path;
                        if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id))
                            list.Add(new InstalledApp { Name = name, Aumid = id });
                    }
                }
            }
            finally { if (shell != null) Marshal.ReleaseComObject(shell); }
            return list.GroupBy(a => a.Aumid, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                       .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /* ---- icons ---- */
        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int cx, cy; }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public short bmPlanes, bmBitsPixel; public IntPtr bmBits; }

        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int c, out BITMAP bm);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr hdc, IntPtr hbm, int start, int lines, byte[] bits, ref BITMAPINFOHEADER bmi, int usage);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, int[] ids, int count, int flags);

        static BitmapSource FromHBitmap(IntPtr hbm)
        {
            BITMAP bm;
            if (GetObject(hbm, Marshal.SizeOf(typeof(BITMAP)), out bm) == 0 || bm.bmWidth <= 0 || bm.bmHeight <= 0) return null;
            int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
            var bmi = new BITMAPINFOHEADER { biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            var bits = new byte[w * h * 4];
            var dc = GetDC(IntPtr.Zero);
            try { if (GetDIBits(dc, hbm, 0, h, bits, ref bmi, 0) == 0) return null; }
            finally { ReleaseDC(IntPtr.Zero, dc); }
            bool anyAlpha = false;
            for (int i = 3; i < bits.Length; i += 4) if (bits[i] != 0) { anyAlpha = true; break; }
            var src = BitmapSource.Create(w, h, 96, 96, anyAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, bits, w * 4);
            src.Freeze();
            return src;
        }

        public static BitmapSource ItemImage(string parsingName, int size)
        {
            try
            {
                var iid = typeof(IShellItemImageFactory).GUID;
                IShellItemImageFactory factory;
                if (SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out factory) != 0 || factory == null) return null;
                try
                {
                    IntPtr hbm;
                    // BIGGERSIZEOK | ICONONLY
                    if (factory.GetImage(new SIZE { cx = size, cy = size }, 0x1 | 0x4, out hbm) != 0 || hbm == IntPtr.Zero) return null;
                    try { return FromHBitmap(hbm); }
                    finally { DeleteObject(hbm); }
                }
                finally { Marshal.ReleaseComObject(factory); }
            }
            catch (Exception ex) { Log.Write("icon failed for " + parsingName + ": " + ex.Message); return null; }
        }

        static BitmapSource IndexedIcon(string file, int index, int size)
        {
            var icons = new IntPtr[1];
            var ids = new int[1];
            try
            {
                if (PrivateExtractIcons(file, index, size, size, icons, ids, 1, 0) < 1 || icons[0] == IntPtr.Zero) return null;
                var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icons[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            catch { return null; }
            finally { if (icons[0] != IntPtr.Zero) DestroyIcon(icons[0]); }
        }

        // The icon for an app, without the shortcut arrow where the shortcut can be resolved.
        public static BitmapSource IconFor(string kind, string target, int size)
        {
            if (kind == "aumid") return ItemImage("shell:AppsFolder\\" + target, size);
            if (kind == "lnk" && target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                var li = ResolveLink(target);
                BitmapSource bmp = null;
                if (!string.IsNullOrEmpty(li.IconPath) && File.Exists(li.IconPath))
                {
                    // Icon libraries (dll, icl) need the indexed route even for index 0; an exe or ico at index 0 looks best as a shell image.
                    var ext = Path.GetExtension(li.IconPath);
                    bool library = !ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".ico", StringComparison.OrdinalIgnoreCase);
                    if (li.IconIndex != 0 || library) bmp = IndexedIcon(li.IconPath, li.IconIndex, size);
                    if (bmp == null && li.IconIndex == 0) bmp = ItemImage(li.IconPath, size);
                }
                if (bmp == null && !string.IsNullOrEmpty(li.Target) && (File.Exists(li.Target) || Directory.Exists(li.Target)))
                    bmp = ItemImage(li.Target, size);
                if (bmp != null) return bmp;
            }
            return ItemImage(target, size);
        }

        public static string IconFile(string id) { return Path.Combine(Paths.Icons, id + ".png"); }

        public static void CacheIcon(AppEntry app)
        {
            iconMemory.Remove(app.Id); // a fresh picture is about to be written
            try
            {
                var bmp = IconFor(app.Kind, app.Target, 128);
                if (bmp == null) return;
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using (var fs = File.Create(IconFile(app.Id))) enc.Save(fs);
            }
            catch (Exception ex) { Log.Write("cache icon failed: " + ex.Message); }
        }

        static readonly HashSet<string> iconTried = new HashSet<string>();
        static readonly Dictionary<string, ImageSource> iconMemory = new Dictionary<string, ImageSource>();
        public static ImageSource LoadIcon(AppEntry app)
        {
            // The list is redrawn often (every time a running marker changes), so decoded icons are kept in memory.
            ImageSource kept;
            if (iconMemory.TryGetValue(app.Id, out kept)) return kept;
            var file = IconFile(app.Id);
            if (!File.Exists(file) && iconTried.Add(app.Id)) CacheIcon(app); // one attempt per run, not one per redraw
            if (!File.Exists(file)) return null;
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = 96;
                bi.UriSource = new Uri(file);
                bi.EndInit();
                bi.Freeze();
                iconMemory[app.Id] = bi;
                return bi;
            }
            catch { return null; }
        }

        /* ---- desktop icon visibility (the Explorer "Show desktop icons" switch) ---- */
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);

        static IntPtr FindDefView()
        {
            var view = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
            var worker = IntPtr.Zero;
            while (view == IntPtr.Zero)
            {
                worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null);
                if (worker == IntPtr.Zero) break;
                view = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
            }
            return view;
        }

        public static bool DesktopIconsHidden()
        {
            try
            {
                var v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideIcons", 0);
                return v is int && (int)v == 1;
            }
            catch { return false; }
        }

        // Explorer only offers a toggle, so act only when the current state differs from the wanted one.
        public static void SetDesktopIconsHidden(bool hide)
        {
            if (Paths.TestMode) return;
            if (DesktopIconsHidden() == hide) return;
            var view = FindDefView();
            if (view != IntPtr.Zero) PostMessage(view, 0x0111, (IntPtr)0x7402, IntPtr.Zero);
        }

        /* ---- start with Windows ---- */
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        // The quoted path Windows will start at sign-in, or null when Slate is not set to start with Windows.
        public static string AutostartPath()
        {
            try { using (var key = Registry.CurrentUser.OpenSubKey(RunKey, false)) { var v = key == null ? null : key.GetValue("Slate") as string; return string.IsNullOrWhiteSpace(v) ? null : v.Trim().Trim('"'); } }
            catch { return null; }
        }

        public static void SetAutostart(bool on)
        {
            if (Paths.TestMode) return;
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (key == null) return;
                if (on) key.SetValue("Slate", "\"" + Process.GetCurrentProcess().MainModule.FileName + "\"");
                else key.DeleteValue("Slate", false);
            }
        }

        /* ---- full-screen detection ---- */
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

        // True when something full screen is running on the same monitor as the given window.
        public static bool FullScreenBusy(IntPtr panel)
        {
            int s;
            if (SHQueryUserNotificationState(out s) != 0) return false;
            if (s != 2 && s != 3 && s != 4) return false; // busy, D3D full screen, presentation mode
            var front = GetForegroundWindow();
            if (front == IntPtr.Zero || panel == IntPtr.Zero) return true;
            return MonitorFromWindow(front, 2) == MonitorFromWindow(panel, 2);
        }
    }

    /* ================= Desktop organiser ================= */
    public class TidyItem
    {
        public string Source, Name, Location, Action, Dest, Category, Reason;
    }

    public class TidyPlan
    {
        public List<TidyItem> Items = new List<TidyItem>();
        public int ImportCount { get { return Items.Count(i => i.Action == "import"); } }
        public int MoveCount { get { return Items.Count(i => i.Action == "move"); } }
        public int SkipCount { get { return Items.Count(i => i.Action == "skip"); } }
    }

    public class TidyResult
    {
        public int Imported, Moved, Restored;
        public List<string> NeedsAdmin = new List<string>();
        public List<string> Errors = new List<string>();
    }

    public class ManifestEntry
    {
        public string From = "", To = "", Kind = "", Location = "user", AppId = "";
        public bool Done;        // the file left its original place
        public bool Reverted;    // Undo has dealt with this entry
        public bool Copied;      // access was denied, so the original is still there and To is a copy
    }

    public class Manifest
    {
        public string Id = "", At = "";
        public bool Undone;
        public List<ManifestEntry> Entries = new List<ManifestEntry>();
    }

    public static class Organiser
    {
        static readonly Dictionary<string, string> Categories = BuildCategories();
        static Dictionary<string, string> BuildCategories()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Action<string, string> add = (cat, exts) => { foreach (var e in exts.Split(' ')) d["." + e] = cat; };
            add("Documents", "pdf doc docx xls xlsx ppt pptx txt md rtf csv odt");
            add("Images", "png jpg jpeg gif webp bmp svg heic tif tiff ico");
            add("Video", "mp4 mov mkv avi webm wmv");
            add("Audio", "mp3 wav flac m4a ogg aac");
            add("Archives", "zip rar 7z tar gz");
            add("Installers", "exe msi msix appx");
            add("Code", "py js ts html css json xml yml yaml ps1 bat cmd sh rs cs");
            return d;
        }

        public static string CategoryOf(string path, bool isDir)
        {
            if (isDir) return "Folders";
            string cat;
            return Categories.TryGetValue(Path.GetExtension(path), out cat) ? cat : "Other";
        }

        static readonly string[] InProgress = { ".crdownload", ".part", ".tmp", ".download", ".partial" };

        public static TidyPlan Plan()
        {
            var plan = new TidyPlan();
            var archive = Store.Current.Settings.ArchiveDir;
            var parked = new HashSet<string>(PublicLeftovers(), StringComparer.OrdinalIgnoreCase);
            foreach (var desk in new[] { Paths.UserDesktop, Paths.PublicDesktop })
            {
                if (string.IsNullOrEmpty(desk) || !Directory.Exists(desk)) continue;
                bool isPublic = desk == Paths.PublicDesktop;
                if (Paths.IsInside(archive, desk) || Paths.Full(archive).Equals(desk, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The folder for tidied files is on the desktop itself, so the desktop could never be empty. Choose a folder somewhere else.");
                IEnumerable<string> entries;
                try { entries = Directory.EnumerateFileSystemEntries(desk).ToList(); }
                catch (Exception ex) { Log.Write("cannot list " + desk + ": " + ex.Message); continue; }
                foreach (var path in entries)
                {
                    var name = Path.GetFileName(path);
                    var item = new TidyItem { Source = path, Name = name, Location = isPublic ? "public" : "user" };
                    FileAttributes attr;
                    try { attr = File.GetAttributes(path); }
                    catch { continue; }
                    bool isDir = (attr & FileAttributes.Directory) != 0;
                    var ext = Path.GetExtension(name);
                    if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
                        || ((attr & FileAttributes.Hidden) != 0 && (attr & FileAttributes.System) != 0))
                    { item.Action = "skip"; item.Reason = "System file"; }
                    else if (!isDir && (name.StartsWith("~$") || InProgress.Any(x => x.Equals(ext, StringComparison.OrdinalIgnoreCase))))
                    { item.Action = "skip"; item.Reason = "Still being written"; }
                    else if ((attr & FileAttributes.ReparsePoint) != 0 && isDir)
                    { item.Action = "skip"; item.Reason = "Linked folder"; }
                    else if (parked.Contains(path))
                    { item.Action = "skip"; item.Reason = "Already in your panel, waiting for administrator approval"; }
                    else if (!isDir && Shell.IsShortcut(name))
                    { item.Action = "import"; }
                    else if (isPublic)
                    { item.Action = "skip"; item.Reason = "Shared with other users"; }
                    else
                    {
                        item.Action = "move";
                        item.Category = CategoryOf(name, isDir);
                        item.Dest = Path.Combine(archive, item.Category, name);
                    }
                    plan.Items.Add(item);
                }
            }
            return plan;
        }

        /* ---- moving, never deleting user data, never overwriting ---- */
        static void MoveFileSafe(string from, string to)
        {
            if (File.Exists(to) || Directory.Exists(to)) throw new IOException("A file with that name already exists at the destination.");
            File.Move(from, to); // same volume: rename. other volume: copy then remove, done by Windows. Never overwrites.
        }

        static void CopyTree(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), false);
            foreach (var d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
        }

        static void TreeStats(string dir, out long files, out long bytes)
        {
            files = 0; bytes = 0;
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) { files++; bytes += new FileInfo(f).Length; }
        }

        // The copy is complete and verified, but part of the original could not be removed.
        public class PartialMoveException : IOException
        {
            public PartialMoveException(string message) : base(message) { }
        }

        // True when the folder contains a junction or linked folder anywhere inside. Never follows such links.
        static bool HasLinkedFolders(string dir)
        {
            foreach (var d in Directory.GetDirectories(dir))
            {
                if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) return true;
                if (HasLinkedFolders(d)) return true;
            }
            return false;
        }

        static void ClearReadOnly(string dir)
        {
            foreach (var p in Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories))
            {
                try { var a = File.GetAttributes(p); if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(p, a & ~FileAttributes.ReadOnly); } catch { }
            }
        }

        static void MoveDirSafe(string from, string to)
        {
            if (File.Exists(to) || Directory.Exists(to)) throw new IOException("A folder with that name already exists at the destination.");
            if (string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(from, to);
                return;
            }
            // Different drive: copy, verify, and only then remove the original.
            if (HasLinkedFolders(from)) throw new IOException("This folder contains linked folders, so it was left where it is.");
            try
            {
                CopyTree(from, to);
                long f1, b1, f2, b2;
                TreeStats(from, out f1, out b1);
                TreeStats(to, out f2, out b2);
                if (f1 != f2 || b1 != b2) throw new IOException("The copy did not match the original, so the original was left in place.");
            }
            catch
            {
                // Take back the unfinished copy (it did not exist before this call), so retries do not pile up duplicates.
                try { if (Directory.Exists(to)) { ClearReadOnly(to); Directory.Delete(to, true); } } catch { }
                throw;
            }
            try
            {
                ClearReadOnly(from); // Directory.Delete stops half way on read-only files otherwise
                Directory.Delete(from, true);
            }
            catch (Exception ex)
            {
                throw new PartialMoveException("It was copied in full to " + to + ", but part of the original could not be removed (" + ex.Message + ").");
            }
        }

        static void MoveAny(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            if (Directory.Exists(from)) MoveDirSafe(from, to); else MoveFileSafe(from, to);
        }

        static string ManifestFile(Manifest m) { return Path.Combine(Paths.TidyLog, m.Id + ".json"); }
        static void SaveManifest(Manifest m) { Store.WriteJson(ManifestFile(m), m); }

        public static List<Manifest> History()
        {
            var list = new List<Manifest>();
            foreach (var f in Directory.GetFiles(Paths.TidyLog, "*.json"))
            {
                var m = Store.ReadJson<Manifest>(f);
                if (m != null && !string.IsNullOrEmpty(m.Id) && m.Entries != null) list.Add(m);
            }
            return list.OrderByDescending(m => m.Id, StringComparer.Ordinal).ToList();
        }

        static HashSet<string> ExistingSignatures()
        {
            var set = new HashSet<string>();
            foreach (var a in Store.Current.Apps.Where(a => a.Kind == "lnk"))
                set.Add(Shell.ResolveLink(a.Target).Signature(Path.GetFileNameWithoutExtension(a.Target)));
            return set;
        }

        public static TidyResult Apply(TidyPlan plan, Func<TidyItem, bool> filter = null)
        {
            var result = new TidyResult();
            var todo = plan.Items.Where(i => i.Action != "skip" && (filter == null || filter(i))).ToList();
            if (todo.Count == 0) return result;

            if (filter == null && Restored.Count > 0) { Restored.Clear(); SaveRestored(); } // a manual tidy means "put everything away again"
            var manifest = new Manifest { Id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"), At = DateTime.Now.ToString("o") };
            SaveManifest(manifest);
            var known = ExistingSignatures();
            bool appsChanged = false;

            foreach (var item in todo)
            {
                var entry = new ManifestEntry { From = item.Source, Kind = item.Action, Location = item.Location };
                try
                {
                    if (!File.Exists(item.Source) && !Directory.Exists(item.Source)) continue; // gone since the scan
                    if (item.Action == "import")
                    {
                        var dest = Paths.Unique(Paths.Shortcuts, item.Name);
                        entry.To = dest;
                        // Record the intent first, so a crash can never leave an untracked move.
                        manifest.Entries.Add(entry);
                        SaveManifest(manifest);
                        try { MoveFileSafe(item.Source, dest); entry.Done = true; }
                        catch (UnauthorizedAccessException)
                        {
                            File.Copy(item.Source, dest, false);
                            entry.Copied = true;
                            result.NeedsAdmin.Add(item.Source);
                        }
                        var stem = Path.GetFileNameWithoutExtension(item.Name);
                        var sig = Shell.ResolveLink(dest).Signature(stem);
                        if (known.Add(sig))
                        {
                            var app = new AppEntry { Id = Guid.NewGuid().ToString("N"), Name = stem, Kind = "lnk", Target = dest, Source = "desktop" };
                            Store.Current.Apps.Add(app);
                            Shell.CacheIcon(app);
                            entry.AppId = app.Id;
                            appsChanged = true;
                        }
                        result.Imported++;
                    }
                    else
                    {
                        var dir = Path.Combine(Store.Current.Settings.ArchiveDir, item.Category ?? "Other");
                        Directory.CreateDirectory(dir);
                        var dest = Paths.Unique(dir, item.Name);
                        entry.To = dest;
                        manifest.Entries.Add(entry);
                        SaveManifest(manifest);
                        try { MoveAny(item.Source, dest); }
                        catch (PartialMoveException pex) { result.Errors.Add(item.Name + ": " + pex.Message); } // the archive copy is the real one now
                        entry.Done = true;
                        // A panel entry that pointed at this desktop item follows it to its new home.
                        foreach (var a in Store.Current.Apps.Where(a => a.Kind == "file" && a.Target.Equals(item.Source, StringComparison.OrdinalIgnoreCase))) { a.Target = dest; appsChanged = true; }
                        result.Moved++;
                    }
                    SaveManifest(manifest);
                }
                catch (Exception ex)
                {
                    result.Errors.Add(item.Name + ": " + ex.Message);
                    SaveManifest(manifest);
                }
            }
            if (manifest.Entries.Count == 0) { try { File.Delete(ManifestFile(manifest)); } catch { } }
            if (appsChanged) Store.Commit();
            return result;
        }

        // Paths the user asked to have back. Auto-tidy leaves these alone until the next manual tidy.
        public static readonly HashSet<string> Restored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // An entry Undo can act on. Shortcuts an administrator moved off the shared desktop are not included:
        // putting those back needs administrator rights, and they stay safe in Slate's public-desktop folder.
        static bool Undoable(ManifestEntry e)
        {
            if (e.Kind == "public-move" || string.IsNullOrEmpty(e.To) || e.Reverted) return false;
            if (e.Done) return true;
            // Slate stopped between a move and writing it down: the item is at To and gone from From, so treat it as moved.
            return !e.Copied && (File.Exists(e.To) || Directory.Exists(e.To)) && !(File.Exists(e.From) || Directory.Exists(e.From));
        }

        static void SaveRestored()
        {
            Store.Current.Settings.RestoredPaths = Restored.ToList();
            Store.Commit();
        }

        public static Manifest LastUndoable() { return History().FirstOrDefault(x => !x.Undone && x.Entries.Any(Undoable)); }
        public static int UndoableCount(Manifest m) { return m.Entries.Count(Undoable); }

        public static TidyResult UndoLast()
        {
            var result = new TidyResult();
            var m = LastUndoable();
            if (m == null) { result.Errors.Add("There is no tidy to undo."); return result; }
            foreach (var e in Enumerable.Reverse(m.Entries))
            {
                if (!Undoable(e)) continue;
                var name = Path.GetFileName(e.From);
                try
                {
                    // If something else has taken the old name, put the item back beside it under a free name. Nothing is overwritten.
                    string back = e.From;
                    if (File.Exists(back) || Directory.Exists(back))
                    {
                        back = Paths.Unique(Path.GetDirectoryName(e.From), name);
                        result.Errors.Add(name + ": that name is in use on the desktop now, so it was put back as " + Path.GetFileName(back) + ".");
                    }
                    if (e.Kind == "import")
                    {
                        // The app stays in the panel and keeps its library shortcut; the desktop gets a copy back.
                        if (File.Exists(e.To)) { File.Copy(e.To, back, false); result.Restored++; Restored.Add(back); }
                        else result.Errors.Add(name + ": its shortcut is no longer in Slate's library (the app was removed), so there was nothing to put back.");
                    }
                    else if (File.Exists(e.To) || Directory.Exists(e.To))
                    {
                        try { MoveAny(e.To, back); }
                        catch (PartialMoveException pex) { result.Errors.Add(name + ": " + pex.Message); }
                        result.Restored++;
                        Restored.Add(back);
                        // A panel entry that pointed at the filed-away copy follows it back.
                        foreach (var a in Store.Current.Apps.Where(a => a.Kind == "file" && a.Target.Equals(e.To, StringComparison.OrdinalIgnoreCase))) a.Target = back;
                    }
                    else result.Errors.Add(name + ": it is no longer at " + e.To + ", so it could not be put back.");
                    e.Done = false;
                    e.Reverted = true;
                }
                catch (UnauthorizedAccessException) { result.Errors.Add(name + ": Windows needs administrator rights to put this back on the shared desktop. It is safe at " + e.To); e.Done = false; e.Reverted = true; }
                catch (Exception ex) { result.Errors.Add(name + ": " + ex.Message); }
            }
            // Finished only when nothing is left to retry (for example a file that was locked this time).
            m.Undone = !m.Entries.Any(Undoable);
            SaveManifest(m);
            SaveRestored(); // remembered across restarts, so auto-tidy does not undo the undo
            return result;
        }

        /* ---- shared (Public) desktop: needs an administrator ---- */
        public static List<string> PublicLeftovers()
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(Paths.PublicDesktop) || !Directory.Exists(Paths.PublicDesktop)) return list;
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in History()) foreach (var e in m.Entries) if (e.Copied && e.Location == "public") known.Add(e.From);
            foreach (var f in Directory.GetFiles(Paths.PublicDesktop))
                if (Shell.IsShortcut(f) && known.Contains(f)) list.Add(f);
            return list;
        }

        public static TidyResult MovePublicWithAdmin()
        {
            var result = new TidyResult();
            var files = PublicLeftovers();
            if (files.Count == 0) return result;
            var listFile = Path.Combine(Paths.DataDir, "admin-move.txt");
            var doneFile = Path.Combine(Paths.DataDir, "admin-move.done.txt");
            File.WriteAllLines(listFile, files, Encoding.UTF8);
            try { File.Delete(doneFile); } catch { }
            var hold = Paths.PublicHold;
            try
            {
                var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--admin-move \"" + listFile + "\" \"" + hold + "\" \"" + doneFile + "\"") { UseShellExecute = true, Verb = "runas" };
                // Wait until it has finished, however long the approval takes, so every move gets recorded below.
                using (var p = Process.Start(psi)) { if (p != null) p.WaitForExit(); }
            }
            catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException("Administrator approval was declined, so the shared desktop was left as it is."); }

            var manifest = new Manifest { Id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"), At = DateTime.Now.ToString("o") };
            if (File.Exists(doneFile))
            {
                foreach (var line in File.ReadAllLines(doneFile, Encoding.UTF8))
                {
                    var parts = line.Split('|');
                    if (parts.Length != 2) continue;
                    manifest.Entries.Add(new ManifestEntry { From = parts[0], To = parts[1], Kind = "public-move", Location = "public", Done = true });
                    result.Moved++;
                }
            }
            if (manifest.Entries.Count > 0) SaveManifest(manifest);
            foreach (var f in files) if (File.Exists(f)) result.Errors.Add(Path.GetFileName(f) + " could not be moved.");
            return result;
        }

        // Runs elevated. Moves only named shortcut files that sit directly on the shared desktop.
        public static int AdminMoveMain(string listFile, string hold, string doneFile)
        {
            try
            {
                var pub = Paths.Full(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
                if (!Paths.Full(hold).EndsWith("\\Slate\\public-desktop", StringComparison.OrdinalIgnoreCase)) return 2;
                Directory.CreateDirectory(hold);
                foreach (var raw in File.ReadAllLines(listFile, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    var path = Path.GetFullPath(raw.Trim());
                    if (!string.Equals(Path.GetDirectoryName(path), pub, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!Shell.IsShortcut(path) || !File.Exists(path)) continue;
                    var dest = Paths.Unique(hold, Path.GetFileName(path));
                    // Each move is written down the moment it happens.
                    try { File.Move(path, dest); File.AppendAllText(doneFile, path + "|" + dest + Environment.NewLine, Encoding.UTF8); } catch { }
                }
                return 0;
            }
            catch { return 1; }
        }

        /* ---- manual adds ---- */
        // groupId: the ordinary group new entries go into (null, unknown or a smart group: the loose Apps list).
        public static int AddApps(IEnumerable<Tuple<string, string, string>> items, string source, string groupId = null) // kind, target, name
        {
            int added = 0;
            var known = ExistingSignatures();
            var into = groupId != null && Store.Current.Groups.Any(g => g.Id == groupId && !GroupMembers.IsSmart(g)) ? groupId : "apps";
            foreach (var it in items)
            {
                string kind = it.Item1, target = it.Item2, name = it.Item3;
                try
                {
                    if (kind == "aumid")
                    {
                        if (Store.Current.Apps.Any(a => a.Kind == "aumid" && a.Target.Equals(target, StringComparison.OrdinalIgnoreCase))) continue;
                    }
                    else if (kind == "file")
                    {
                        if (Store.Current.Apps.Any(a => a.Kind == "file" && a.Target.Equals(target, StringComparison.OrdinalIgnoreCase))) continue;
                    }
                    else
                    {
                        var stem = Path.GetFileNameWithoutExtension(target);
                        if (!known.Add(Shell.ResolveLink(target).Signature(stem))) continue;
                        if (!Paths.IsInside(target, Paths.Shortcuts))
                        {
                            var copy = Paths.Unique(Paths.Shortcuts, Path.GetFileName(target));
                            File.Copy(target, copy, false);   // the original stays where it is
                            target = copy;
                        }
                    }
                    var app = new AppEntry
                    {
                        Id = Guid.NewGuid().ToString("N"), Kind = kind, Target = target, Source = source, GroupId = into,
                        Name = !string.IsNullOrWhiteSpace(name) ? name : Path.GetFileNameWithoutExtension(target),
                    };
                    Store.Current.Apps.Add(app);
                    Shell.CacheIcon(app);
                    added++;
                }
                catch (Exception ex) { Log.Write("add app failed: " + ex.Message); }
            }
            if (added > 0) Store.Commit();
            return added;
        }

        public static void RemoveApp(AppEntry app)
        {
            Store.Current.Apps.Remove(app);
            try { var ic = Shell.IconFile(app.Id); if (File.Exists(ic)) File.Delete(ic); } catch { }
            // A library shortcut is set aside, not deleted.
            try
            {
                if (app.Kind == "lnk" && Paths.IsInside(app.Target, Paths.Shortcuts) && File.Exists(app.Target))
                {
                    var removed = Path.Combine(Paths.Shortcuts, "removed");
                    Directory.CreateDirectory(removed);
                    File.Move(app.Target, Paths.Unique(removed, Path.GetFileName(app.Target)));
                }
            }
            catch (Exception ex) { Log.Write("set aside failed: " + ex.Message); }
            Store.Commit();
        }
    }

    /* ================= Wallpaper glass ================= */
    public static class Wallpaper
    {
        public static BitmapSource Blurred, Rim;
        static DateTime stamp;

        static string Source()
        {
            var t = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
            if (File.Exists(t)) return t;
            var reg = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", "") as string;
            return !string.IsNullOrEmpty(reg) && File.Exists(reg) ? reg : null;
        }

        public static bool ChangedOnDisk()
        {
            var src = Source();
            if (src == null) return Blurred != null;
            try { return File.GetLastWriteTimeUtc(src) != stamp; } catch { return false; }
        }

        // Builds the wallpaper as it sits on the primary monitor, blurred once up front (no live blur cost).
        public static void Refresh()
        {
            Blurred = null; Rim = null;
            var src = Source();
            if (src == null) return;
            try
            {
                stamp = File.GetLastWriteTimeUtc(src);
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = new MemoryStream(File.ReadAllBytes(src));
                bi.DecodePixelWidth = 720;
                bi.EndInit();
                bi.Freeze();
                BitmapSource img = bi;

                var style = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallpaperStyle", "10") as string;
                if (style != "2")
                {
                    // "Fill": cover the monitor, centred.
                    double monitor = SystemParameters.PrimaryScreenWidth / SystemParameters.PrimaryScreenHeight;
                    double image = (double)img.PixelWidth / img.PixelHeight;
                    Int32Rect crop;
                    if (image > monitor)
                    {
                        int w = Math.Max(1, (int)Math.Round(img.PixelHeight * monitor));
                        crop = new Int32Rect((img.PixelWidth - w) / 2, 0, w, img.PixelHeight);
                    }
                    else
                    {
                        int h = Math.Max(1, (int)Math.Round(img.PixelWidth / monitor));
                        crop = new Int32Rect(0, (img.PixelHeight - h) / 2, img.PixelWidth, h);
                    }
                    var cb = new CroppedBitmap(img, crop);
                    cb.Freeze();
                    img = cb;
                }
                Blurred = Blur(img, 34);
                Rim = Blur(img, 5);
            }
            catch (Exception ex) { Log.Write("wallpaper failed: " + ex.Message); Blurred = null; Rim = null; }
        }

        // overscan > 1 enlarges the picture slightly so the blur has real pixels to pull from at the edges.
        public static BitmapSource Blur(BitmapSource src, double radius, double overscan = 1.16)
        {
            int w = src.PixelWidth, h = src.PixelHeight;
            var image = new Image
            {
                Source = src, Width = w * overscan, Height = h * overscan, Stretch = Stretch.Fill,
                Effect = new BlurEffect { Radius = radius, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality },
            };
            var canvas = new Canvas { Width = w, Height = h, ClipToBounds = true, Background = Brushes.Black };
            Canvas.SetLeft(image, -w * (overscan - 1) / 2);
            Canvas.SetTop(image, -h * (overscan - 1) / 2);
            canvas.Children.Add(image);
            canvas.Measure(new Size(w, h));
            canvas.Arrange(new Rect(0, 0, w, h));
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(canvas);
            rtb.Freeze();
            return rtb;
        }
    }
}

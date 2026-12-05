// Slate: recent files on an app's menu (feature 10).
//   Windows keeps a recent-documents list per app identity (AppUserModelID) for jump lists. IApplicationDocumentLists
//   reads it for any app, from any desktop process, as long as it is given the right identity. The identity comes from
//   the app's running window or its shortcut when it declares one, otherwise it is the "implicit" one Windows makes up
//   from the program's path. That rule is undocumented, so a guess is confirmed by the jump list file it would name.
//   The list's own file format (DestList) is undocumented and versioned, and is never parsed.
// Files open with their default handler, as most jump lists do. Read when the menu opens, cached for 30 s.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Controls;

namespace Slate
{
    public static class RecentDocs
    {
        [ComImport, Guid("3c594f9f-9f30-47a1-979a-c9e83d3d0a06"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IApplicationDocumentLists
        {
            void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int GetList(int listType, uint cItems, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
        }
        [ComImport, Guid("86bec222-30f2-47e0-9f25-60d11cd75c28")] class ApplicationDocumentLists { }
        [ComImport, Guid("92CA9DCD-5622-4bba-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IObjectArray
        {
            uint GetCount();
            [PreserveSig] int GetAt(uint i, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }
        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem parent);
            [PreserveSig] int GetDisplayName(uint sigdn, out IntPtr name);
            void GetAttributes(uint mask, out uint attributes);
            void Compare(IShellItem other, uint hint, out int order);
        }
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr findData, uint flags);
        }
        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

        const int AdltRecent = 0;
        const uint SigdnFileSysPath = 0x80058000, SigdnUrl = 0x80068000, SigdnNormalDisplay = 0;
        const string GlyphRecent = "\uE81C", GlyphDocument = "\uE8A5";

        public class RecentItem
        {
            public string Path = "";   // a file or folder path, or a web address
            public string Name = "";   // what the menu shows
        }

        static bool started;
        static readonly Action<ContextMenu, AppEntry, List<OpenWindow>> appMenu = OnAppMenu;

        public static void Init()
        {
            if (started) return;
            started = true;
            Ext.AppMenu.Add(appMenu);
        }

        public static void Shutdown()
        {
            if (!started) return;
            started = false;
            Ext.AppMenu.Remove(appMenu);
            cache.Clear();
        }

        /* ---- the menu ---- */

        class Cached { public DateTime At; public List<RecentItem> Items; }
        static readonly Dictionary<string, Cached> cache = new Dictionary<string, Cached>();

        static void OnAppMenu(ContextMenu menu, AppEntry app, List<OpenWindow> wins)
        {
            var items = For(app, wins);
            if (items.Count == 0) return; // no list, or a wrong identity guess: no "Recent" at all rather than an empty one
            var sub = new MenuItem { Header = "Recent", Icon = Ui.Icon(GlyphRecent, 15, "Ink2") };
            foreach (var it in items)
            {
                var item = it;
                var mi = Ui.MenuItem(GlyphDocument, item.Name, () => Open(item));
                mi.ToolTip = item.Path;
                sub.Items.Add(mi);
            }
            menu.Items.Add(sub);
        }

        static void Open(RecentItem item)
        {
            try { Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true }); }
            catch (Exception ex)
            {
                Log.Write("opening a recent file failed: " + ex.Message);
                var sb = SlateApp.Sidebar;
                if (sb != null) sb.ShowToast("Could not open " + item.Name + ": " + ex.Message, true);
            }
        }

        // The app's recent files now (at most 10), from a 30-second cache so reopening the menu costs nothing.
        public static List<RecentItem> For(AppEntry app, List<OpenWindow> wins)
        {
            if (app == null) return new List<RecentItem>();
            string key = app.Id + "|" + app.Target + "|" + (wins != null && wins.Count > 0 ? wins[0].AppId : "");
            Cached c;
            if (cache.TryGetValue(key, out c) && (DateTime.UtcNow - c.At).TotalSeconds < 30) return c.Items;
            var items = new List<RecentItem>();
            try
            {
                var id = AppIdFor(app, wins);
                if (!string.IsNullOrEmpty(id)) items = Recent(id, 10);
            }
            catch (Exception ex) { Log.Write("recent files for " + app.Name + " failed: " + ex.Message); }
            if (cache.Count > 200) cache.Clear();
            cache[key] = new Cached { At = DateTime.UtcNow, Items = items };
            return items;
        }

        /* ---- which identity ---- */

        /* Declared identities first: a running window's, then the entry's own (a Store app's id, or the one its shortcut
           carries). Only when there is none, the implicit ones made from the program's path. Of those candidates, the
           first whose jump list file exists wins; with none on disk, the first candidate is used unconfirmed. */
        public static List<string> Candidates(AppEntry app, List<OpenWindow> wins)
        {
            var declared = new List<string>();
            if (wins != null)
                foreach (var w in wins) declared.Add(string.IsNullOrEmpty(w.AppId) ? AppIdentity.OfWindow(w.Hwnd) : w.AppId);
            string exe = "";
            if (app.Kind == "aumid") declared.Add(app.Target);
            else if (app.Kind == "lnk")
            {
                declared.Add(AppIdentity.OfShortcut(app.Target));
                try { exe = Shell.ResolveLink(app.Target).Target ?? ""; } catch { }
            }
            else if (app.Kind == "file") exe = app.Target;
            var list = Clean(declared);
            if (list.Count > 0) return list;
            var implicitIds = new List<string>();
            if (IsExe(exe)) implicitIds.Add(ImplicitAppId(exe));
            if (wins != null) foreach (var w in wins) if (IsExe(w.Exe)) implicitIds.Add(ImplicitAppId(w.Exe));
            return Clean(implicitIds);
        }

        static bool IsExe(string path) { return !string.IsNullOrEmpty(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase); }
        static List<string> Clean(IEnumerable<string> ids) { return ids.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }

        public static string AppIdFor(AppEntry app, List<OpenWindow> wins)
        {
            var c = Candidates(app, wins);
            return c.FirstOrDefault(id => File.Exists(JumpListFile(id))) ?? c.FirstOrDefault();
        }

        // Where Windows keeps the app's automatic jump list (it exists once the app has added something to it).
        public static string JumpListFile(string appId)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Recent", "AutomaticDestinations",
                Crc64(appId).ToString("x16") + ".automaticDestinations-ms");
        }

        // The jump list file name hash Windows uses for an AppUserModelID (reflected CRC-64, upper-cased UTF-16LE).
        public static ulong Crc64(string appId)
        {
            ulong crc = ulong.MaxValue; // init all ones, no final XOR
            foreach (var b in Encoding.Unicode.GetBytes((appId ?? "").ToUpperInvariant()))
            {
                crc ^= b;
                for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x92C64265D32139A4UL : crc >> 1;
            }
            return crc;
        }

        // The folders Windows writes as a GUID at the front of an implicit identity (most specific first).
        static readonly string[] FolderIds =
        {
            "{6D809377-6AF0-444B-8957-A3773F02200E}", // Program Files (64-bit)
            "{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}", // Program Files (x86)
            "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}", // System32
            "{F38BF404-1D43-42F2-9305-67DE0B28FC23}", // Windows
            "{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}", // AppData\Local
            "{3EB685DB-65F9-4CF6-A03A-E3EF65729F3D}", // AppData\Roaming
        };
        static List<KeyValuePair<string, string>> knownFolders;

        // Folder path -> its GUID in braces, read once from Windows.
        public static List<KeyValuePair<string, string>> KnownFolders()
        {
            if (knownFolders != null) return knownFolders;
            var list = new List<KeyValuePair<string, string>>();
            foreach (var id in FolderIds)
            {
                IntPtr p = IntPtr.Zero;
                try
                {
                    var g = new Guid(id);
                    if (SHGetKnownFolderPath(ref g, 0, IntPtr.Zero, out p) == 0 && p != IntPtr.Zero)
                    {
                        var path = Marshal.PtrToStringUni(p);
                        if (!string.IsNullOrEmpty(path)) list.Add(new KeyValuePair<string, string>(path, id));
                    }
                }
                catch { }
                finally { if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p); }
            }
            return knownFolders = list;
        }

        /* The identity Windows gives a program that declares none: the known folder it sits in as a GUID, then the rest
           of the path (C:\Program Files\Notepad++\notepad++.exe -> {6D809377-...}\Notepad++\notepad++.exe), or the full
           path outside those folders. The deepest matching folder wins (System32 before Windows). The folder list can
           be passed in, so the self-test does not depend on this PC. */
        public static string ImplicitAppId(string exePath, IList<KeyValuePair<string, string>> folders = null)
        {
            if (string.IsNullOrEmpty(exePath)) return "";
            string full;
            try { full = Path.GetFullPath(exePath); } catch { full = exePath; }
            foreach (var f in (folders ?? KnownFolders()).Where(x => !string.IsNullOrEmpty(x.Key)).OrderByDescending(x => x.Key.TrimEnd('\\').Length))
            {
                var root = f.Key.TrimEnd('\\') + "\\";
                if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full.Length > root.Length)
                    return f.Value.ToUpperInvariant() + "\\" + full.Substring(root.Length);
            }
            return full;
        }

        /* ---- reading the list ---- */

        /* The app's recent items, newest first. Read-only; an identity Windows has no list for gives an empty list.
           Local paths that no longer exist are skipped. Network paths are kept unchecked, because checking one that is
           offline can hold the menu up for seconds. Web addresses (a browser's list) are kept as they are. */
        public static List<RecentItem> Recent(string appId, int max)
        {
            var result = new List<RecentItem>();
            if (string.IsNullOrWhiteSpace(appId) || max <= 0) return result;
            object lists = null, got = null;
            try
            {
                lists = new ApplicationDocumentLists();
                var adl = (IApplicationDocumentLists)lists;
                adl.SetAppID(appId);
                var iid = typeof(IObjectArray).GUID;
                if (adl.GetList(AdltRecent, (uint)max, ref iid, out got) != 0 || got == null) return result;
                var arr = (IObjectArray)got;
                uint n = arr.GetCount();
                var unknown = new Guid("00000000-0000-0000-C000-000000000046");
                for (uint i = 0; i < n && result.Count < max; i++)
                {
                    object o = null;
                    try
                    {
                        if (arr.GetAt(i, ref unknown, out o) != 0 || o == null) continue;
                        var item = Describe(o);
                        if (item != null && !result.Any(r => string.Equals(r.Path, item.Path, StringComparison.OrdinalIgnoreCase))) result.Add(item);
                    }
                    catch { }
                    finally { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }
                }
            }
            catch (Exception ex) { Log.Write("recent list for " + appId + " failed: " + ex.Message); }
            finally
            {
                if (got != null && Marshal.IsComObject(got)) Marshal.ReleaseComObject(got);
                if (lists != null && Marshal.IsComObject(lists)) Marshal.ReleaseComObject(lists);
            }
            return result;
        }

        // One entry of the list (a shell item, or a shortcut for apps such as Word), or null when it cannot be opened.
        static RecentItem Describe(object o)
        {
            var si = o as IShellItem;
            if (si != null)
            {
                var path = DisplayName(si, SigdnFileSysPath);
                if (path.Length > 0) return Local(path);
                var url = DisplayName(si, SigdnUrl);
                if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                {
                    try { return Local(new Uri(url).LocalPath); } catch { return null; }
                }
                if (url.Length > 0 && Uri.IsWellFormedUriString(url, UriKind.Absolute))
                {
                    var name = DisplayName(si, SigdnNormalDisplay);
                    return new RecentItem { Path = url, Name = name.Length > 0 ? name : url };
                }
                return null;
            }
            var link = o as IShellLinkW;
            if (link != null)
            {
                var sb = new StringBuilder(1024);
                if (link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0) == 0 && sb.Length > 0) return Local(sb.ToString());
            }
            return null;
        }

        static RecentItem Local(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            // A share (UNC or a mapped drive letter) is not checked: when it is offline each check waits out the SMB timeout on the UI thread.
            if (!OnNetwork(path) && !File.Exists(path) && !Directory.Exists(path)) return null;
            var name = Path.GetFileName(path.TrimEnd('\\'));
            return new RecentItem { Path = path, Name = string.IsNullOrEmpty(name) ? path : name };
        }

        // GetDriveType reads the drive table only, so it answers at once even for a share that is offline.
        internal static bool OnNetwork(string path)
        {
            if (path.StartsWith("\\\\")) return true;
            try { var root = Path.GetPathRoot(path); return !string.IsNullOrEmpty(root) && new DriveInfo(root).DriveType == DriveType.Network; }
            catch { return false; }
        }

        static string DisplayName(IShellItem si, uint sigdn)
        {
            IntPtr p = IntPtr.Zero;
            try { return si.GetDisplayName(sigdn, out p) == 0 && p != IntPtr.Zero ? Marshal.PtrToStringUni(p) ?? "" : ""; }
            catch { return ""; }
            finally { if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p); }
        }

        /* ---- self-test ---- */

        public static void SelfTest(Action<bool, string> check, string root)
        {
            check(Crc64("Microsoft.Windows.Explorer") == 0xF01B4D95CF55D32AUL && Crc64("MSEdge") == 0xCCBA5A5986C77E43UL, "jump list file hash matches Windows' (Explorer, Edge)");
            check(Crc64("msedge") == Crc64("MSEdge"), "jump list file hash ignores case");
            var pf = Path.Combine(root, "Program Files");
            var folders = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>(root, "{F38BF404-1D43-42F2-9305-67DE0B28FC23}"),
                new KeyValuePair<string, string>(pf, "{6d809377-6af0-444b-8957-a3773f02200e}"),
            };
            var id = ImplicitAppId(Path.Combine(pf, "Notepad++", "notepad++.exe"), folders);
            check(id == "{6D809377-6AF0-444B-8957-A3773F02200E}\\Notepad++\\notepad++.exe", "implicit app identity under Program Files (" + id + ")");
            var outside = Path.Combine(Path.GetTempPath(), "elsewhere", "tool.exe");
            check(ImplicitAppId(outside, folders) == Path.GetFullPath(outside), "implicit app identity outside the known folders is the full path");
            List<RecentItem> none = null;
            try { none = Recent("Slate.SelfTest.NoSuchApp." + Guid.NewGuid().ToString("N"), 10); } catch { }
            check(none != null && none.Count == 0, "recent files for an unknown app are an empty list, not an error");
            check(Candidates(new AppEntry { Kind = "aumid", Target = "Microsoft.Windows.Explorer" }, null).SequenceEqual(new[] { "Microsoft.Windows.Explorer" }), "a Store app's own id is its recent-files identity");
            var sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
            check(OnNetwork("\\\\server\\share\\a.txt") && !OnNetwork(sys) && !OnNetwork("not a path"), "a share path is told from a local one without touching it");
        }
    }
}

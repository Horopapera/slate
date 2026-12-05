// Slate: extra animated group icons from PNG sheets the user adds (feature 13). Drop a 960 by 576 PNG (60 frames,
// 10 across, 96 px each) into <DataDir>\group-icons and press Reload: it joins the Icon submenu of every group.
// Reload only lists the folder and reads each file's 24-byte PNG header; a sheet is decoded when a group first shows it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Slate
{
    public static class IconPacks
    {
        const int MaxPacks = 32, MaxNameLength = 24;
        const long MaxBytes = 8L * 1024 * 1024;

        static readonly Dictionary<string, string> files = new Dictionary<string, string>(); // pack name -> file

        // <DataDir>\group-icons (not Paths.Icons, which is the app icon cache). Made when asked for.
        public static string Folder
        {
            get
            {
                var d = Path.Combine(Paths.DataDir, "group-icons");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        public static int Count { get { lock (files) return files.Count; } }

        // The file behind a pack icon, or null (built-in icons and unknown names have none).
        public static string PathOf(string name)
        {
            string f;
            lock (files) return name != null && files.TryGetValue(name, out f) ? f : null;
        }

        // A file stem as a pack name: lower case, only a-z 0-9 _ -, at most 24 characters. "" when nothing is left.
        public static string NameFor(string stem)
        {
            var sb = new StringBuilder();
            foreach (var c in (stem ?? "").ToLowerInvariant())
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-') sb.Append(c);
            return sb.Length > MaxNameLength ? sb.ToString(0, MaxNameLength) : sb.ToString();
        }

        // A file stem as a menu label: "Rocket Ship" stays "Rocket Ship", "rocket_ship" -> "Rocket ship". Capitals and spaces the user typed stay.
        public static string LabelFor(string stem)
        {
            var t = (stem ?? "").Replace('_', ' ').Replace('-', ' ').Trim();
            if (t.Length > 32) t = t.Substring(0, 32).TrimEnd();
            return t.Length == 0 ? "" : char.ToUpperInvariant(t[0]) + t.Substring(1);
        }

        // Width and height from the PNG header, or false when the file is not a PNG. Cheap: no decoding.
        static bool PngSize(string file, out int w, out int h)
        {
            w = h = 0;
            var b = new byte[24];
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                int got = 0;
                while (got < 24) { int n = f.Read(b, got, 24 - got); if (n <= 0) return false; got += n; }
            }
            if (b[0] != 0x89 || b[1] != 'P' || b[2] != 'N' || b[3] != 'G' || b[12] != 'I' || b[13] != 'H' || b[14] != 'D' || b[15] != 'R') return false;
            w = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
            h = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23];
            return true;
        }

        // Looks at the folder again and tells GroupIcons which packs exist. Safe to call at any time; never throws.
        public static void Reload()
        {
            var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var stems = new Dictionary<string, string>(); // pack name -> file stem, for the menu label
            try
            {
                var dir = Path.Combine(Paths.DataDir, "group-icons");
                if (Directory.Exists(dir))
                {
                    foreach (var file in Directory.GetFiles(dir, "*.png").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    {
                        try
                        {
                            var name = NameFor(Path.GetFileNameWithoutExtension(file));
                            if (name.Length == 0 || found.ContainsKey(name)) continue;
                            if (Array.IndexOf(GroupIcons.BuiltIn, name) >= 0) { Log.Write("group icon file " + Path.GetFileName(file) + " is ignored: the built-in " + name + " wins"); continue; }
                            if (new FileInfo(file).Length > MaxBytes) { Log.Write("group icon file " + Path.GetFileName(file) + " is over 8 MB and is skipped"); continue; }
                            int w, h;
                            if (!PngSize(file, out w, out h) || w != GroupIcons.Cols * GroupIcons.Cell || h != GroupIcons.Rows * GroupIcons.Cell)
                            { Log.Write("group icon file " + Path.GetFileName(file) + " is not a " + GroupIcons.Cols * GroupIcons.Cell + "x" + GroupIcons.Rows * GroupIcons.Cell + " PNG and is skipped"); continue; }
                            if (found.Count >= MaxPacks) { Log.Write("more than " + MaxPacks + " group icon files: " + Path.GetFileName(file) + " is skipped"); continue; }
                            found[name] = file;
                            stems[name] = Path.GetFileNameWithoutExtension(file);
                        }
                        catch (Exception ex) { Log.Write("group icon file " + Path.GetFileName(file) + " could not be listed: " + ex.Message); }
                    }
                }
            }
            catch (Exception ex) { Log.Write("listing group icons failed: " + ex.Message); }
            lock (files) { files.Clear(); foreach (var kv in found) files[kv.Key] = kv.Value; }
            GroupIcons.SetPacks(found.Keys.ToList(), found.Keys.Select(k => LabelFor(stems[k])).ToList());
        }

        public static void Init()
        {
            Reload(); // a directory listing only, nothing is decoded
            Ext.AddSettingsRow("prefs", 160, w =>
            {
                int n = Count;
                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                var open = SettingsWindow.Pill("Pill", "Open folder", null, () => { try { System.Diagnostics.Process.Start(Folder); } catch (Exception ex) { Log.Write("opening the group icon folder failed: " + ex.Message); } });
                var reload = SettingsWindow.Pill("PillQuiet", "Reload", null, () => { Reload(); Store.Commit(); }); // Commit redraws the panel and this page
                reload.Margin = new Thickness(8, 0, 0, 0);
                buttons.Children.Add(open);
                buttons.Children.Add(reload);
                return SettingsWindow.SetRow(Glyph.Tag, "Group icons", n + " extra icon" + (n == 1 ? "" : "s") + ". Add 960 by 576 PNG sheets (60 frames, 10 across, 96 px each) to the folder.", buttons);
            });
        }

        public static void Shutdown() { } // no timers, hooks or watchers: nothing to stop

        public static void SelfTest(Action<bool, string> check, string root)
        {
            var dir = Path.Combine(Paths.DataDir, "group-icons");
            var rocket = Path.Combine(dir, "Rocket Ship.png");
            var bad = Path.Combine(dir, "bad.png");
            var star = Path.Combine(dir, "star.png");
            try
            {
                Directory.CreateDirectory(dir);
                WriteSheet(rocket, 960, 576);
                WriteSheet(bad, 100, 100);
                WriteSheet(star, 960, 576);
                Reload();
                var names = GroupIcons.Names;
                check(names.Take(4).SequenceEqual(GroupIcons.BuiltIn) && names.Length == GroupIcons.Labels.Length, "group icons: built-ins come first and every name has a label");
                check(Array.IndexOf(names, "rocketship") == 4 && GroupIcons.Labels[4] == "Rocket Ship" && names.Count(n => n == "star") == 1, "group icons: a pack file is named from its file, and a built-in name is not taken over");
                check(Array.IndexOf(names, "bad") < 0 && GroupIcons.Sheet("bad") == null, "group icons: a sheet of the wrong size is left out");
                var sheet = GroupIcons.Sheet("rocketship");
                check(sheet != null && sheet.PixelWidth == 960 && sheet.PixelHeight == 576, "group icons: a pack sheet is read when asked for");
                check(GroupIcons.For(new Group { Id = "t1", Name = "Games", Icon = "rocketship" }) == "rocketship" && GroupIcons.For(new Group { Id = "t2", Name = "Favourites", Icon = "RocketShip" }) == "rocketship" && GroupIcons.For(new Group { Id = "t5", Name = "Favourites", Icon = "nosuchpack" }) == "star", "group icons: a pack can be chosen for a group, and an unknown choice falls back to the guess");
                File.Delete(rocket);
                Reload();
                check(Array.IndexOf(GroupIcons.Names, "rocketship") < 0 && GroupIcons.Sheet("rocketship") == null && GroupIcons.For(new Group { Id = "t3", Name = "Favourites", Icon = "rocketship" }) == "star" && GroupIcons.For(new Group { Id = "t4", Name = "Games", Icon = "rocketship" }) == null, "group icons: a removed pack falls back to the guess, never a crash");
                check(NameFor("My Icon (2)!.PNG") == "myicon2png" && NameFor(new string('a', 40)).Length == 24 && NameFor("A_b-C") == "a_b-c" && LabelFor("rocket_ship-x") == "Rocket ship x", "group icons: file names are tidied into names and labels");
            }
            catch (Exception ex) { check(false, "group icons test failed: " + ex.Message); }
            finally
            {
                foreach (var f in new[] { rocket, bad, star }) try { File.Delete(f); } catch { }
                Reload();
            }
        }

        // A plain sheet-sized PNG made without any window or dispatcher.
        static void WriteSheet(string file, int w, int h)
        {
            var pixels = new byte[w * h * 4];
            for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = 200; pixels[i + 1] = 120; pixels[i + 2] = 40; pixels[i + 3] = 255; }
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4)));
            using (var f = File.Create(file)) enc.Save(f);
        }
    }
}

// Slate: dropping files, folders and web links onto the panel (feature 4). Files and folders already have kinds
// ("file", "lnk"); a web link is written as a .url file in Slate's shortcut library and imported as "lnk", so Core needs
// no new kind (Launch, icons and duplicate checks already handle .url). Written with System.Windows.IDataObject in
// full: WinForms and COM have types of the same name. Nothing here runs unless a drop or the menu item is used.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Slate
{
    public static class Drops
    {
        static string[] ExistingPaths(System.Windows.IDataObject d)
        {
            try
            {
                var files = d.GetDataPresent(DataFormats.FileDrop) ? d.GetData(DataFormats.FileDrop) as string[] : null;
                return files == null ? new string[0] : files.Where(p => !string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p))).ToArray();
            }
            catch { return new string[0]; }
        }

        // Browsers offer several formats for one link: the Unicode one first (the ANSI one loses non-Latin addresses).
        static string ReadUrl(System.Windows.IDataObject d)
        {
            foreach (var fmt in new[] { "UniformResourceLocatorW", "UniformResourceLocator", DataFormats.UnicodeText, DataFormats.Text })
            {
                try
                {
                    if (!d.GetDataPresent(fmt)) continue;
                    var raw = d.GetData(fmt);
                    string text = null;
                    var ms = raw as Stream;
                    if (ms != null)
                    {
                        var bytes = new byte[ms.Length];
                        ms.Position = 0;
                        int n = ms.Read(bytes, 0, bytes.Length);
                        text = fmt == "UniformResourceLocatorW" ? Encoding.Unicode.GetString(bytes, 0, n) : Encoding.Default.GetString(bytes, 0, n);
                    }
                    else text = raw as string;
                    if (text == null) continue;
                    var cut = text.IndexOf('\0'); // the streams are zero-terminated
                    if (cut >= 0) text = text.Substring(0, cut);
                    var url = ParseUrl(text);
                    if (url != null) return url;
                }
                catch { }
            }
            return null;
        }

        public static bool CanAccept(System.Windows.IDataObject d)
        {
            if (d == null) return false;
            return AnyExistingPath(d) || ReadUrl(d) != null;
        }

        // CanAccept runs on every DragOver, so stop at the first path that exists instead of probing them all.
        static bool AnyExistingPath(System.Windows.IDataObject d)
        {
            try
            {
                var files = d.GetDataPresent(DataFormats.FileDrop) ? d.GetData(DataFormats.FileDrop) as string[] : null;
                return files != null && files.Any(p => !string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p)));
            }
            catch { return false; }
        }

        // How many new apps were added; groupId is where they go (a smart or unknown group means Apps, AddApps decides).
        public static int Accept(System.Windows.IDataObject d, string groupId)
        {
            if (d == null) return 0;
            var paths = ExistingPaths(d);
            if (paths.Length > 0)
                return Organiser.AddApps(paths.Select(p => Tuple.Create(Shell.IsShortcut(p) ? "lnk" : "file", p, (string)null)), "manual", groupId);
            var url = ReadUrl(d);
            return url != null ? AddLink(url, null, groupId) : 0;
        }

        // A single line holding an http or https address; anything else (javascript:, file:, ftp:, two lines) is refused.
        public static string ParseUrl(string text)
        {
            if (text == null) return null;
            var t = text.Trim();
            if (t.Length == 0 || t.IndexOfAny(new[] { '\r', '\n' }) >= 0) return null;
            Uri u;
            if (!Uri.TryCreate(t, UriKind.Absolute, out u)) return null;
            return u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps ? t : null;
        }

        // Windows reads the [InternetShortcut] section of a .url as ANSI, so the address is saved ASCII-only: host in
        // punycode, path and query percent-encoded.
        public static string AsciiUrl(string url)
        {
            try { var u = new Uri(url); return new UriBuilder(u) { Host = u.IdnHost }.Uri.AbsoluteUri; }
            catch { return url; }
        }

        public static string LinkName(string url, string title)
        {
            var name = string.IsNullOrWhiteSpace(title) ? null : title;
            if (name == null)
            {
                Uri u;
                if (Uri.TryCreate(url ?? "", UriKind.Absolute, out u)) name = u.Host;
                if (name != null && name.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) name = name.Substring(4);
            }
            if (name == null) return "Web link";
            var bad = Path.GetInvalidFileNameChars();
            var clean = new string(name.Where(c => Array.IndexOf(bad, c) < 0 && !char.IsControl(c)).ToArray()).Trim().TrimEnd('.');
            if (clean.Length > 60) clean = clean.Substring(0, 60).TrimEnd();
            return clean.Length == 0 ? "Web link" : clean;
        }

        public static int AddLink(string url, string title, string groupId)
        {
            url = ParseUrl(url);
            if (url == null) return 0;
            var name = LinkName(url, title);
            var path = Paths.Unique(Paths.Shortcuts, name + ".url");
            File.WriteAllText(path, "[InternetShortcut]\r\nURL=" + AsciiUrl(url) + "\r\n", new UTF8Encoding(false));
            int added = 0;
            try { added = Organiser.AddApps(new[] { Tuple.Create("lnk", path, name) }, "manual", groupId); }
            finally { if (added == 0) { try { File.Delete(path); } catch { } } } // a duplicate leaves nothing behind
            return added;
        }

        public static void Init()
        {
            Ext.AddMenu.Add(owner => Ui.MenuItem(Glyph.Page, "Add a web link", () => PromptForLink(owner)));
        }

        public static void Shutdown() { } // nothing runs in the background

        // A small glass dialog: one box, Add and Cancel; a bad address shows a message instead of closing.
        static void PromptForLink(Window owner)
        {
            var box = new TextBox { Style = Ui.Style("Box"), Tag = "https://example.com" };
            try { var clip = Clipboard.GetText(); if (ParseUrl(clip) != null) { box.Text = clip.Trim(); box.SelectAll(); } } catch { }
            var msg = new TextBlock { Foreground = Ui.Brush("Danger"), FontSize = 12.5, Margin = new Thickness(4, 8, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            var win = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent,
                ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Owner = owner, Topmost = owner != null && owner.Topmost,
            };
            Action add = () =>
            {
                var text = box.Text.Trim();
                var url = ParseUrl(text) ?? (text.Length > 0 && text.IndexOf("://", StringComparison.Ordinal) < 0 ? ParseUrl("https://" + text) : null);
                if (url == null) { msg.Text = "That is not a web address. Use one that starts with http:// or https://."; msg.Visibility = Visibility.Visible; msg.UpdateLayout(); A11y.Raise(msg); return; }
                int n = 0;
                try { n = AddLink(url, null, "apps"); }
                catch (Exception ex) { msg.Text = "Could not add it: " + ex.Message; msg.Visibility = Visibility.Visible; msg.UpdateLayout(); A11y.Raise(msg); return; }
                win.Close();
                var sw = owner as SettingsWindow;
                if (sw != null) sw.ShowToast(n > 0 ? "Added the web link." : "That link is already in your panel.");
            };
            var ok = SettingsWindow.Pill("PillPrimary", "Add", null, add);
            var cancel = SettingsWindow.Pill("Pill", "Cancel", null, () => win.Close());
            cancel.Margin = new Thickness(0, 0, 8, 0);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            buttons.Children.Add(cancel); buttons.Children.Add(ok);
            var col = new StackPanel { Width = 380 };
            col.Children.Add(Ui.Text("Add a web link", 15, "Ink", FontWeights.SemiBold));
            col.Children.Add(new Border { Height = 10 });
            col.Children.Add(box); col.Children.Add(msg); col.Children.Add(buttons);
            var card = new Border
            {
                CornerRadius = new CornerRadius(20), Padding = new Thickness(20), Margin = new Thickness(14),
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xF2, 0x14, 0x17, 0x22)),
                BorderBrush = Ui.Brush("LineStrong"), BorderThickness = new Thickness(1), Child = col,
            };
            card.MouseLeftButtonDown += (s, e) => { if (e.OriginalSource is Border || e.OriginalSource is TextBlock) { try { win.DragMove(); } catch { } } };
            win.Content = card;
            win.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) win.Close();
                else if (e.Key == Key.Enter) { add(); e.Handled = true; }
            };
            // The box is named for a screen reader (its hint text is only drawn), and a refusal is spoken as it appears.
            System.Windows.Automation.AutomationProperties.SetName(box, "Web address");
            System.Windows.Automation.AutomationProperties.SetName(win, "Add a web link");
            A11y.MakeLive(msg, true);
            win.Loaded += (s, e) => box.Focus();
            win.ShowDialog();
        }

        public static void SelfTest(Action<bool, string> check, string root)
        {
            check(ParseUrl("https://example.com/a?b") == "https://example.com/a?b" && ParseUrl("  http://example.com  ") == "http://example.com", "drops: http and https addresses are accepted");
            check(ParseUrl("javascript:alert(1)") == null && ParseUrl("file:///C:/x.txt") == null && ParseUrl("ftp://example.com/") == null, "drops: javascript, file and ftp addresses are refused");
            check(ParseUrl("https://a.com\r\nhttps://b.com") == null && ParseUrl("   ") == null && ParseUrl(null) == null && ParseUrl("not a url") == null, "drops: two lines, blanks and plain words are refused");
            check(LinkName("https://www.example.com/x", null) == "example.com" && LinkName("https://example.com", "A: B/C?") == "A BC" && LinkName("https://example.com", new string('x', 90)).Length == 60, "drops: link names lose www and bad filename characters, and are capped");

            var asc = AsciiUrl("https://bücher.example/päth");
            check(asc.All(c => c < 128) && asc.Contains("xn--") && asc.Contains("%C3%A4") && AsciiUrl("https://example.com/a?b") == "https://example.com/a?b", "drops: a web address with non-ASCII characters is saved in ASCII form");

            var saved = Store.Current;
            try
            {
                Store.Current = new State();
                Store.Current.Groups.Add(new Group { Id = "gA", Name = "Ordinary" });
                Store.Current.Groups.Add(new Group { Id = "gR", Name = "Smart", Kind = "recent" });
                Store.Normalise();
                int before = Directory.GetFiles(Paths.Shortcuts, "*.url").Length;
                int n1 = AddLink("https://www.slate-selftest.example/path", null, "gA");
                var files = Directory.GetFiles(Paths.Shortcuts, "*.url");
                check(n1 == 1 && files.Length == before + 1 && Store.Current.Apps.Count(a => a.Target.EndsWith("slate-selftest.example.url", StringComparison.OrdinalIgnoreCase) && a.GroupId == "gA") == 1, "drops: a link is written as a .url in the shortcut library and added to its group");
                int n2 = AddLink("https://www.slate-selftest.example/path", null, "gA");
                check(n2 == 0 && Directory.GetFiles(Paths.Shortcuts, "*.url").Length == before + 1, "drops: the same link twice adds nothing and leaves no extra file");
                check(AddLink("javascript:alert(1)", null, "gA") == 0, "drops: a refused address adds nothing");

                var f = Path.Combine(root, "dropped-selftest.txt");
                File.WriteAllText(f, "x");
                var d = new DataObject(DataFormats.FileDrop, new[] { f });
                check(CanAccept(d) && !CanAccept(new DataObject(DataFormats.FileDrop, new[] { Path.Combine(root, "missing.txt") })) && !CanAccept(new DataObject(DataFormats.UnicodeText, "hello")) && CanAccept(new DataObject(DataFormats.UnicodeText, "https://example.org/")), "drops: files that exist and web addresses are accepted, other things are not");
                int n3 = Accept(d, "gA");
                check(n3 == 1 && Store.Current.Apps.Any(a => a.Kind == "file" && a.Target == f && a.GroupId == "gA"), "drops: a dropped file lands in the ordinary group it was dropped on");
                var f2 = Path.Combine(root, "dropped-selftest2.txt");
                File.WriteAllText(f2, "y");
                Accept(new DataObject(DataFormats.FileDrop, new[] { f2 }), "gR");
                check(Store.Current.Apps.Any(a => a.Target == f2 && a.GroupId == "apps"), "drops: a drop on a smart group goes to Apps");
                int n4 = Accept(new DataObject(DataFormats.UnicodeText, "https://other.slate-selftest.example/"), "gA");
                check(n4 == 1 && Store.Current.Apps.Any(a => a.Target.EndsWith("other.slate-selftest.example.url", StringComparison.OrdinalIgnoreCase) && a.GroupId == "gA"), "drops: a dropped web address becomes a link in the group");
            }
            finally { Store.Current = saved; }
        }
    }
}

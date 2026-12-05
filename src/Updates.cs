// Slate: the daily update check (feature 3). Once a day, one anonymous GET to GitHub's "latest release" endpoint; nothing
// about the user or this PC is sent. A newer release shows in the tray menu and on the About page. Installing is always the
// user's choice in a dialog, and only ever happens after the download's SHA-256 matches a hash published with the release.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Slate
{
    public class ReleaseInfo
    {
        public string Tag = "", Version = "", PageUrl = "", AssetUrl = "", Digest = "";
        public string SumsUrl = ""; // the SHA256SUMS.txt asset, when the API gives no digest for the installer
    }

    // update.json: a side file of its own, so backups of state.json do not churn once a day.
    public class UpdateState
    {
        public string LastCheckUtc = "", ETag = "", Tag = "", Version = "", PageUrl = "", AssetUrl = "", Digest = "", SumsUrl = "", SkippedVersion = "";
    }

    public static class Updates
    {
        public static ReleaseInfo Available { get; private set; }

        const string Api = "https://api.github.com/repos/Horopapera/slate/releases/latest";
        const string AssetName = "SlateSetup.exe";
        static readonly TimeSpan Every = TimeSpan.FromHours(24);
        const long MaxInstaller = 150L * 1024 * 1024;

        static DispatcherTimer timer;
        static int busy;      // 1 while a check runs, so two never overlap
        static int installing; // 1 while a download runs
        static Action<Settings> onSettings;
        static Action<System.Windows.Forms.ContextMenuStrip> trayHook;
        static Func<SettingsWindow, UIElement> versionRow, switchRow;

        static bool Enabled { get { return !Paths.TestMode && Store.Current.Settings.CheckForUpdates; } }
        static string StateFile { get { Directory.CreateDirectory(Paths.DataDir); return Path.Combine(Paths.DataDir, "update.json"); } }

        /* ---------- pure helpers (the self-test covers these without a network) ---------- */

        // "v0.4.1" -> 0.4.1.0; two to four numeric parts, anything after - or + (a suffix) ignored; otherwise null.
        public static Version ParseVersion(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return null;
            var s = tag.Trim();
            if (s[0] == 'v' || s[0] == 'V') s = s.Substring(1);
            int cut = s.IndexOfAny(new[] { '-', '+' });
            if (cut >= 0) s = s.Substring(0, cut);
            var parts = s.Split('.');
            if (parts.Length < 2 || parts.Length > 4) return null;
            var n = new int[4];
            for (int i = 0; i < parts.Length; i++)
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return null;
            return new Version(n[0], n[1], n[2], n[3]);
        }

        public static bool IsNewer(Version candidate, Version running) { return candidate != null && running != null && candidate > running; }

        // 0.4.0.0 shows as 0.4.0; a real fourth part is kept.
        public static string Show(Version v) { return v == null ? "" : v.Revision > 0 ? v.ToString() : v.Major + "." + v.Minor + "." + v.Build; }

        public static Version Running { get { return Assembly.GetExecutingAssembly().GetName().Version; } }

        public static DateTime? ParseUtc(string s)
        {
            DateTime d;
            if (!string.IsNullOrEmpty(s) && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d)) return d.ToUniversalTime();
            return null;
        }

        // Due after 24 hours; a timestamp from the future (clock changed) or none at all counts as due.
        public static bool IsDue(DateTime? lastCheckUtc, DateTime nowUtc)
        {
            if (!lastCheckUtc.HasValue) return true;
            if (lastCheckUtc.Value > nowUtc) return true;
            return nowUtc - lastCheckUtc.Value >= Every;
        }

        // https on GitHub's own hosts only (the release page, and where its downloads are served from, redirects included).
        public static bool UrlAllowed(string url)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || !string.IsNullOrEmpty(u.UserInfo)) return false;
            var h = u.Host.ToLowerInvariant();
            return h == "github.com" || h == "objects.githubusercontent.com" || h == "release-assets.githubusercontent.com";
        }

        static string Str(IDictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
        }

        // The API answer for a release. Null for a draft, a prerelease or a tag that is not a version. AssetUrl stays empty
        // when the release has no SlateSetup.exe (then only the release page is offered).
        public static ReleaseInfo ParseRelease(string json)
        {
            var d = new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024 }.DeserializeObject(json) as IDictionary<string, object>;
            if (d == null) return null;
            object flag;
            if (d.TryGetValue("draft", out flag) && flag is bool && (bool)flag) return null;
            if (d.TryGetValue("prerelease", out flag) && flag is bool && (bool)flag) return null;
            var tag = Str(d, "tag_name");
            var ver = ParseVersion(tag);
            if (ver == null) return null;
            var r = new ReleaseInfo { Tag = tag, Version = Show(ver), PageUrl = Str(d, "html_url") };
            object assets;
            if (d.TryGetValue("assets", out assets) && assets is IEnumerable)
                foreach (var o in (IEnumerable)assets)
                {
                    var a = o as IDictionary<string, object>;
                    if (a == null) continue;
                    var name = Str(a, "name");
                    if (name.Equals(AssetName, StringComparison.OrdinalIgnoreCase)) { r.AssetUrl = Str(a, "browser_download_url"); r.Digest = Str(a, "digest"); }
                    else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) r.SumsUrl = Str(a, "browser_download_url");
                }
            return r;
        }

        static bool IsHex64(string s)
        {
            return s != null && s.Length == 64 && s.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'));
        }

        // "sha256:<hex>" from the API -> lower-case hex, or null.
        public static string DigestHex(string digest)
        {
            if (string.IsNullOrEmpty(digest)) return null;
            var d = digest.Trim();
            if (!d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return null;
            d = d.Substring(7);
            return IsHex64(d) ? d.ToLowerInvariant() : null;
        }

        // The hash for one file out of a sha256sum style list ("<hex>  name" or "<hex> *name"); other lines are ignored.
        public static string ShaFromSums(string text, string fileName)
        {
            if (string.IsNullOrEmpty(text)) return null;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                int sp = line.IndexOfAny(new[] { ' ', '\t' });
                if (sp <= 0) continue;
                var hex = line.Substring(0, sp);
                var name = line.Substring(sp).Trim().TrimStart('*').Replace('\\', '/');
                if (IsHex64(hex) && Path.GetFileName(name).Equals(fileName, StringComparison.OrdinalIgnoreCase)) return hex.ToLowerInvariant();
            }
            return null;
        }

        // The request, built but not sent: exactly the headers below, no cookies, no query string, nothing that identifies the user.
        public static HttpWebRequest BuildRequest(string etag)
        {
            var req = (HttpWebRequest)WebRequest.Create(Api);
            req.Method = "GET";
            req.UserAgent = "Slate-update-check";
            req.Accept = "application/vnd.github+json";
            req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            if (!string.IsNullOrEmpty(etag)) req.Headers.Add("If-None-Match", etag);
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            req.CookieContainer = null;
            return req;
        }

        static ReleaseInfo Evaluate(UpdateState st)
        {
            var v = ParseVersion(st.Tag);
            if (v == null || !IsNewer(v, Running) || Show(v) == st.SkippedVersion) return null;
            return new ReleaseInfo { Tag = st.Tag, Version = Show(v), PageUrl = st.PageUrl, AssetUrl = st.AssetUrl, Digest = st.Digest, SumsUrl = st.SumsUrl };
        }

        static UpdateState LoadState() { return Store.ReadJson<UpdateState>(StateFile) ?? new UpdateState(); }
        static void SaveState(UpdateState st) { try { Store.WriteJson(StateFile, st); } catch (Exception ex) { Log.Write("update.json not saved: " + ex.Message); } }

        // Runs on the UI thread when there is one; the check and the download run on a Task.
        static void Post(Action a)
        {
            var app = Application.Current;
            if (app == null) a(); else app.Dispatcher.BeginInvoke(a);
        }

        static void Say(string msg, bool error)
        {
            Post(() => { var sb = SlateApp.Sidebar; if (sb != null) sb.ShowToast(msg, error); });
        }

        /* ---------- lifetime ---------- */

        public static void Init()
        {
            // The menu entry and About rows are plain UI and appear everywhere; only requests are held back in test mode.
            trayHook = BuildTrayMenu;
            Ext.TrayMenu.Add(trayHook);
            onSettings = s => Apply(s.CheckForUpdates);
            Ext.SettingsChanged.Add(onSettings);
            versionRow = BuildVersionRow;
            switchRow = BuildSwitchRow;
            Ext.AddSettingsRow("about", 10, versionRow);
            Ext.AddSettingsRow("about", 11, switchRow);
            if (Paths.TestMode) return;
            try { Available = Evaluate(LoadState()); } catch (Exception ex) { Log.Write("update.json unreadable: " + ex.Message); }
            Apply(Store.Current.Settings.CheckForUpdates);
            var dir = Path.Combine(Paths.DataDir, "update");
            Task.Run(() => CleanUp(dir));
        }

        // Installers already used (this version or older) and broken-off downloads, each the size of all of Slate,
        // would otherwise pile up in the update folder for good. A newer installer that was never run is kept.
        static void CleanUp(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (var f in Directory.GetFiles(dir))
                    if (Leftover(Path.GetFileName(f), Running)) { try { File.Delete(f); } catch (Exception ex) { Log.Write("update folder: " + Path.GetFileName(f) + " not removed: " + ex.Message); } }
            }
            catch (Exception ex) { Log.Write("update folder not tidied: " + ex.Message); }
        }

        // Pure: whether a file in the update folder can go. Only Slate's own names are ever touched.
        public static bool Leftover(string name, Version running)
        {
            if (string.IsNullOrEmpty(name) || running == null) return false;
            if (name.EndsWith(".part", StringComparison.OrdinalIgnoreCase)) return name.StartsWith("SlateSetup-", StringComparison.OrdinalIgnoreCase);
            if (!name.StartsWith("SlateSetup-", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            Version v;
            return Version.TryParse(name.Substring(11, name.Length - 15), out v) && !IsNewer(v, running);
        }

        // The one timer exists only while checking is on.
        static void Apply(bool on)
        {
            if (Paths.TestMode) return;
            if (!on)
            {
                if (timer != null) { timer.Stop(); timer.Tick -= OnTick; timer = null; }
                Available = null;
                return;
            }
            if (Available == null) { try { Available = Evaluate(LoadState()); } catch { } }
            if (timer != null) return;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) }; // the first look comes shortly after start, later ones hourly
            timer.Tick += OnTick;
            timer.Start();
        }

        static void OnTick(object sender, EventArgs e)
        {
            if (timer == null) return;
            timer.Interval = TimeSpan.FromHours(1);
            if (!Enabled) return;
            bool due;
            try { due = IsDue(ParseUtc(LoadState().LastCheckUtc), DateTime.UtcNow); } catch { due = true; }
            if (due) StartCheck(false, null);
        }

        public static void Shutdown()
        {
            if (timer != null) { timer.Stop(); timer.Tick -= OnTick; timer = null; }
            if (trayHook != null) { Ext.TrayMenu.Remove(trayHook); trayHook = null; }
            if (onSettings != null) { Ext.SettingsChanged.Remove(onSettings); onSettings = null; }
            if (versionRow != null || switchRow != null)
            {
                var v = versionRow; var s = switchRow;
                Ext.SettingsRows.RemoveAll(r => r.Build == v || r.Build == s);
                versionRow = null; switchRow = null;
            }
        }

        /* ---------- the check ---------- */

        // manual: from "Check now", which reports back through done (on the UI thread); the daily tick says nothing unless a new version turns up.
        public static void StartCheck(bool manual, Action<string, bool> done)
        {
            if (!Enabled)
            {
                if (done != null) done(Paths.TestMode ? "Update checks are off in test mode." : "Turn on \"Check for updates\" first.", true);
                return;
            }
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) { if (done != null) done("Already checking.", false); return; }
            Task.Run(() =>
            {
                UpdateState st = null; string err = null;
                try { st = Fetch(); }
                catch (Exception ex) { err = ex.Message; Log.Write("update check failed: " + ex.Message); }
                finally { Interlocked.Exchange(ref busy, 0); }
                Post(() => Finish(st, err, manual, done));
            });
        }

        static void Finish(UpdateState st, string err, bool manual, Action<string, bool> done)
        {
            if (!Enabled) return; // switched off while the request was out
            var before = Available;
            if (st != null) Available = Evaluate(st);
            bool fresh = Available != null && (before == null || before.Version != Available.Version);
            if (fresh && !manual) Say("Slate " + Available.Version + " is available. Right-click the tray icon to update.", false);
            if (done != null)
            {
                if (err != null) done("Could not check for updates right now. Slate will try again later.", true);
                else if (Available != null) done("Slate " + Available.Version + " is available.", false);
                else done("Slate is up to date.", false);
            }
        }

        // Worker thread. Returns the new state; throws on any failure (the caller logs it and says nothing).
        static UpdateState Fetch()
        {
            var st = LoadState();
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; // Slate offers only TLS 1.0 otherwise; 12288 is TLS 1.3
            try
            {
                using (var resp = (HttpWebResponse)BuildRequest(st.ETag).GetResponse())
                {
                    string body;
                    using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) body = ReadCapped(rd, 2 * 1024 * 1024);
                    var r = ParseRelease(body);
                    var etag = resp.Headers["ETag"] ?? "";
                    if (r == null) { st.Tag = ""; st.Version = ""; st.PageUrl = ""; st.AssetUrl = ""; st.Digest = ""; st.SumsUrl = ""; }
                    else { st.Tag = r.Tag; st.Version = r.Version; st.PageUrl = r.PageUrl; st.AssetUrl = r.AssetUrl; st.Digest = r.Digest; st.SumsUrl = r.SumsUrl; }
                    st.ETag = etag;
                }
            }
            catch (WebException ex) when ((ex.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotModified) { } // 304: nothing new, stamped below
            catch { Stamp(st); throw; } // a day's wait on any failure: bad HTTP status, malformed or oversized body, read timeout
            Stamp(st);
            return st;
        }

        static void Stamp(UpdateState st)
        {
            st.LastCheckUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            SaveState(st);
        }

        static string ReadCapped(TextReader rd, int max)
        {
            var sb = new StringBuilder(); var buf = new char[4096]; int n;
            while ((n = rd.Read(buf, 0, buf.Length)) > 0) { sb.Append(buf, 0, n); if (sb.Length > max) throw new IOException("answer too large"); }
            return sb.ToString();
        }

        /* ---------- installing ---------- */

        enum Choice { Cancel, Update, Page, Skip }

        // Whether a hash can be had for the installer (from the API digest, or from SHA256SUMS.txt when that is fetched).
        static bool CanVerify(ReleaseInfo r)
        {
            return UrlAllowed(r.AssetUrl) && (DigestHex(r.Digest) != null || UrlAllowed(r.SumsUrl));
        }

        static void BuildTrayMenu(System.Windows.Forms.ContextMenuStrip m)
        {
            var r = Available;
            if (r == null || !Enabled) return;
            var item = new System.Windows.Forms.ToolStripMenuItem("Update to Slate " + r.Version + "...") { Tag = "ext" };
            item.Click += (s, e) => Ext.Safely("update dialog", () => Ask(r));
            m.Items.Insert(0, item);
            m.Items.Insert(1, new System.Windows.Forms.ToolStripSeparator { Tag = "ext" });
        }

        // Public so the About page's "Update" pill and the menu share it.
        public static void Ask(ReleaseInfo r)
        {
            if (r == null) return;
            var dlg = new UpdateDialog(r, Show(Running), CanVerify(r));
            dlg.ShowDialog();
            switch (dlg.Result)
            {
                case Choice.Update: Install(r); break;
                case Choice.Page: OpenPage(r); break;
                case Choice.Skip:
                    var st = LoadState();
                    st.SkippedVersion = r.Version;
                    SaveState(st);
                    Available = null;
                    Say("Slate " + r.Version + " skipped. A newer one will still be offered.", false);
                    break;
            }
        }

        static void OpenPage(ReleaseInfo r)
        {
            if (!UrlAllowed(r.PageUrl)) { Say("The release page address looks wrong, so Slate did not open it.", true); return; }
            try { Process.Start(r.PageUrl); } catch (Exception ex) { Log.Write("release page not opened: " + ex.Message); Say("Slate could not open the release page.", true); }
        }

        static void Install(ReleaseInfo r)
        {
            if (!CanVerify(r)) { OpenPage(r); return; }
            if (Interlocked.CompareExchange(ref installing, 1, 0) != 0) return;
            Say("Downloading Slate " + r.Version + "...", false);
            Task.Run(() =>
            {
                string file = null, problem = null;
                try { file = Download(r, out problem); }
                catch (Exception ex) { problem = "The download failed."; Log.Write("update download failed: " + ex.Message); }
                finally { Interlocked.Exchange(ref installing, 0); }
                Post(() =>
                {
                    if (file == null) { Say(problem ?? "The update could not be installed.", true); return; }
                    try
                    {
                        Process.Start(file, "/quiet /fromupdate"); // the installer stops this Slate politely and starts the new one (or, if it fails, says so and starts this one again)
                        SlateApp.Quit();
                    }
                    catch (Exception ex) { Log.Write("installer not started: " + ex.Message); Say("Slate could not start the installer.", true); }
                });
            });
        }

        // Worker thread. The path of a verified installer, or null with the reason in problem.
        static string Download(ReleaseInfo r, out string problem)
        {
            problem = null;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            var expected = DigestHex(r.Digest);
            if (expected == null && UrlAllowed(r.SumsUrl))
            {
                var rq = Plain(r.SumsUrl);
                using (var resp = (HttpWebResponse)rq.GetResponse())
                {
                    if (!UrlAllowed(resp.ResponseUri.AbsoluteUri)) { problem = "The update was refused: its hash list came from an unexpected address."; return null; }
                    using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) expected = ShaFromSums(ReadCapped(rd, 256 * 1024), AssetName);
                }
            }
            if (expected == null) { problem = "The update was refused: Slate found no published hash to check it against."; return null; }
            if (!UrlAllowed(r.AssetUrl)) { problem = "The update was refused: the download address is not on GitHub."; return null; }

            var dir = Path.Combine(Paths.DataDir, "update");
            Directory.CreateDirectory(dir);
            var safeVer = new string(r.Version.Where(c => char.IsDigit(c) || c == '.').ToArray());
            var file = Path.Combine(dir, "SlateSetup-" + safeVer + ".exe");
            var part = file + ".part";
            string actual;
            try
            {
                using (var resp = (HttpWebResponse)Plain(r.AssetUrl).GetResponse())
                {
                    // Redirects have been followed: the file must still come from GitHub, before a byte of it is kept.
                    if (!UrlAllowed(resp.ResponseUri.AbsoluteUri)) { problem = "The update was refused: the download was redirected away from GitHub."; return null; }
                    if (resp.ContentLength > MaxInstaller) { problem = "The update was refused: the download is larger than expected."; return null; }
                    using (var sha = SHA256.Create())
                    using (var src = resp.GetResponseStream())
                    using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        var buf = new byte[81920]; long total = 0; int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += n;
                            if (total > MaxInstaller) { dst.Close(); try { File.Delete(part); } catch { } problem = "The update was refused: the download is larger than expected."; return null; }
                            sha.TransformBlock(buf, 0, n, null, 0);
                            dst.Write(buf, 0, n);
                        }
                        sha.TransformFinalBlock(buf, 0, 0);
                        actual = string.Concat(sha.Hash.Select(b => b.ToString("x2")));
                    }
                }
            }
            catch { try { File.Delete(part); } catch { } throw; } // a download cut off half way (network gone, read timeout) leaves nothing behind
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(part); } catch { }
                Log.Write("update refused: SHA-256 mismatch for " + r.Version);
                problem = "The update was refused: the download did not match its published checksum, so it was deleted.";
                return null;
            }
            if (File.Exists(file)) File.Delete(file);
            File.Move(part, file);
            return file;
        }

        static HttpWebRequest Plain(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Slate-update-check";
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.CookieContainer = null;
            return req;
        }

        /* ---------- the confirmation dialog: WPF and WinForms message boxes cannot carry four buttons ---------- */

        class UpdateDialog : Window
        {
            public Choice Result = Choice.Cancel;

            public UpdateDialog(ReleaseInfo r, string running, bool canInstall)
            {
                Title = "Slate update";
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                SizeToContent = SizeToContent.WidthAndHeight;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                Topmost = true;
                ShowInTaskbar = false;
                MaxWidth = 460;
                Background = Ui.Brush("Sunk");
                FontFamily = (System.Windows.Media.FontFamily)Ui.Res("Body");
                FontSize = 13.5;
                Foreground = Ui.Brush("Ink");

                var body = new StackPanel { Margin = new Thickness(24) };
                body.Children.Add(new TextBlock { Text = "Slate " + r.Version + " is available", FontFamily = (System.Windows.Media.FontFamily)Ui.Res("Display"), FontSize = 22, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
                body.Children.Add(new TextBlock
                {
                    Text = "You have Slate " + running + ". " + (canInstall
                        ? "Update now downloads the installer from GitHub, checks it against the checksum published with the release, then installs and restarts Slate. Your apps and settings are kept."
                        : "Slate cannot check this download against a published checksum, so it will not install it for you. You can open the release page and install from there."),
                    Foreground = Ui.Brush("Ink2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 18)
                });
                var buttons = new WrapPanel();
                Action<Button> add = b => { b.Margin = new Thickness(0, 0, 8, 8); buttons.Children.Add(b); };
                if (canInstall) add(SettingsWindow.Pill("PillPrimary", "Update now", null, () => Close(Choice.Update)));
                add(SettingsWindow.Pill("Pill", "Open the release page", null, () => Close(Choice.Page)));
                add(SettingsWindow.Pill("PillQuiet", "Skip this version", null, () => Close(Choice.Skip)));
                add(SettingsWindow.Pill("PillQuiet", "Cancel", null, () => Close(Choice.Cancel)));
                body.Children.Add(buttons);

                var frame = new Border { BorderBrush = Ui.Brush("LineStrong"), BorderThickness = new Thickness(1), Child = body };
                frame.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } } };
                Content = frame;
                KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(Choice.Cancel); };
                // Opens with the keyboard on the first choice (otherwise nothing has focus and Tab starts nowhere), and a
                // screen reader names the dialog by its heading.
                System.Windows.Automation.AutomationProperties.SetName(this, "Slate " + r.Version + " is available");
                Loaded += (s, e) => { var first = buttons.Children.OfType<Button>().FirstOrDefault(); if (first != null) first.Focus(); };
            }

            void Close(Choice c) { Result = c; Close(); }
        }

        /* ---------- Settings > About ---------- */

        static UIElement BuildVersionRow(SettingsWindow w)
        {
            var st = LoadState();
            var r = Available;
            var last = ParseUtc(st.LastCheckUtc);
            string desc = r != null ? "Slate " + r.Version + " is available."
                : !Store.Current.Settings.CheckForUpdates ? "Update checks are off."
                : last.HasValue ? "Last checked " + last.Value.ToLocalTime().ToString("d MMM yyyy, h:mm tt", CultureInfo.CurrentCulture) + ". Nothing newer yet."
                : "Not checked yet.";
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            if (r != null)
            {
                var up = SettingsWindow.Pill("PillPrimary", "Update", null, () => Ext.Safely("update dialog", () => Ask(r)));
                up.Margin = new Thickness(0, 0, 8, 0);
                controls.Children.Add(up);
            }
            TextBlock descBlock = null; // set by SetRow below, before any click can use it
            Button check = null;
            check = SettingsWindow.Pill("Pill", "Check now", null, () =>
            {
                check.IsEnabled = false;
                descBlock.Text = "Checking...";
                StartCheck(true, (msg, err) =>
                {
                    w.ShowToast(msg, err);
                    try { w.ShowTab("about"); } catch { }
                });
            });
            controls.Children.Add(check);
            var row = SettingsWindow.SetRow(Glyph.Info, "Version " + Show(Running), desc, controls, out descBlock, 58);
            return row;
        }

        static UIElement BuildSwitchRow(SettingsWindow w)
        {
            var sw = SettingsWindow.Switch(Store.Current.Settings.CheckForUpdates, v => w.SaveSettings(x => x.CheckForUpdates = v));
            return SettingsWindow.SetRow(Glyph.Shield, "Check for updates once a day", "Sends nothing about you or this PC: one plain request to GitHub for the latest release.", sw, 48);
        }

        /* ---------- self-test: pure, no network, no UI ---------- */

        public static void SelfTest(Action<bool, string> check, string root)
        {
            var v041 = ParseVersion("v0.4.1");
            check(v041 != null && v041 == new Version(0, 4, 1, 0), "update check: ParseVersion reads v0.4.1");
            var v04 = ParseVersion("0.4");
            check(v04 != null && v04 == new Version(0, 4, 0, 0), "update check: ParseVersion accepts two parts");
            check(ParseVersion("banana") == null && ParseVersion("") == null && ParseVersion("1") == null && ParseVersion("1.2.3.4.5") == null && ParseVersion("v1.x") == null, "update check: ParseVersion rejects what is not a version");
            check(ParseVersion("v0.4.1-beta") == new Version(0, 4, 1, 0), "update check: a suffix after - is ignored");
            check(Show(new Version(0, 4, 0, 0)) == "0.4.0" && Show(new Version(1, 2, 3, 4)) == "1.2.3.4", "update check: versions display without a zero fourth part");

            check(IsNewer(new Version(0, 4, 0, 0), new Version(0, 3, 0, 0)) && !IsNewer(new Version(0, 3, 0, 0), new Version(0, 3, 0, 0)) && !IsNewer(new Version(0, 2, 9, 0), new Version(0, 3, 0, 0)) && !IsNewer(null, new Version(0, 3, 0, 0)), "update check: IsNewer compares versions");
            var v4 = new Version(0, 4, 0, 0);
            check(Leftover("SlateSetup-0.4.0.exe", v4) && Leftover("SlateSetup-0.3.0.exe", v4) && !Leftover("SlateSetup-0.4.1.exe", v4) && Leftover("SlateSetup-0.5.0.exe.part", v4)
                && !Leftover("SlateSetup-.exe", v4) && !Leftover("notes.txt", v4) && !Leftover("other.part", v4) && !Leftover("SlateSetup-x.exe", v4),
                "update folder: used installers and broken-off downloads go, a newer installer and anything not Slate's stay");
            // In a development build the installer's source sits beside bin: its version must be this one, or the Uninstall
            // entry and the update check would disagree about which Slate is installed.
            var setupSrc = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "..", "setup", "Setup.cs");
            if (File.Exists(setupSrc)) check(File.ReadAllText(setupSrc).Contains("AssemblyVersion(\"" + Running + "\")"), "the installer carries the same version as Slate (" + Running + ")");

            var now = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
            check(!IsDue(now.AddHours(-23), now), "update check: not due after 23 hours");
            check(IsDue(now.AddHours(-25), now), "update check: due after 25 hours");
            check(IsDue(now.AddHours(2), now), "update check: a timestamp from the future counts as due");
            check(IsDue(null, now) && IsDue(ParseUtc("garbage"), now), "update check: no usable timestamp counts as due");
            check(ParseUtc(now.ToString("o", CultureInfo.InvariantCulture)) == now, "update check: the saved timestamp round-trips");

            const string sample = @"{""tag_name"":""v0.4.1"",""html_url"":""https://github.com/Horopapera/slate/releases/tag/v0.4.1"",""draft"":false,""prerelease"":false,
""assets"":[{""name"":""SHA256SUMS.txt"",""browser_download_url"":""https://github.com/Horopapera/slate/releases/download/v0.4.1/SHA256SUMS.txt"",""digest"":null},
{""name"":""SlateSetup.exe"",""browser_download_url"":""https://github.com/Horopapera/slate/releases/download/v0.4.1/SlateSetup.exe"",""digest"":""sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef""}]}";
            var rel = ParseRelease(sample);
            check(rel != null && rel.Tag == "v0.4.1" && rel.Version == "0.4.1" && rel.PageUrl.EndsWith("/v0.4.1") && rel.AssetUrl.EndsWith("/v0.4.1/SlateSetup.exe") && rel.SumsUrl.EndsWith("SHA256SUMS.txt"), "update check: ParseRelease picks SlateSetup.exe and the release page");
            check(rel != null && DigestHex(rel.Digest) == "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", "update check: the asset digest is read");
            check(DigestHex("sha256:xyz") == null && DigestHex("md5:0123") == null && DigestHex("") == null && DigestHex(null) == null, "update check: a malformed digest is not trusted");
            check(ParseRelease(sample.Replace("\"prerelease\":false", "\"prerelease\":true")) == null && ParseRelease(sample.Replace("\"draft\":false", "\"draft\":true")) == null && ParseRelease(sample.Replace("v0.4.1\",\"html", "nightly\",\"html")) == null && ParseRelease("[]") == null, "update check: drafts, prereleases and non-version tags are ignored");
            var bare = ParseRelease(@"{""tag_name"":""v0.5"",""html_url"":""https://github.com/x"",""assets"":[]}");
            check(bare != null && bare.AssetUrl == "" && bare.Digest == "", "update check: a release without an installer asset has no asset URL");

            const string h1 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", h2 = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
            var sums = h1 + "  Other.zip\r\nnot a hash line SlateSetup.exe\r\n" + h2 + " *SlateSetup.exe\r\n";
            check(ShaFromSums(sums, "SlateSetup.exe") == h2.ToLowerInvariant(), "update check: ShaFromSums finds the SlateSetup.exe line");
            check(ShaFromSums(h1 + "  Other.zip\n", "SlateSetup.exe") == null && ShaFromSums("", "SlateSetup.exe") == null && ShaFromSums(null, "SlateSetup.exe") == null, "update check: ShaFromSums ignores other files");

            check(UrlAllowed("https://github.com/Horopapera/slate/releases/download/v1/SlateSetup.exe") && UrlAllowed("https://objects.githubusercontent.com/x/y") && UrlAllowed("https://release-assets.githubusercontent.com/x"), "update check: https GitHub hosts are accepted");
            check(!UrlAllowed("http://github.com/x") && !UrlAllowed("https://evil.example/github.com") && !UrlAllowed("https://github.com.evil.example/x") && !UrlAllowed("https://user@github.com/x") && !UrlAllowed("ftp://github.com/x") && !UrlAllowed("") && !UrlAllowed(null) && !UrlAllowed("not a url"), "update check: http and other hosts are refused");

            var req = BuildRequest(null);
            var allowed = new HashSet<string>(new[] { "User-Agent", "Accept", "X-GitHub-Api-Version", "If-None-Match" }, StringComparer.OrdinalIgnoreCase);
            check(req.UserAgent == "Slate-update-check" && req.Accept == "application/vnd.github+json" && req.Headers["X-GitHub-Api-Version"] == "2022-11-28" && req.Headers["If-None-Match"] == null, "update check: the request has the agreed user agent and headers");
            check(req.Headers.AllKeys.All(k => allowed.Contains(k)) && req.RequestUri.AbsoluteUri == Api && req.RequestUri.Query == "" && req.Timeout == 15000 && req.CookieContainer == null && req.Method == "GET", "update check: the request carries no other headers, cookies or query string");
            var req2 = BuildRequest("\"abc123\"");
            check(req2.Headers["If-None-Match"] == "\"abc123\"" && req2.Headers.AllKeys.All(k => allowed.Contains(k)), "update check: the stored ETag is sent as If-None-Match and nothing else changes");

            var st = new UpdateState { Tag = "v9.0.0", PageUrl = "https://github.com/x", AssetUrl = "https://github.com/y", Digest = "sha256:" + h1 };
            var ev = Evaluate(st);
            check(ev != null && ev.Version == "9.0.0", "update check: a newer cached release becomes available");
            st.SkippedVersion = "9.0.0";
            check(Evaluate(st) == null, "update check: a skipped version is not offered again");
            check(Evaluate(new UpdateState { Tag = "v0.0.1" }) == null && Evaluate(new UpdateState()) == null, "update check: an older or empty release is not offered");
        }
    }
}

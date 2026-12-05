// Slate: media controls in the panel (feature 7). One 48 px row under the volume line while something is playing:
// album art, title and artist, previous / play-pause / next. It reads Windows' own media session (the one the volume
// flyout and the lock screen use), so any player that shows there works. Event driven: no timer, no polling, and it
// runs only while the status rows are in view and the setting is on.
// If the WinRT side cannot be started, the row falls back to three buttons that send the media keys.
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Slate
{
    public static class Media
    {
        // "Title, Artist" for the media row: either may be empty, trimmed, at most 80 characters.
        public static string Caption(string title, string artist)
        {
            string t = (title ?? "").Trim(), a = (artist ?? "").Trim();
            string s = t.Length > 0 && a.Length > 0 ? t + ", " + a : t + a;
            return s.Length > 80 ? s.Substring(0, 80).TrimEnd() : s;
        }

        /* ---- what the panel needs to know, free of any WinRT type (so a failure to load them is catchable) ---- */
        sealed class Info
        {
            public bool Has, Playing, CanPrev, CanNext, CanToggle;
            public string Title = "", Artist = "";
            public ImageSource Art;
        }

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        static Dispatcher ui;
        static bool inited, running, fallback, reading, again;
        static int gen;                 // bumped on every Stop, so a late answer from an old session is dropped
        static Link link;
        static Grid row;
        static StackPanel label, buttons;
        static Button artBtn, prevBtn, playBtn, nextBtn;
        static Image artImg;
        static TextBlock artGlyph, titleText, artistText, playGlyph;

        public static void Init()
        {
            if (inited) return;
            inited = true;
            var sb = SlateApp.Sidebar;
            if (sb == null) return;
            ui = sb.Dispatcher;
            sb.StatusShownChanged += OnStatus;
            Ext.SettingsChanged.Add(OnSettings);
            Ext.AddSettingsRow("prefs", 120, w => SettingsWindow.SetRow(null, "Media controls",
                "While something is playing, the panel shows its title and cover with previous, play and next buttons, under the clock, whenever the clock shows in the panel.",
                SettingsWindow.Switch(Store.Current.Settings.MediaControls, v => w.SaveSettings(x => x.MediaControls = v))));
            Evaluate();
        }

        public static void Shutdown()
        {
            if (!inited) return;
            inited = false;
            var sb = SlateApp.Sidebar;
            if (sb != null) sb.StatusShownChanged -= OnStatus;
            Ext.SettingsChanged.Remove(OnSettings);
            Stop();
        }

        static void OnStatus(bool shown) { Evaluate(); }
        static void OnSettings(Settings s) { Evaluate(); }

        static void Evaluate()
        {
            var sb = SlateApp.Sidebar;
            bool want = inited && sb != null && !Paths.TestMode && sb.StatusShown && Store.Current.Settings.MediaControls;
            if (want && !running) Start(); else if (!want && running) Stop();
        }

        static void Start()
        {
            running = true;
            fallback = false;
            int g = ++gen;
            Build();
            // RequestAsync on a pool thread (MTA): from the UI's STA it is unverified.
            Task.Run(() => Link.Connect(OnChanged)).ContinueWith(t => ui.BeginInvoke(new Action(() =>
            {
                if (g != gen || !running) { if (t.Status == TaskStatus.RanToCompletion) t.Result.Dispose(); return; }
                if (t.Status != TaskStatus.RanToCompletion)
                {
                    var ex = t.Exception == null ? null : t.Exception.GetBaseException();
                    Log.Write("media sessions not available, using the media keys: " + (ex == null ? "unknown" : ex.Message));
                    UseFallback();
                    return;
                }
                link = t.Result;
                Refresh();
            })));
        }

        static void Stop()
        {
            running = false;
            gen++;
            reading = false; again = false;
            var l = link; link = null;
            if (l != null) { try { l.Dispose(); } catch (Exception ex) { Log.Write("media stop: " + ex.Message); } }
            if (row != null)
            {
                var p = row.Parent as Panel;
                if (p != null) p.Children.Remove(row);
                // let go of the cover and everything that holds it
                row = null; label = null; buttons = null; artBtn = prevBtn = playBtn = nextBtn = null; artImg = null; artGlyph = titleText = artistText = playGlyph = null;
            }
        }

        // Called by Link on any thread: the session came or went, or its title, art or state changed.
        static void OnChanged()
        {
            int g = gen;
            var d = ui;
            if (d != null) d.BeginInvoke(new Action(() => { if (g == gen && running) Refresh(); }));
        }

        // One read at a time; a change that arrives during a read triggers one more read afterwards.
        static void Refresh()
        {
            if (!running || link == null || fallback) return;
            if (reading) { again = true; return; }
            reading = true;
            int g = gen;
            var l = link;
            Task.Run(() => l.Read()).ContinueWith(t => ui.BeginInvoke(new Action(() =>
            {
                if (g != gen || !running) return;
                reading = false;
                Info info = null;
                if (t.Status == TaskStatus.RanToCompletion) info = t.Result;
                else Log.Write("media read failed: " + (t.Exception == null ? "" : t.Exception.GetBaseException().Message));
                Apply(info);
                if (again) { again = false; Refresh(); }
            })));
        }

        static void UseFallback()
        {
            if (!running || row == null) return;
            fallback = true;
            link = null;
            row.Visibility = Visibility.Visible;
            artBtn.Visibility = Visibility.Collapsed;
            label.Visibility = Visibility.Collapsed;
            Grid.SetColumn(buttons, 0); Grid.SetColumnSpan(buttons, 3);
            buttons.HorizontalAlignment = HorizontalAlignment.Left;
            prevBtn.IsEnabled = playBtn.IsEnabled = nextBtn.IsEnabled = true;
            playGlyph.Text = "";
            prevBtn.ToolTip = "Previous track"; playBtn.ToolTip = "Play or pause"; nextBtn.ToolTip = "Next track";
        }

        static void Apply(Info i)
        {
            if (row == null) return;
            if (i == null || !i.Has) { row.Visibility = Visibility.Collapsed; artImg.Source = null; return; }
            row.Visibility = Visibility.Visible;
            titleText.Text = i.Title.Length > 0 ? i.Title : "Playing";
            artistText.Text = i.Artist;
            artistText.Visibility = i.Artist.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            artImg.Source = i.Art;
            artGlyph.Visibility = i.Art == null ? Visibility.Visible : Visibility.Collapsed;
            string cap = Caption(i.Title, i.Artist);
            artBtn.ToolTip = cap.Length > 0 ? cap : "Play or pause";
            A11y.Name(artBtn, cap.Length > 0 ? "Play or pause, " + cap : "Play or pause");
            prevBtn.IsEnabled = i.CanPrev;
            nextBtn.IsEnabled = i.CanNext;
            playBtn.IsEnabled = i.CanToggle;
            playGlyph.Text = i.Playing ? "" : "";
            playBtn.ToolTip = i.Playing ? "Pause" : "Play";
            // the panel mirrors on the right edge; words must still read left to right
            var al = row.FlowDirection == FlowDirection.RightToLeft ? TextAlignment.Right : TextAlignment.Left;
            titleText.FlowDirection = artistText.FlowDirection = FlowDirection.LeftToRight;
            titleText.TextAlignment = artistText.TextAlignment = al;
        }

        /* ---- the row ---- */
        static void Build()
        {
            if (row != null) return;
            artGlyph = Ui.Icon("", 18, "Ink2");
            artImg = new Image { Stretch = Stretch.UniformToFill, FlowDirection = FlowDirection.LeftToRight }; // WPF flips an Image under a mirrored (right-edge) panel
            RenderOptions.SetBitmapScalingMode(artImg, BitmapScalingMode.HighQuality);
            var art = new Grid();
            art.Children.Add(artGlyph);
            art.Children.Add(artImg);
            var tile = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = art,
                Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1) };
            artBtn = new Button { Style = Ui.Style("Tile"), Content = tile, ToolTip = "Play or pause" };
            artBtn.Click += (s, e) => Send(0xB3, l => l.Toggle());

            titleText = Ui.Text("", 13.5, "Ink", FontWeights.SemiBold);
            artistText = Ui.Text("", 12, "Ink2");
            label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) };
            label.Children.Add(titleText);
            label.Children.Add(artistText);

            playGlyph = Ui.Icon("", 14, "Ink");
            prevBtn = Mini("", "Previous track", () => Send(0xB1, l => l.Skip(false)));
            playBtn = new Button { Style = Ui.Style("IconButton"), Content = playGlyph, Width = 32, Height = 32, ToolTip = "Play" };
            playBtn.Click += (s, e) => Send(0xB3, l => l.Toggle());
            nextBtn = Mini("", "Next track", () => Send(0xB0, l => l.Skip(true)));
            buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight };
            buttons.Children.Add(prevBtn); buttons.Children.Add(playBtn); buttons.Children.Add(nextBtn);
            // Icon-only buttons: their spoken name follows the tooltip, which already tracks Play and Pause.
            A11y.NameFromTip(prevBtn); A11y.NameFromTip(playBtn); A11y.NameFromTip(nextBtn);
            A11y.Name(artBtn, "Play or pause");

            row = new Grid { Height = 48, Margin = new Thickness(10, 0, 10, 0), Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(artBtn, 0); Grid.SetColumn(label, 1); Grid.SetColumn(buttons, 2);
            row.Children.Add(artBtn); row.Children.Add(label); row.Children.Add(buttons);
            var slot = SlateApp.Sidebar.MediaSlot;
            slot.Children.Clear();
            slot.Children.Add(row);
        }

        static Button Mini(string glyph, string tip, Action click)
        {
            var b = new Button { Style = Ui.Style("IconButton"), Content = Ui.Icon(glyph, 13, "Ink"), Width = 32, Height = 32, ToolTip = tip };
            b.Click += (s, e) => click();
            return b;
        }

        // Through the session when there is one, otherwise as the media key every keyboard has.
        static void Send(byte vk, Action<Link> viaSession)
        {
            var l = link;
            if (l != null && !fallback) { Task.Run(() => { try { viaSession(l); } catch (Exception ex) { Log.Write("media control: " + ex.Message); } }); return; }
            try { keybd_event(vk, 0, 0, UIntPtr.Zero); keybd_event(vk, 0, 2, UIntPtr.Zero); }
            catch (Exception ex) { Log.Write("media key: " + ex.Message); }
        }

        /* ---- everything that touches a WinRT type lives here, so a machine without them only fails inside Connect ---- */
        sealed class Link : IDisposable
        {
            // Windows.Media.winmd and Windows.Storage.winmd; always global:: to stay clear of System.Windows.
            global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager mgr;
            global::Windows.Media.Control.GlobalSystemMediaTransportControlsSession cur;
            Action changed;
            bool dead;
            readonly object gate = new object();

            // AsTask, GetAwaiter and await do not compile against the System32 winmds, so every operation goes through this.
            static Task<T> Run<T>(global::Windows.Foundation.IAsyncOperation<T> op)
            {
                var tcs = new TaskCompletionSource<T>();
                global::Windows.Foundation.AsyncOperationCompletedHandler<T> done = (o, status) =>
                {
                    try
                    {
                        if (status == global::Windows.Foundation.AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                        else if (status == global::Windows.Foundation.AsyncStatus.Canceled) tcs.TrySetCanceled();
                        else tcs.TrySetException(new InvalidOperationException("WinRT operation failed (" + status + ")"));
                    }
                    catch (Exception ex) { tcs.TrySetException(ex); }
                };
                op.Completed = done;
                // it may have finished before the handler was set; the TrySet calls make a second call harmless
                if (op.Status != global::Windows.Foundation.AsyncStatus.Started) done(op, op.Status);
                return tcs.Task;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static Task<Link> Connect(Action changed)
            {
                var l = new Link { changed = changed };
                return Run(global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync()).ContinueWith(t =>
                {
                    var m = t.Result;
                    lock (l.gate)
                    {
                        if (l.dead) return l;
                        l.mgr = m;
                        m.CurrentSessionChanged += l.OnCurrent;
                        l.Attach();
                    }
                    return l;
                });
            }

            void OnCurrent(global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager m, global::Windows.Media.Control.CurrentSessionChangedEventArgs a)
            {
                lock (gate) { if (dead) return; Attach(); }
                changed();
            }
            void OnProps(global::Windows.Media.Control.GlobalSystemMediaTransportControlsSession s, global::Windows.Media.Control.MediaPropertiesChangedEventArgs a) { if (!dead) changed(); }
            void OnPlayback(global::Windows.Media.Control.GlobalSystemMediaTransportControlsSession s, global::Windows.Media.Control.PlaybackInfoChangedEventArgs a) { if (!dead) changed(); }

            // Follow the current session's own events (call with the gate held).
            void Attach()
            {
                Detach();
                cur = mgr.GetCurrentSession();
                if (cur == null) return;
                cur.MediaPropertiesChanged += OnProps;
                cur.PlaybackInfoChanged += OnPlayback;
            }

            void Detach()
            {
                if (cur == null) return;
                try { cur.MediaPropertiesChanged -= OnProps; cur.PlaybackInfoChanged -= OnPlayback; } catch (Exception ex) { Log.Write("media detach: " + ex.Message); }
                cur = null;
            }

            global::Windows.Media.Control.GlobalSystemMediaTransportControlsSession Session { get { lock (gate) return dead ? null : cur; } }

            public Info Read()
            {
                var s = Session;
                var i = new Info();
                if (s == null) return i;
                var pb = s.GetPlaybackInfo();
                if (pb != null)
                {
                    i.Playing = pb.PlaybackStatus == global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    var c = pb.Controls;
                    if (c != null) { i.CanPrev = c.IsPreviousEnabled; i.CanNext = c.IsNextEnabled; i.CanToggle = c.IsPlayPauseToggleEnabled || c.IsPlayEnabled || c.IsPauseEnabled; }
                }
                var props = Within(Run(s.TryGetMediaPropertiesAsync()), 5000); // called on a pool thread, never the UI thread
                if (props != null)
                {
                    i.Title = (props.Title ?? "").Trim();
                    i.Artist = (props.Artist ?? "").Trim();
                    try { i.Art = Thumbnail(props.Thumbnail); } catch (Exception ex) { Log.Write("media art: " + ex.Message); }
                }
                i.Has = true;
                return i;
            }

            // The cover as a frozen 88 px bitmap. An IRandomAccessStream cannot become a System.IO stream without the
            // extension methods, so it is read with a DataReader into memory.
            static ImageSource Thumbnail(global::Windows.Storage.Streams.IRandomAccessStreamReference r)
            {
                if (r == null) return null;
                var open = Run(r.OpenReadAsync());
                if (!open.Wait(3000))
                {
                    open.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) ((IDisposable)t.Result).Dispose(); }); // a late stream is let go
                    throw new TimeoutException("the cover did not arrive");
                }
                var stream = open.Result;
                try
                {
                    ulong size = stream.Size;
                    if (size == 0 || size > 8 * 1024 * 1024) return null;
                    var reader = new global::Windows.Storage.Streams.DataReader(stream);
                    try
                    {
                        uint got = Within(Run(reader.LoadAsync((uint)size)), 3000);
                        var bytes = new byte[got];
                        reader.ReadBytes(bytes);
                        return Decode(bytes);
                    }
                    finally { ((IDisposable)reader).Dispose(); }
                }
                finally { ((IDisposable)stream).Dispose(); }
            }

            /* Every wait in a read is bounded. A player whose session never answers would otherwise keep the read going for
               good: Refresh allows one read at a time, so the media row would stay frozen on old content and a pool thread
               would be lost. A timeout fails the read; its continuation still runs, and the next change reads again. */
            public static T Within<T>(Task<T> t, int ms)
            {
                if (!t.Wait(ms)) throw new TimeoutException("the media session did not answer within " + ms + " ms");
                return t.Result;
            }

            public void Toggle() { var s = Session; if (s != null) Run(s.TryTogglePlayPauseAsync()).Wait(5000); }
            public void Skip(bool next)
            {
                var s = Session;
                if (s != null) Run(next ? s.TrySkipNextAsync() : s.TrySkipPreviousAsync()).Wait(5000);
            }

            public void Dispose()
            {
                lock (gate)
                {
                    dead = true;
                    Detach();
                    if (mgr != null) { try { mgr.CurrentSessionChanged -= OnCurrent; } catch (Exception ex) { Log.Write("media detach: " + ex.Message); } mgr = null; }
                }
            }
        }

        static ImageSource Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            using (var ms = new System.IO.MemoryStream(bytes))
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = 88;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
        }

        public static void SelfTest(Action<bool, string> check, string root)
        {
            check(Caption("", "x") == "x" && Caption("t", "") == "t" && Caption("  Song ", " Band ") == "Song, Band" && Caption(null, null) == "", "media caption joins title and artist, either may be empty");
            check(Caption(new string('a', 100), "b").Length == 80 && Caption("x", new string('b', 200)).Length <= 80, "media caption is cut at 80 characters");
            bool timedOut = false;
            try { Link.Within(new TaskCompletionSource<int>().Task, 50); } catch (TimeoutException) { timedOut = true; }
            check(timedOut && Link.Within(Task.FromResult(7), 50) == 7, "media read: a session that never answers times out instead of holding the read for good");
            Evaluate();
            check(!running && link == null, "media does nothing in test mode");
        }
    }
}

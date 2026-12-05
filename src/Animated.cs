// Slate animated group icons: a group can show a small glass icon (star, bolt, cube, grid) on its tile, and the icon
// plays a short loop while the pointer is on the group. Each icon is one PNG sheet of frames built into Slate.exe
// (assets\icons\<name>.png, made from a generated clip by tools\icon-sheets). Nothing is decoded until an icon is first
// shown, and nothing runs while no icon is playing.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Slate
{
    public static class GroupIcons
    {
        // The layout of every sheet: frames in reading order, Cols to a row.
        public const int Frames = 60, Cols = 10, Rows = 6, Cell = 96, Fps = 15;

        public static readonly string[] BuiltIn = { "star", "bolt", "cube", "grid" };
        static readonly string[] builtInLabels = { "Star", "Bolt", "Cube", "Grid" };
        // Built-in icons first, then the user's packs. IconPacks.Reload swaps these whole, so a reader never sees half a list.
        static volatile string[] names = BuiltIn, labels = builtInLabels;
        public static string[] Names { get { return names; } }
        public static string[] Labels { get { return labels; } }

        // Called by IconPacks.Reload with the packs found: built-ins stay first, and cached pack sheets (and cached misses) are dropped.
        public static void SetPacks(IList<string> packNames, IList<string> packLabels)
        {
            names = BuiltIn.Concat(packNames).ToArray();
            labels = builtInLabels.Concat(packLabels).ToArray();
            foreach (var k in sheets.Keys.Where(k => Array.IndexOf(BuiltIn, k) < 0).ToList()) sheets.Remove(k);
        }
        public const string None = "none"; // the group keeps its mosaic of app icons

        static readonly Dictionary<string, BitmapSource> sheets = new Dictionary<string, BitmapSource>();

        // The frame sheet for one icon, or null when this build does not carry it.
        public static BitmapSource Sheet(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            BitmapSource have;
            if (sheets.TryGetValue(name, out have)) return have;
            BitmapSource made = null;
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Slate.Icon." + name))
                {
                    if (s != null) made = Decode(s, name);
                    else
                    {
                        // not built in: a pack file, read into memory first so the file is never left locked
                        var file = IconPacks.PathOf(name);
                        if (file != null) using (var ms = new MemoryStream(File.ReadAllBytes(file))) made = Decode(ms, name);
                    }
                }
            }
            catch (Exception ex) { Log.Write("group icon " + name + " could not be read: " + ex.Message); }
            sheets[name] = made;
            return made;
        }

        static BitmapSource Decode(Stream s, string name)
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = s;
            bi.EndInit();
            bi.Freeze();
            // a sheet of the wrong size would show slices of neighbouring frames, so it is not used at all
            if (bi.PixelWidth == Cols * Cell && bi.PixelHeight == Rows * Cell) return bi;
            Log.Write("group icon " + name + " has the wrong size: " + bi.PixelWidth + "x" + bi.PixelHeight);
            return null;
        }

        // Which icon a group shows: the one chosen for it, or a guess from its name. null = none, show the mosaic.
        public static string For(Group g)
        {
            if (g == null) return null;
            var chosen = (g.Icon ?? "").Trim().ToLowerInvariant();
            if (chosen == None) return null;
            if (Array.IndexOf(Names, chosen) >= 0) return chosen;
            return Guess(g.Id, g.Name);
        }

        public static string Guess(string id, string name)
        {
            if (id == "apps") return "grid";
            var n = (name ?? "").ToLowerInvariant();
            if (n.Contains("fav") || n.Contains("star") || n.Contains("pinned")) return "star";
            if (n.Contains("product") || n.Contains("work") || n.Contains("office")) return "bolt";
            if (n.Contains("misc") || n.Contains("other") || n.Contains("stuff")) return "cube";
            return null;
        }

        // Where frame i sits in the sheet, as a fraction of the whole sheet.
        public static Rect FrameBox(int i)
        {
            i = ((i % Frames) + Frames) % Frames;
            return new Rect((i % Cols) / (double)Cols, (i / Cols) / (double)Rows, 1.0 / Cols, 1.0 / Rows);
        }
    }

    // One icon on screen. It rests on the first frame; Play runs the loop, Rest lets the loop finish and stops there.
    public class AnimatedIcon : System.Windows.Controls.Border
    {
        readonly ImageBrush brush;
        readonly DispatcherTimer timer;
        int frame;
        bool wanted;
        readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch(); // not the wall clock, which can be set back
        double startedAt; // milliseconds on that clock at which the current loop began

        public string IconName { get; private set; }

        public AnimatedIcon(string name, double size)
        {
            IconName = name;
            Width = size; Height = size;
            IsHitTestVisible = false;
            SnapsToDevicePixels = false;
            brush = new ImageBrush(GroupIcons.Sheet(name)) { ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Viewbox = GroupIcons.FrameBox(0), Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            Background = brush;
            timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(1000.0 / GroupIcons.Fps) };
            timer.Tick += (s, e) => Step();
        }

        public bool Playing { get { return timer.IsEnabled; } }

        public void Play()
        {
            // Windows' own "animation effects" switch turns these off as well: the icon then stays a still
            if (!SystemParameters.ClientAreaAnimation) return;
            wanted = true;
            if (timer.IsEnabled) return;
            clock.Start();
            startedAt = clock.Elapsed.TotalMilliseconds - frame * 1000.0 / GroupIcons.Fps;
            timer.Start();
        }

        // Stop asking for it: the loop runs on to its end, so the icon never snaps back mid-movement.
        public void Rest() { wanted = false; }

        void Step()
        {
            // Off screen (the panel closed, or this icon was replaced): stop. This is checked here and not on the
            // "unloaded" event because the panel rebuilds its rows often and moves a playing icon into the new row.
            if (!IsVisible) { Halt(); return; }
            // by the clock, not by counting ticks, so a busy moment drops frames instead of slowing the loop down
            int at = (int)((clock.Elapsed.TotalMilliseconds - startedAt) * GroupIcons.Fps / 1000.0);
            bool wrapped = at >= GroupIcons.Frames;
            if (wrapped && !wanted) { Halt(); return; }
            if (wrapped) { startedAt += GroupIcons.Frames * 1000.0 / GroupIcons.Fps * (at / GroupIcons.Frames); at %= GroupIcons.Frames; }
            if (at == frame) return;
            frame = at;
            brush.Viewbox = GroupIcons.FrameBox(frame);
        }

        void Halt()
        {
            timer.Stop();
            clock.Reset();
            wanted = false;
            if (frame != 0) { frame = 0; brush.Viewbox = GroupIcons.FrameBox(0); }
        }
    }
}

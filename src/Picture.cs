// The round pictures of people: your own, cut out of a photo or a GIF, and the ones friends have.
// What friends send is never opened as a picture file. The small picture is 96 by 96 plain pixels, for every version of
// PartySoundboard. The large one is 192 by 192, also plain pixels, or if it moves, the numbers of colours in a list, packed
// with Deflate like in a zip: it has to unpack to exactly as many as it says, or it is thrown away.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PartySoundboard
{
    public static class Picture
    {
        public const int Side = 96, Size = Side * Side * 3; // blue, green and red, row by row from the top
        public const string Ext = "pic", LargeExt = "big";  // in a SoundRef; no sound can be called that
        const int MaxFile = 100 * 1024 * 1024, MaxPixels = 40 * 1000 * 1000;

        /// A friend's picture as something to fetch.
        public static SoundRef Ref(string hash) { return new SoundRef { Hash = hash, Ext = Ext, Size = Size, Title = "picture" }; }

        /// The larger one of the same friend.
        public static SoundRef LargeRef(string hash, int size) { return new SoundRef { Hash = hash, Ext = LargeExt, Size = size, Title = "picture" }; }

        /// Whether that is a picture and not a sound.
        public static bool Is(SoundRef s) { return s.Ext == Ext || s.Ext == LargeExt; }

        /// Whether it is announced as one that moves: those have another size.
        public static bool Moves(SoundRef s) { return s.Ext == LargeExt && s.Size != LargePicture.StillSize; }

        /// Whether a file that arrived really is the kind of picture it was announced as.
        public static bool Good(SoundRef s, byte[] data) { return s.Ext == Ext ? data.Length == Size : LargePicture.Read(data) != null; }

        /// How the large one is announced: its hash and its size. "" for none.
        public static string PackLarge(SoundRef s) { return s == null ? "" : s.Hash + "." + s.Size; }

        /// Null if it isn't one.
        public static SoundRef ParseLarge(string s)
        {
            string[] p = (s ?? "").Split('.');
            int size;
            return p.Length == 2 && SoundRef.IsHash(p[0]) && int.TryParse(p[1], out size) && size > 0 && size <= LargePicture.MaxSize ? LargeRef(p[0], size) : null;
        }

        public static Bitmap ToBitmap(byte[] b)
        {
            if (b == null || b.Length != Size) throw new ArgumentException("not a picture");
            return ToBitmap(b, 0, Side);
        }

        /// Plain pixels from `at` on, as a picture with that many on each side.
        public static Bitmap ToBitmap(byte[] b, int at, int side)
        {
            var pic = new Bitmap(side, side, PixelFormat.Format24bppRgb);
            var d = pic.LockBits(new Rectangle(0, 0, side, side), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try { for (int y = 0; y < side; y++) Marshal.Copy(b, at + y * side * 3, new IntPtr(d.Scan0.ToInt64() + y * d.Stride), side * 3); }
            finally { pic.UnlockBits(d); }
            return pic;
        }

        public static byte[] ToBytes(Bitmap pic, int side = Side)
        {
            var b = new byte[side * side * 3];
            var d = pic.LockBits(new Rectangle(0, 0, side, side), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try { for (int y = 0; y < side; y++) Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + y * d.Stride), b, y * side * 3, side * 3); }
            finally { pic.UnlockBits(d); }
            return b;
        }

        /// Nothing from outside the circle stays in it: the corners repeat the circle's edge, so it still looks right when it is drawn smaller.
        public static byte[] OnlyCircle(byte[] b, int side = Side)
        {
            double mid = (side - 1) / 2.0, edge = side / 2.0 - 1;
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    double dx = x - mid, dy = y - mid, far = Math.Sqrt(dx * dx + dy * dy);
                    if (far <= side / 2.0) continue;
                    int source = (int)Math.Round(mid + dy * edge / far) * side + (int)Math.Round(mid + dx * edge / far);
                    Array.Copy(b, source * 3, b, (y * side + x) * 3, 3);
                }
            return b;
        }

        /// The circle in a part of a picture, as plain pixels.
        public static byte[] Cut(Image source, RectangleF part, int side)
        {
            using (var b = Draw(source, part, side, side)) return OnlyCircle(ToBytes(b, side), side);
        }

        /// Part of a picture, drawn at another size.
        public static Bitmap Draw(Image source, RectangleF part, int w, int h)
        {
            var to = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(to))
            using (var a = new ImageAttributes())
            {
                g.Clear(Look.Box); // behind what is see-through
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                a.SetWrapMode(WrapMode.TileFlipXY); // or the edges get mixed with what is behind
                g.DrawImage(source, new[] { new PointF(0, 0), new PointF(w, 0), new PointF(0, h) }, part, GraphicsUnit.Pixel, a);
            }
            return to;
        }

        /// The person's own file, turned the right way up and no larger than needed. Null, and why, if it can't be used.
        public static Bitmap Open(string path, out string why) { byte[] gif; return Open(path, out why, out gif); }

        /// `gif`: the whole file, if it is one that moves. The picture is its beginning then.
        public static Bitmap Open(string path, out string why, out byte[] gif)
        {
            why = null;
            gif = null;
            try
            {
                if (new FileInfo(path).Length > MaxFile) { why = "That file is too large: up to 100 MB works."; return null; }
                byte[] file = File.ReadAllBytes(path);
                using (var m = new MemoryStream(file)) // the file itself stays free
                using (var full = Image.FromStream(m, false, false))      // only its first lines so far
                {
                    if (full is Metafile) throw new ArgumentException(); // a list of drawing commands, not a photo
                    if ((long)full.Width * full.Height > MaxPixels) { why = "That picture is too large: up to 40 megapixels work."; return null; }
                    double s = Math.Min(1, Math.Min(640.0 / Math.Min(full.Width, full.Height), 4096.0 / Math.Max(full.Width, full.Height)));
                    var pic = Draw(full, new RectangleF(0, 0, full.Width, full.Height), Math.Max(1, (int)Math.Round(full.Width * s)), Math.Max(1, (int)Math.Round(full.Height * s)));
                    pic.RotateFlip(Turn(full));
                    if (LargePicture.Moves(full)) gif = file;
                    return pic;
                }
            }
            catch (UnauthorizedAccessException) { why = "That file can't be opened."; }
            catch (IOException) { why = "That file can't be opened."; }
            catch (Exception) { why = "That isn't a picture that can be read."; } // (GDI+ even says "out of memory" for that)
            return null;
        }

        /// How a phone was held is only a note in the photo.
        static RotateFlipType Turn(Image i)
        {
            const int id = 0x112;
            if (!i.PropertyIdList.Contains(id)) return RotateFlipType.RotateNoneFlipNone;
            byte[] v = i.GetPropertyItem(id).Value;
            switch (v == null || v.Length < 2 ? 1 : BitConverter.ToUInt16(v, 0))
            {
                case 2: return RotateFlipType.RotateNoneFlipX;
                case 3: return RotateFlipType.Rotate180FlipNone;
                case 4: return RotateFlipType.Rotate180FlipX;
                case 5: return RotateFlipType.Rotate90FlipX;
                case 6: return RotateFlipType.Rotate90FlipNone;
                case 7: return RotateFlipType.Rotate270FlipX;
                case 8: return RotateFlipType.Rotate270FlipNone;
                default: return RotateFlipType.RotateNoneFlipNone;
            }
        }
    }

    /// The large picture of somebody: one frame, or several that follow each other.
    ///
    /// As a file: "PB", 1, how many frames. One frame: its pixels. More: for each frame how long it shows, in hundredths
    /// of a second; 255 colours of three bytes; and packed, for each pixel of each frame the number of its colour, or 255
    /// where nothing has changed since the frame before.
    public class LargePicture
    {
        public const int Side = 192, MaxFrames = 255, MaxSize = 10 * 1024 * 1024; // (all frames fit into that)
        const int Head = 4, Pixels = Side * Side, Colours = 255, Same = 255;
        public const int StillSize = Head + Pixels * 3;
        public const double MaxTime = 20; // seconds
        byte[] file;              // one frame: the pixels are in there; more: only what comes before them
        byte[][] frames;          // more: the numbers of the colours; which ones begins at `list` in the file
        int list;
        int[] ends;               // the thousandth of a second at which each frame ends

        LargePicture() { }

        public int Frames { get { return frames == null ? 1 : frames.Length; } }

        /// Null if it isn't exactly such a file.
        public static LargePicture Read(byte[] b)
        {
            if (b == null || b.Length < Head || b.Length > MaxSize || b[0] != 'P' || b[1] != 'B' || b[2] != 1) return null;
            int n = b[3];
            if (n == 1) return b.Length == StillSize ? new LargePicture { file = b } : null;
            int from = Head + n + Colours * 3;
            if (n == 0 || n > MaxFrames || b.Length <= from) return null;
            var p = new LargePicture { file = b, list = Head + n, frames = new byte[n][], ends = new int[n] };
            for (int i = 0; i < n; i++)
            {
                if (b[Head + i] < 2) return null; // faster than any screen should have to
                p.ends[i] = (i == 0 ? 0 : p.ends[i - 1]) + b[Head + i] * 10;
            }
            try
            {
                using (var z = new DeflateStream(new MemoryStream(b, from, b.Length - from), CompressionMode.Decompress))
                {
                    byte[] before = null;
                    for (int i = 0; i < n; i++)
                    {
                        var f = new byte[Pixels];
                        for (int got = 0, k; got < Pixels; got += k) if ((k = z.Read(f, got, Pixels - got)) <= 0) return null;
                        for (int k = 0; k < Pixels; k++)
                            if (f[k] == Same)
                            {
                                if (before == null) return null;
                                f[k] = before[k];
                            }
                        p.frames[i] = before = f;
                    }
                    if (z.ReadByte() >= 0) return null; // more than it says
                }
                Array.Resize(ref p.file, from); // the rest is unpacked now
            }
            catch (Exception) { return null; } // not packed like that
            return p;
        }

        /// Which frame shows at that time, in thousandths of a second. It starts again after the last one.
        public int At(long time)
        {
            if (frames == null) return 0;
            long t = time % ends[ends.Length - 1];
            for (int i = 0; ; i++) if (t < ends[i]) return i;
        }

        public Bitmap ToBitmap(int frame)
        {
            if (frames == null) return Picture.ToBitmap(file, Head, Side);
            var b = new byte[Pixels * 3];
            byte[] f = frames[frame];
            for (int i = 0; i < Pixels; i++)
            {
                int c = list + f[i] * 3;
                b[i * 3] = file[c];
                b[i * 3 + 1] = file[c + 1];
                b[i * 3 + 2] = file[c + 2];
            }
            return Picture.ToBitmap(b, 0, Side);
        }

        // ---- making one

        /// One that stands still, from a part of a photo.
        public static byte[] Still(Image photo, RectangleF part)
        {
            var b = new byte[Head + Pixels * 3];
            b[0] = (byte)'P'; b[1] = (byte)'B'; b[2] = 1; b[3] = 1;
            Picture.Cut(photo, part, Side).CopyTo(b, Head);
            return b;
        }

        /// Whether that is a GIF with more than one frame.
        public static bool Moves(Image i)
        {
            return i.RawFormat.Guid == ImageFormat.Gif.Guid && i.GetFrameCount(FrameDimension.Time) > 1;
        }

        /// The person's own GIF, from one time to another in seconds. `part` is meant for its beginning when that is `wide`
        /// pixels wide.
        public static byte[] FromGif(byte[] gif, RectangleF part, int wide, double from = 0, double to = MaxTime)
        {
            using (var m = new MemoryStream(gif))
            using (var all = Image.FromStream(m, false, false))
            {
                float k = all.Width / (float)wide;
                part = new RectangleF(part.X * k, part.Y * k, part.Width * k, part.Height * k);
                int[] times = Times(all);
                // which frames show in that time, and for how much of it
                int a = (int)Math.Round(from * 100), b = (int)Math.Round(to * 100), first = 0, count = 0;
                for (int i = 0, sum = 0; i < times.Length && sum < b; i++)
                {
                    int start = sum;
                    sum += times[i];
                    if (sum <= a) { first = i + 1; continue; }
                    times[i] = Math.Min(sum, b) - Math.Max(start, a);
                    count++;
                }
                if (count == 0) { first = times.Length - 1; count = 1; }
                // too many frames: only each second, or third, and so on, shown for longer
                int step = (count + MaxFrames - 1) / MaxFrames;
                var frames = new List<byte[]>();
                var shown = new List<int>();
                for (int i = 0; i < count; i += step)
                {
                    all.SelectActiveFrame(FrameDimension.Time, first + i);
                    frames.Add(Picture.Cut(all, part, Side));
                    shown.Add(times.Skip(first + i).Take(Math.Min(step, count - i)).Sum());
                }
                return Pack(frames, shown);
            }
        }

        /// How long each frame shows, in hundredths of a second. Like in browsers, none and one mean ten.
        internal static int[] Times(Image gif)
        {
            byte[] v = null;
            try { v = gif.GetPropertyItem(0x5100).Value; } catch (ArgumentException) { }
            return Enumerable.Range(0, gif.GetFrameCount(FrameDimension.Time)).Select(i =>
            {
                int t = v == null || v.Length < i * 4 + 4 ? 0 : BitConverter.ToInt32(v, i * 4);
                return t < 2 ? 10 : Math.Min(t, 255);
            }).ToArray();
        }

        /// Plain pixels of each frame become a file. If that is too large, each second frame is left out until it isn't.
        /// `noise`: a pixel that is off by no more than that keeps the colour it had in the frame before, which packs better.
        public static byte[] Pack(List<byte[]> frames, List<int> times, int noise = 0)
        {
            while (true)
            {
                byte[] b = PackAll(frames, times, noise);
                if (b.Length <= MaxSize) return b;
                var t = times;
                times = Enumerable.Range(0, (t.Count + 1) / 2).Select(i => t[2 * i] + (2 * i + 1 < t.Count ? t[2 * i + 1] : 0)).ToList();
                frames = frames.Where((f, i) => i % 2 == 0).ToList();
            }
        }

        static bool Near(byte[] f, int i, byte[] colours, int c, int noise)
        {
            return Math.Abs(f[i] - colours[c]) <= noise && Math.Abs(f[i + 1] - colours[c + 1]) <= noise && Math.Abs(f[i + 2] - colours[c + 2]) <= noise;
        }

        static byte[] PackAll(List<byte[]> frames, List<int> times, int noise)
        {
            if (frames.Count == 1) return new byte[] { (byte)'P', (byte)'B', 1, 1 }.Concat(frames[0]).ToArray();
            var number = new byte[32768];
            byte[] colours = Choose(frames, number);
            using (var m = new MemoryStream())
            {
                m.Write(new byte[] { (byte)'P', (byte)'B', 1, (byte)frames.Count }, 0, Head);
                foreach (int t in times) m.WriteByte((byte)Math.Max(2, Math.Min(255, t)));
                m.Write(colours, 0, colours.Length);
                using (var z = new DeflateStream(m, CompressionMode.Compress, true))
                {
                    byte[] before = null;
                    foreach (var f in frames)
                    {
                        byte[] now = new byte[Pixels], what = new byte[Pixels];
                        for (int i = 0; i < Pixels; i++)
                        {
                            now[i] = noise > 0 && before != null && Near(f, i * 3, colours, before[i] * 3, noise) ? before[i] : number[Bin(f, i * 3)];
                            what[i] = before != null && before[i] == now[i] ? (byte)Same : now[i];
                        }
                        z.Write(what, 0, Pixels);
                        before = now;
                    }
                }
                return m.ToArray();
            }
        }

        /// Colours that are nearly the same go together: 32 steps for each of blue, green and red.
        static int Bin(byte[] b, int i) { return b[i] >> 3 | (b[i + 1] >> 3) << 5 | (b[i + 2] >> 3) << 10; }

        /// Some of those bins, which get one colour together.
        class Box
        {
            public int From, Count, Channel; // which bins in the list, and which of blue, green and red differs most in them
            public double Worth;             // how much is gained by splitting it
        }

        /// The 255 colours that fit all frames together best: the bins are split again and again where they differ most and
        /// many pixels are ("median cut"). `number` gets each bin's colour.
        static byte[] Choose(List<byte[]> frames, byte[] number)
        {
            var count = new long[32768];
            var sum = new long[32768 * 3];
            foreach (var f in frames)
                for (int i = 0; i < Pixels * 3; i += 3)
                {
                    int k = Bin(f, i);
                    count[k]++;
                    for (int c = 0; c < 3; c++) sum[k * 3 + c] += f[i + c];
                }
            int[] bins = Enumerable.Range(0, count.Length).Where(k => count[k] > 0).ToArray();
            var boxes = new List<Box> { Measure(new Box { Count = bins.Length }, bins, count) };
            while (boxes.Count < Colours)
            {
                var b = boxes[0];
                foreach (var x in boxes) if (x.Worth > b.Worth) b = x;
                if (b.Worth <= 0) break; // every bin has its own
                int shift = b.Channel * 5;
                Array.Sort(bins, b.From, b.Count, Comparer<int>.Create((x, y) => { int d = (x >> shift & 31) - (y >> shift & 31); return d != 0 ? d : x - y; }));
                long half = 0, so = 0;
                for (int i = 0; i < b.Count; i++) half += count[bins[b.From + i]];
                int cut = 0;
                while (cut < b.Count - 1 && (so += count[bins[b.From + cut]]) * 2 <= half) cut++;
                cut = Math.Max(1, cut);
                boxes.Add(Measure(new Box { From = b.From + cut, Count = b.Count - cut }, bins, count));
                b.Count = cut;
                Measure(b, bins, count);
            }
            var colours = new byte[Colours * 3];
            for (int n = 0; n < boxes.Count; n++)
            {
                long all = 0;
                var mix = new long[3];
                for (int i = 0; i < boxes[n].Count; i++)
                {
                    int k = bins[boxes[n].From + i];
                    number[k] = (byte)n;
                    all += count[k];
                    for (int c = 0; c < 3; c++) mix[c] += sum[k * 3 + c];
                }
                for (int c = 0; c < 3; c++) colours[n * 3 + c] = (byte)(mix[c] / all);
            }
            return colours;
        }

        static Box Measure(Box b, int[] bins, long[] count)
        {
            int[] low = { 31, 31, 31 }, high = { 0, 0, 0 };
            long all = 0;
            for (int i = 0; i < b.Count; i++)
            {
                int k = bins[b.From + i];
                all += count[k];
                for (int c = 0; c < 3; c++) { int v = k >> c * 5 & 31; low[c] = Math.Min(low[c], v); high[c] = Math.Max(high[c], v); }
            }
            b.Channel = 0;
            for (int c = 1; c < 3; c++) if (high[c] - low[c] > high[b.Channel] - low[b.Channel]) b.Channel = c;
            b.Worth = (high[b.Channel] - low[b.Channel]) * Math.Sqrt(all); // the root: small things, like eyes, keep their colour too
            return b;
        }
    }

    /// A picture that is ready to be drawn, at each size it was needed in.
    public class Portrait : IDisposable
    {
        const int Keep = 96; // up to that many pixels of the screen, what was drawn is kept
        readonly Bitmap small;
        readonly LargePicture large;
        readonly Dictionary<int, Bitmap> sizes = new Dictionary<int, Bitmap>();
        static readonly System.Diagnostics.Stopwatch since = System.Diagnostics.Stopwatch.StartNew();
        /// Windows asks for less motion: every picture stays at its beginning.
        public static bool Calm;
        public bool Large { get { return large != null; } }
        /// The time all pictures that move go by, in thousandths of a second.
        public static Func<long> Clock = () => since.ElapsedMilliseconds;

        public Portrait(byte[] data) { small = Picture.ToBitmap(data); }
        public Portrait(LargePicture picture) { large = picture; }

        int FrameAt(long time) { return large == null || Calm ? 0 : large.At(time); }

        /// Whether it has to be drawn again.
        public bool Moved(long then, long now) { return FrameAt(then) != FrameAt(now); }

        Bitmap Draw(int size, int frame)
        {
            if (small != null) return Picture.Draw(small, new RectangleF(0, 0, Picture.Side, Picture.Side), size, size);
            using (var b = large.ToBitmap(frame)) return Picture.Draw(b, new RectangleF(0, 0, LargePicture.Side, LargePicture.Side), size, size);
        }

        /// Round, with a thin line around it, so a dark picture doesn't get lost on the black.
        public void Paint(Graphics g, RectangleF r)
        {
            int size = Math.Max(1, (int)Math.Round(r.Width * Look.Scale)), frame = FrameAt(Clock()), key = size * 256 + frame; // in pixels of the screen
            Bitmap pic;
            if (!sizes.TryGetValue(key, out pic))
            {
                pic = Draw(size, frame);
                if (size <= Keep) sizes[key] = pic;
            }
            try
            {
                using (var b = new TextureBrush(pic, WrapMode.TileFlipXY))
                {
                    b.TranslateTransform(r.X, r.Y);
                    b.ScaleTransform(r.Width / size, r.Height / size);
                    g.FillEllipse(b, r);
                }
            }
            finally { if (size > Keep) pic.Dispose(); }
            using (var p = new Pen(Look.Stroke, 1)) g.DrawEllipse(p, r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1);
        }

        public void Dispose()
        {
            foreach (var b in sizes.Values) b.Dispose();
            sizes.Clear();
            if (small != null) small.Dispose();
        }
    }

    /// Where the pictures are kept: your own next to the settings, friends' in the folder "pictures".
    public class Album
    {
        const int Most = 64, MostLarge = 32; // (a room holds 32 friends)
        readonly string own, ownLarge, folder;
        readonly Dictionary<string, Portrait> ready = new Dictionary<string, Portrait>();
        readonly List<string> order = new List<string>(); // of these: the one that wasn't needed for longest is first
        readonly HashSet<string> absent = new HashSet<string>(); // looked for already

        /// Your own picture; null, and "" as its hash, without one.
        public Portrait Mine { get; private set; }
        public string MyHash { get; private set; }
        volatile byte[] mine, mineLarge;
        public byte[] MyBytes { get { return mine; } }
        /// The larger one; null without one. Pictures from before v2.7 don't have it.
        public SoundRef MyLarge { get; private set; }
        public byte[] MyLargeBytes { get { return mineLarge; } }

        public Album(string where)
        {
            MyHash = "";
            own = Path.Combine(where, "picture.bin");
            ownLarge = Path.Combine(where, "picture-large.bin");
            folder = Path.Combine(where, "pictures");
            byte[] large = null;
            try { if (File.Exists(ownLarge)) large = File.ReadAllBytes(ownLarge); } catch (Exception) { } // then only the small one
            try { if (File.Exists(own)) Take(File.ReadAllBytes(own), large); } catch (Exception) { } // then there is none
        }

        void Take(byte[] b, byte[] large)
        {
            if (b != null && b.Length != Picture.Size) throw new ArgumentException("not a picture");
            var big = b == null ? null : LargePicture.Read(large);
            var now = b == null ? null : big != null ? new Portrait(big) : new Portrait(b);
            if (Mine != null) Mine.Dispose();
            Mine = now;
            mine = b;
            MyHash = b == null ? "" : SoundFormat.Hash(b);
            mineLarge = big == null ? null : large;
            MyLarge = big == null ? null : Picture.LargeRef(SoundFormat.Hash(large), large.Length);
        }

        /// Another picture for yourself, small and large, or none. False if it couldn't be saved.
        public bool SetMine(byte[] b, byte[] large = null)
        {
            Take(b, large);
            try
            {
                File.Delete(ownLarge); // first: never the large one of another picture
                if (b == null) File.Delete(own); else Write(own, b);
                if (mineLarge != null) Write(ownLarge, mineLarge);
                return true;
            }
            catch (Exception) { return false; }
        }

        internal static void Write(string path, byte[] b)
        {
            string part = path + ".part"; // never half a file
            File.WriteAllBytes(part, b);
            if (File.Exists(path)) File.Replace(part, path, null); else File.Move(part, path);
        }

        string At(string hash, bool large) { return Path.Combine(folder, hash + (large ? ".big" : ".bin")); }

        /// A friend's picture, if it is here.
        public Portrait Find(string hash)
        {
            Portrait p;
            if (!SoundRef.IsHash(hash) || absent.Contains(hash)) return null;
            if (ready.TryGetValue(hash, out p)) { if (order[order.Count - 1] != hash) { order.Remove(hash); order.Add(hash); } return p; }
            try
            {
                foreach (bool large in new[] { false, true })
                {
                    byte[] b = File.Exists(At(hash, large)) ? File.ReadAllBytes(At(hash, large)) : null;
                    if (b == null || SoundFormat.Hash(b) != hash) continue;
                    p = Ready(b, large);
                    if (p != null) return Keep(hash, p);
                }
            }
            catch (Exception) { }
            if (absent.Count > 1000) absent.Clear();
            absent.Add(hash);
            return null;
        }

        /// Null if it isn't one.
        static Portrait Ready(byte[] b, bool large)
        {
            if (!large) return b.Length == Picture.Size ? new Portrait(b) : null;
            var p = LargePicture.Read(b);
            return p == null ? null : new Portrait(p);
        }

        Portrait Keep(string hash, Portrait p)
        {
            // large ones take a few MB each
            while (ready.Count >= Most || (p.Large && ready.Values.Count(x => x.Large) >= MostLarge))
            {
                string old = ready.Count >= Most ? order[0] : order.First(x => ready[x].Large);
                ready[old].Dispose();
                ready.Remove(old);
                order.Remove(old);
            }
            absent.Remove(hash);
            order.Add(hash);
            return ready[hash] = p;
        }

        /// One that has just arrived. It shows even if it can't be saved.
        public void Add(string hash, byte[] b, bool large = false)
        {
            if (!SoundRef.IsHash(hash) || b == null || ready.ContainsKey(hash)) return;
            var p = Ready(b, large);
            if (p == null) return;
            Keep(hash, p);
            try
            {
                Directory.CreateDirectory(folder);
                Write(At(hash, large), b);
                foreach (var f in new DirectoryInfo(folder).GetFiles(large ? "*.big" : "*.bin").OrderByDescending(x => x.LastWriteTimeUtc).Skip(large ? MostLarge : Most)) f.Delete();
            }
            catch (Exception) { }
        }
    }

    /// Your picture in Settings, or the first letter of your name. A click changes it.
    public class FaceButton : Button
    {
        readonly Font letter = Look.Bold(13f);
        readonly ToolTip tip = new ToolTip();
        bool over;
        string who = "";
        Portrait face;

        public FaceButton(int x, int y, int size)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Location = new Point(x, y);
            Size = new Size(size, size);
            Cursor = Cursors.Hand;
            Set("", null);
        }

        public void Set(string name, Portrait picture)
        {
            who = name;
            face = picture;
            AccessibleName = picture == null ? "Choose a picture of yourself" : "Change your picture";
            tip.SetToolTip(this, picture == null ? "Choose a picture, GIF or video" : "Change or remove your picture");
            Invalidate();
        }

        /// Draws it again if it moves and shows something else by now.
        public void Step(long then, long now) { if (Visible && face != null && face.Moved(then, now)) Invalidate(); }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            var r = new RectangleF(3, 3, W - 6, H - 6);
            Look.Face(g, who, true, r, letter, face);
            if (over) using (var b = new SolidBrush(Color.FromArgb(40, Color.White))) g.FillEllipse(b, r);
            // a small plus says that it can be clicked
            if (face == null || over)
            {
                var dot = new RectangleF(W - 17, H - 17, 16, 16);
                using (var b = new SolidBrush(BackColor)) g.FillEllipse(b, RectangleF.Inflate(dot, 1, 1));
                using (var b = new SolidBrush(Look.Acc)) g.FillEllipse(b, dot);
                Look.Icon(g, "plus", Look.Ink, dot.X + 3, dot.Y + 3, 10);
            }
            if (Focused && ShowFocusCues) using (var p = new Pen(Look.Acc, 2)) g.DrawEllipse(p, 1, 1, W - 2, H - 2);
        }
    }

    /// The photo with a round window in it: what is inside becomes the picture. It is moved with the mouse or the arrow keys.
    public class CropView : Control
    {
        Bitmap photo;
        /// Another frame of the same GIF or video takes its place, and the one before is thrown away.
        public Bitmap Photo
        {
            get { return photo; }
            set
            {
                if (value == photo) return;
                photo.Dispose();
                photo = value;
                Playing = true;
                Invalidate();
            }
        }
        /// It is drawn many times a second.
        public bool Playing;
        double zoom = 1, cx, cy; // the middle of the round window, in the photo
        bool drag;
        Point last;
        public event Action Moved;
        /// The mouse wheel: 1 closer, -1 further away.
        public event Action<int> Wheel;

        public CropView(Bitmap photo, int x, int y, int size)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            this.photo = photo;
            Location = new Point(x, y);
            Size = new Size(size, size);
            Cursor = Cursors.SizeAll;
            AccessibleName = "Your photo";
            AccessibleDescription = "The arrow keys move it.";
            cx = photo.Width / 2.0;
            cy = photo.Height / 2.0;
        }

        /// How much of the photo is seen, as the side of a square.
        double Seen { get { return Math.Min(photo.Width, photo.Height) / zoom; } }
        public RectangleF Part { get { double s = Seen; return new RectangleF((float)(cx - s / 2), (float)(cy - s / 2), (float)s, (float)s); } }

        /// From 1, as much as fits, to 4.
        public double Zoom { get { return zoom; } set { zoom = Math.Max(1, Math.Min(4, value)); MoveBy(0, 0); } }

        /// Moves the photo by that many pixels of the screen, as far as it goes.
        public void MoveBy(double dx, double dy)
        {
            double s = Seen, k = s / Width;
            cx = Math.Max(s / 2, Math.Min(photo.Width - s / 2, cx - dx * k));
            cy = Math.Max(s / 2, Math.Min(photo.Height - s / 2, cy - dy * k));
            Invalidate();
            if (Moved != null) Moved();
        }

        public byte[] Cut() { return Picture.Cut(photo, Part, Picture.Side); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            drag = true;
            last = e.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!drag) return;
            MoveBy(e.X - last.X, e.Y - last.Y);
            last = e.Location;
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) drag = false; }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (Wheel != null) Wheel(Math.Sign(e.Delta)); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            // the round window goes where the arrow points
            int step = Look.Px(8);
            if (e.KeyCode == Keys.Left) MoveBy(step, 0);
            if (e.KeyCode == Keys.Right) MoveBy(-step, 0);
            if (e.KeyCode == Keys.Up) MoveBy(0, step);
            if (e.KeyCode == Keys.Down) MoveBy(0, -step);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            g.InterpolationMode = drag || Playing ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBilinear;
            g.DrawImage(photo, new RectangleF(0, 0, W, H), Part, GraphicsUnit.Pixel);
            var r = new RectangleF(1, 1, W - 2, H - 2);
            using (var around = new GraphicsPath())
            using (var dark = new SolidBrush(Color.FromArgb(170, Look.Card)))
            {
                around.AddRectangle(new RectangleF(-1, -1, W + 2, H + 2));
                around.AddEllipse(r); // a hole in it
                g.FillPath(dark, around);
            }
            using (var p = new Pen(Focused ? Look.Acc : Look.Head, 2)) g.DrawEllipse(p, r);
        }
    }

    /// Choosing the part of a photo: over the page Settings while it is open.
    public class Cropper : Panel
    {
        static readonly Font body = Look.Body(9.75f);
        readonly CropView view;
        readonly Slider zoom;
        readonly PartSlider when; // null for a photo, and for what is over in a moment
        readonly FilmFile film;   // null for a photo
        readonly Card card;
        readonly Rectangle room;  // where one sees how it will look in the room
        readonly RoundButton use;
        readonly string name;
        Player player;
        Portrait now;
        bool busy;
        volatile bool gone;
        /// The small picture, and the large one.
        public event Action<byte[], byte[]> Used;
        public event Action Cancelled;
        public CropView View { get { return view; } }
        public PartSlider When { get { return when; } }

        /// The photo is thrown away with it. `film`: the GIF or the video it is the beginning of.
        public Cropper(Bitmap photo, FilmFile film, string name, Rectangle where)
        {
            this.film = film;
            this.name = name;
            Bounds = where;
            BackColor = Look.Bg;
            AccessibleName = "Your picture";
            const int side = 360, x = 16 + side + 28, w = 300;
            card = new Card(16, 60, Width - 32, side + 32, "") { AccessibleName = "Your picture" };
            view = new CropView(photo, 16, 16, side) { TabIndex = 0 };
            card.Controls.Add(view);
            card.Controls.Add(Look.Text("Your picture", x - 2, 16, 13.5f, Look.Head, true));
            card.Controls.Add(Look.Para(film == null ? "Drag the photo, or use the arrow keys. Friends in your room get only what is in the circle."
                : film.Gif != null ? "Drag the GIF, or use the arrow keys. It moves for friends who are connected directly."
                : "Drag the video to place it. It plays without sound for friends who are connected directly.", x, 50, w, 40, 9.75f, Look.Dim));
            card.Controls.Add(Look.Text("Zoom", x - 1, 112, 9.75f, Look.Fg, true));
            zoom = new Slider { Location = new Point(x - 10, 134), Size = new Size(w + 20, 32), Accent = Look.Acc, Line = Look.Down, AccessibleName = "Zoom", TabIndex = 1 };
            zoom.Changed += () => view.Zoom = 1 + 3 * zoom.Value / 100.0;
            view.Wheel += n => zoom.Value += 5 * n;
            card.Controls.Add(zoom);
            int low = 186;
            if (film != null && film.Seconds >= 1)
            {
                card.Controls.Add(Look.Text("Part", x - 1, 182, 9.75f, Look.Fg, true));
                // a video begins with ten seconds: that is quicker for friends to get, and smoother than twenty
                when = new PartSlider(film.Seconds, film.Gif != null ? PartSlider.Most : 10) { Location = new Point(x - 14, 204), Size = new Size(w + 28, 32), AccessibleName = "Part", TabIndex = 2,
                    AccessibleDescription = "The arrow keys move it, with Shift its end and with Ctrl its beginning. At most 20 seconds." };
                var says = Look.Line(x + 48, 182, w - 48, 20, 9.75f, Look.Dim);
                says.Text = when.Says;
                when.Changed += () => { says.Text = when.Says; if (player != null) player.Play(when.From, when.To); };
                card.Controls.Add(says);
                card.Controls.Add(when);
                low = 250;
            }
            room = new Rectangle(x, low + 26, w, 48);
            card.Controls.Add(Look.Text("In the room", x - 1, low, 9.75f, Look.Fg, true));
            card.Paint += (s, e) =>
            {
                // as in the list of people, and larger
                var g = e.Graphics;
                Look.Fill(g, Look.Bg, room, Look.Radius);
                Look.Face(g, this.name, true, new RectangleF(x + 12, room.Y + 13, 22, 22), body, now);
                Look.Draw(g, this.name, body, new Rectangle(x + 42, room.Y, w - 110, 48), Look.Fg, Look.OneLine);
                Look.Face(g, this.name, true, new RectangleF(x + w - 46, room.Y + 7, 34, 34), body, now);
            };
            use = Look.Btn("Use it", x, 340, 140, 36, true);
            use.TabIndex = 3;
            use.Click += (s, e) => Use();
            card.Controls.Add(use);
            var no = Look.Btn("Cancel", x + 150, 340, 110, 36, false);
            no.TabIndex = 4;
            no.Click += (s, e) => Cancel();
            card.Controls.Add(no);
            Controls.Add(card);
            view.Moved += () => { Preview(view.Cut()); if (player != null) player.Part = view.Part; };
            Preview(view.Cut());
            if (film == null) return;
            player = new Player(film, 0, when == null ? film.Seconds : when.To, view.Part);
            player.Ready += () => { try { BeginInvoke((Action)Step); } catch (InvalidOperationException) { } }; // closed meanwhile
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (player != null && !playing) { playing = true; player.Start(); }
        }

        bool playing;
        /// While another window is in front, the PC belongs to that one.
        public bool Paused { get { return player != null && player.Paused; } set { if (player != null) player.Paused = value; } }

        /// The next frame is here.
        void Step()
        {
            var f = player == null ? null : player.Take();
            if (f == null) return;
            if (gone || busy) { f.Picture.Dispose(); return; }
            var took = System.Diagnostics.Stopwatch.StartNew();
            view.Photo = f.Picture;
            if (when != null) when.At = f.At;
            Preview(f.Part == view.Part ? f.Small : view.Cut());
            card.Update(); // draws it now, with everything in it
            view.Update();
            if (when != null) when.Update();
            player.Took = took.Elapsed.TotalSeconds;
        }

        void Preview(byte[] small)
        {
            if (now != null) now.Dispose();
            now = new Portrait(small);
            card.Invalidate(Look.Px(room));
        }

        public void Use()
        {
            if (busy) return;
            if (film == null) { if (Used != null) Used(view.Cut(), LargePicture.Still(view.Photo, view.Part)); return; }
            // every frame of it is cut: that can take a few seconds, or longer for a large video
            busy = true;
            player.Dispose();
            if (view.Focused || zoom.Focused || (when != null && when.Focused)) use.Focus(); // not on to Cancel, where another Enter would end it
            view.Enabled = zoom.Enabled = false;
            if (when != null) when.Enabled = false;
            use.Text = "One moment…";
            var part = view.Part;
            double from = when == null ? 0 : when.From, to = when == null ? film.Seconds : when.To;
            Action<Action> here = what => { try { BeginInvoke(what); } catch (InvalidOperationException) { } }; // closed meanwhile
            FilmFile.Apart(() =>
            {
                byte[] small = null, large = null;
                int said = 0;
                try
                {
                    large = film.Make(part, from, to, n =>
                    {
                        if (n < said + 5) return;
                        said = n;
                        here(() => { if (!gone) use.Text = "Cutting… " + n + "%"; });
                    }, () => gone, out small);
                }
                catch (Exception) { }
                here(() => Done(small, large, part));
            });
        }

        void Done(byte[] small, byte[] large, RectangleF part)
        {
            if (gone || Parent == null || Used == null) return; // cancelled, or another page was opened
            Used(small ?? view.Cut(), large ?? LargePicture.Still(view.Photo, part)); // what can't be read any further stands still
        }

        public void Cancel() { if (Cancelled != null) Cancelled(); }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (k == Keys.Escape) { Cancel(); return true; }
            if (k == Keys.Enter && view.Focused) { Use(); return true; }
            return base.ProcessCmdKey(ref m, k);
        }

        protected override void Dispose(bool disposing)
        {
            gone = true;
            base.Dispose(disposing);
            if (!disposing) return;
            if (player != null) player.Dispose();
            if (now != null) now.Dispose();
            view.Photo.Dispose();
        }
    }
}

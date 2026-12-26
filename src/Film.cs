// GIFs and videos while a picture of yourself is cut out of them: opened, played, and made into a picture that moves.
// Windows reads the videos (Media Foundation), so what it can play works here. The file itself is never sent, only what is
// in the circle, and never the sound.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PartySoundboard
{
    /// The person's own GIF or video. It can be opened several times at once: to play it, and to cut it.
    public class FilmFile
    {
        public const string Filter = "Pictures, GIFs and videos|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.mp4;*.m4v;*.mov;*.webm;*.mkv;*.avi;*.wmv;*.asf;*.3gp;*.mpg;*.mpeg;*.ts;*.mts;*.m2ts|All files|*.*";
        const int Noise = 10; // a pixel of a video that changes by less keeps its colour: cameras are never quite still

        public byte[] Gif;    // one of
        public string Video;  // these two
        public Size Shown;    // how large its frames are while it is being cut
        public double Seconds;

        public Film Open() { return Gif != null ? (Film)new GifFilm(Gif, Shown) : Converter.OpenVideo(Video, false, Seconds); }

        /// What Picture.Open found to be a GIF that moves. `shown`: the size of its beginning there.
        public static FilmFile OfGif(byte[] gif, Size shown)
        {
            using (var g = new GifFilm(gif, shown)) return new FilmFile { Gif = gif, Shown = shown, Seconds = g.Seconds };
        }

        /// Null, and why, if Windows can't play it. Takes a while, until `enough` says so: not for the window's thread.
        public static FilmFile OfVideo(string path, Func<bool> enough, out Bitmap first, out string why)
        {
            first = null;
            why = null;
            try
            {
                using (var v = Converter.OpenVideo(path, false, 0, enough))
                {
                    first = v.Show();
                    return new FilmFile { Video = path, Shown = v.Shown, Seconds = v.Seconds };
                }
            }
            catch (InvalidDataException ex) { why = ex.Message; }
            catch (DllNotFoundException) { why = "This Windows can't open videos. A GIF or a photo works."; }
            catch (Exception) { why = "That isn't a picture or a video that Windows can read."; }
            return null;
        }

        /// Whether to try it as a video: a file that doesn't begin like a picture.
        public static bool MayBeVideo(string path)
        {
            var b = new byte[4];
            try { using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) if (f.Read(b, 0, 4) < 4) return false; }
            catch (Exception) { return false; } // Picture.Open says why
            uint head = BitConverter.ToUInt32(b, 0);
            return !((head & 0xFFFF) == 0xD8FF || head == 0x474E5089 || head == 0x38464947 || (head & 0xFFFF) == 0x4D42  // jpg, png, gif, bmp
                || head == 0x002A4949 || head == 0x2A004D4D || head == 0x00010000 || head == 0x9AC6CDD7 || head == 1);  // tif (two kinds), ico, wmf, emf
        }

        /// Runs in a thread of its own, of the kind that Windows' decoders like.
        public static void Apart(Action what)
        {
            var t = new Thread(() => what()) { IsBackground = true, Name = "film" };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        /// The circle in that part of it, from one time to another: the large picture, which moves, and the small one of its beginning.
        /// Null when `stop` says so.
        public byte[] Make(RectangleF part, double from, double to, Action<int> percent, Func<bool> stop, out byte[] small)
        {
            using (var film = Open())
            {
                film.Enough = stop;
                film.Go(from);
                small = film.Cut(part, Picture.Side);
                if (Gif != null) return LargePicture.FromGif(Gif, part, Shown.Width, from, to);
                // up to 25 frames a second, fewer if there would be too many
                int step = Math.Max(4, (int)Math.Ceiling((to - from) * 100 / LargePicture.MaxFrames)), count = Math.Max(1, (int)Math.Round((to - from) * 100 / step));
                var frames = new List<byte[]>();
                var times = new List<int>();
                bool fresh = true, over = false;
                for (int i = 0; i < count; i++)
                {
                    if (stop()) return null;
                    double t = from + i * step / 100.0 + .001;
                    while (!over && film.Until <= t) if (film.Next()) fresh = true; else over = true;
                    if (over && i > 0) break;
                    if (!fresh && times[times.Count - 1] + step <= 255) { times[times.Count - 1] += step; continue; }
                    frames.Add(film.Cut(part, LargePicture.Side));
                    times.Add(step);
                    fresh = false;
                    percent(i * 100 / count);
                }
                return LargePicture.Pack(frames, times, Noise);
            }
        }

        /// 63.5 seconds as 1:03.5
        public static string Clock(double s)
        {
            int tenths = (int)Math.Round(s * 10);
            return tenths / 600 + ":" + (tenths / 10 % 60).ToString("00") + "." + tenths % 10;
        }
    }

    /// A GIF or a video, frame after frame. It is used only by the thread that opened it.
    public abstract class Film : IDisposable
    {
        public Size Shown { get; protected set; }
        public double Seconds { get; protected set; }
        /// From when to when the present frame shows, in seconds.
        public double At { get; protected set; }
        public double Until { get; protected set; }
        /// Asked while it looks for a frame, which can take long: it gives up when that says so.
        public Func<bool> Enough;
        protected bool Stopped { get { return Enough != null && Enough(); } }

        /// To the next frame. False if this is the last one.
        public abstract bool Next();
        /// To the frame that shows at that time.
        public abstract void Go(double t);
        /// The present frame, as large as `Shown`.
        public abstract Bitmap Show();
        /// The circle in a part of it, as plain pixels. The part is meant for the size in `Shown`.
        public abstract byte[] Cut(RectangleF part, int side);
        public abstract void Dispose();
    }

    public class GifFilm : Film
    {
        readonly Image all;
        readonly double[] ends;
        int i;

        public GifFilm(byte[] gif, Size shown)
        {
            all = Image.FromStream(new MemoryStream(gif), false, false); // (needs the stream for as long as it lives)
            int sum = 0;
            ends = LargePicture.Times(all).Select(t => (sum += t) / 100.0).ToArray();
            Shown = shown;
            Seconds = ends[ends.Length - 1];
            Set(0);
        }

        void Set(int n)
        {
            i = n;
            all.SelectActiveFrame(FrameDimension.Time, n);
            At = n == 0 ? 0 : ends[n - 1];
            Until = ends[n];
        }

        public override bool Next()
        {
            if (i + 1 >= ends.Length) return false;
            Set(i + 1);
            return true;
        }

        public override void Go(double t)
        {
            int n = 0;
            while (n + 1 < ends.Length && ends[n] <= t) n++;
            Set(n);
        }

        public override Bitmap Show() { return Picture.Draw(all, new RectangleF(0, 0, all.Width, all.Height), Shown.Width, Shown.Height); }

        public override byte[] Cut(RectangleF part, int side)
        {
            float k = all.Width / (float)Shown.Width;
            return Picture.Cut(all, new RectangleF(part.X * k, part.Y * k, part.Width * k, part.Height * k), side);
        }

        public override void Dispose() { all.Dispose(); }
    }

    public static partial class Converter
    {
        /// `seconds`: how long it is, if that is known.
        public static Film OpenVideo(string path, bool better = false, double seconds = 0, Func<bool> enough = null) { return new Video(path, better, seconds, enough); }

        /// A video, as Windows reads it.
        class Video : Film
        {
            const int First = unchecked((int)0xFFFFFFFC), All = unchecked((int)0xFFFFFFFE), Whole = unchecked((int)0xFFFFFFFF); // the first video track, every track, the file
            static Guid Pictures = new Guid("73646976-0000-0010-8000-00aa00389b71"), Rgb = new Guid("00000016-0000-0010-8000-00aa00389b71"),
                KeySimple = new Guid("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d"), KeyBetter = new Guid("0f81da2c-b537-4672-a8b2-a681b17307a3"),
                KeySize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), KeyStride = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"),
                KeyShape = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), KeyTurn = new Guid("c380465d-2271-428c-9b83-ecea3b4a85c1"),
                KeySeen = new Guid("d7388766-18fe-48c6-a177-ee894867c8c4"), KeyLength = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");

            /// One frame, still where the decoder put it.
            class Shot
            {
                public IMFSample Sample;
                public double At, Wide;   // Wide: how much wider than high a pixel is
                public int Height, Stride; // Stride: bytes from line to line; below 0 if the lowest line comes first
                public Rectangle Seen;     // decoders add lines at the edges that aren't meant to be seen
            }

            readonly string path;
            readonly bool better;
            IMFSourceReader r;
            Shot type, now, coming;
            int turn; // how far it has to be turned to the right
            string kind = "";
            bool refused; // Windows has no decoder for it
            bool broken;  // it can't be read any further
            byte[] raw = new byte[0];

            public Video(string path, bool better, double seconds, Func<bool> enough)
            {
                this.path = path;
                this.better = better;
                Seconds = seconds;
                Enough = enough;
                Start();
                try { Begin(); }
                catch (Exception)
                {
                    Close();
                    if (better) throw;
                    // the other way Windows has to turn a frame into plain pixels knows more kinds, like those with more colours
                    this.better = true;
                    try { Begin(); }
                    catch (Exception)
                    {
                        Close();
                        if (refused && kind != "") throw new InvalidDataException("Windows can't play this kind of video (" + kind + "). An mp4 with H.264 works.");
                        throw;
                    }
                }
                if (Seconds > 0) return;
                // some files don't say how long they are: then only their first half minute can be used
                try
                {
                    while (At < 30 && !Stopped && Next()) { }
                    Seconds = Until;
                    Go(0);
                }
                catch (Exception) { Close(); throw; }
            }

            void Begin()
            {
                IMFAttributes how = null;
                IMFMediaType native = null, want = null;
                int nw = 0, nh = 0;
                try
                {
                    Check(MFCreateAttributes(out how, 1));
                    Check(better ? how.SetUINT32(ref KeyBetter, 1) : how.SetUINT32(ref KeySimple, 1));
                    Check(MFCreateSourceReaderFromURL(path, how, out r));
                    Check(r.SetStreamSelection(All, false));
                    Check(r.SetStreamSelection(First, true));
                    Check(r.GetNativeMediaType(First, 0, out native));
                    Guid g;
                    if (native.GetGUID(ref Sub, out g) >= 0)
                    {
                        string four = Encoding.ASCII.GetString(g.ToByteArray(), 0, 4).Trim();
                        if (four.Length > 2 && four.All(char.IsLetterOrDigit)) kind = four.ToUpperInvariant();
                    }
                    long size;
                    if (native.GetUINT64(ref KeySize, out size) >= 0) { nw = (int)(size >> 32); nh = (int)size; }
                    if (native.GetUINT32(ref KeyTurn, out turn) < 0) turn = 0; // how the phone was held
                    Variant v;
                    if (r.GetPresentationAttribute(Whole, ref KeyLength, out v) >= 0 && v.Value > 0) Seconds = v.Value / 1e7;
                    Check(MFCreateMediaType(out want));
                    Check(want.SetGUID(ref Major, ref Pictures));
                    Check(want.SetGUID(ref Sub, ref Rgb));
                    refused = true;
                    Check(r.SetCurrentMediaType(First, IntPtr.Zero, want));
                    refused = false;
                    ReadType();
                }
                finally { Free(want); Free(native); Free(how); }
                broken = false;
                coming = Read();
                if (!Next()) throw new InvalidDataException("There is no picture in that video.");
                // that other way turns it already
                if (better && (turn == 180 || nw == nh || (nw > nh) != (now.Seen.Width > now.Seen.Height))) turn = 0;
                if (Shown.IsEmpty) using (var b = Show()) Shown = b.Size;
            }

            /// How the frames from here on lie in memory.
            void ReadType()
            {
                IMFMediaType t;
                Check(r.GetCurrentMediaType(First, out t));
                try
                {
                    long size, shape;
                    int s, got;
                    Check(t.GetUINT64(ref KeySize, out size));
                    int w = (int)(size >> 32), h = (int)size;
                    if (w < 1 || h < 1 || w > 16384 || h > 16384) throw new InvalidDataException("That video is too large.");
                    var n = new Shot { Wide = 1, Height = h, Stride = w * 4, Seen = new Rectangle(0, 0, w, h) };
                    if (t.GetUINT32(ref KeyStride, out s) >= 0 && Math.Abs((long)s) >= w * 4) n.Stride = s;
                    if (t.GetUINT64(ref KeyShape, out shape) >= 0 && shape >> 32 > 0 && (int)shape > 0) n.Wide = Math.Max(.1, Math.Min(10, (shape >> 32) / (double)(int)shape));
                    var area = new byte[16];
                    if (t.GetBlob(ref KeySeen, area, 16, out got) >= 0 && got == 16)
                    {
                        var seen = Rectangle.Intersect(n.Seen, new Rectangle(BitConverter.ToInt16(area, 2), BitConverter.ToInt16(area, 6), BitConverter.ToInt32(area, 8), BitConverter.ToInt32(area, 12)));
                        if (seen.Width > 0 && seen.Height > 0) n.Seen = seen;
                    }
                    type = n;
                }
                finally { Free(t); }
            }

            /// The next one from the decoder; null at the end.
            Shot Read()
            {
                while (true)
                {
                    int stream, flags;
                    long time;
                    IMFSample s;
                    if (r.ReadSample(First, 0, out stream, out flags, out time, out s) < 0 || (flags & 1) != 0) { broken = true; Free(s); return null; } // damaged: what came before is good
                    if ((flags & 0x20) != 0) ReadType();
                    if (s != null) return new Shot { Sample = s, At = time / 1e7, Wide = type.Wide, Height = type.Height, Stride = type.Stride, Seen = type.Seen };
                    if ((flags & 2) != 0) return null;
                }
            }

            public override bool Next()
            {
                if (coming == null) return false;
                if (now != null) Free(now.Sample);
                now = coming;
                coming = null; // (if reading fails)
                coming = Read();
                At = now.At;
                Until = coming != null ? coming.At : broken ? At + .04 : Math.Max(Seconds, At + .04);
                return true;
            }

            void Drop()
            {
                if (now != null) Free(now.Sample);
                if (coming != null) Free(coming.Sample);
                now = coming = null;
            }

            public override void Go(double t)
            {
                if (now == null || t < At || t > Until + 1)
                {
                    Drop();
                    var to = new Variant { Type = 20, Value = (long)(Math.Max(0, t) * 1e7) };
                    var none = Guid.Empty;
                    // it goes on from a little before that; a file that can't do it is read from its beginning
                    broken = false;
                    if (r.SetCurrentPosition(ref none, ref to) >= 0) { coming = Read(); Next(); }
                    if (now == null) { Close(); Begin(); }
                }
                while (Until <= t && !Stopped && Next()) { }
            }

            /// The present frame, with each k by k of its pixels made into one.
            Bitmap Smaller(int k)
            {
                IMFMediaBuffer b = null;
                int len, max, line = Math.Abs(now.Stride);
                try
                {
                    Check(now.Sample.ConvertToContiguousBuffer(out b));
                    IntPtr p;
                    Check(b.Lock(out p, out max, out len));
                    try
                    {
                        if (raw.Length < len) raw = new byte[len];
                        Marshal.Copy(p, raw, 0, len);
                    }
                    finally { b.Unlock(); }
                }
                finally { Free(b); }
                if ((long)line * now.Height > len) throw new InvalidDataException("That video can't be read.");
                int w = Math.Max(1, now.Seen.Width / k), h = Math.Max(1, now.Seen.Height / k), all = k * k;
                var sum = new int[w * 3];
                var row = new byte[w * 3];
                var to = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                var d = to.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                try
                {
                    for (int y = 0; y < h; y++)
                    {
                        Array.Clear(sum, 0, sum.Length);
                        for (int j = 0; j < k; j++)
                        {
                            int at = now.Seen.Y + y * k + j, from = (now.Stride < 0 ? now.Height - 1 - at : at) * line + now.Seen.X * 4;
                            for (int x = 0; x < sum.Length; x += 3)
                                for (int i = 0; i < k; i++, from += 4)
                                {
                                    sum[x] += raw[from];
                                    sum[x + 1] += raw[from + 1];
                                    sum[x + 2] += raw[from + 2];
                                }
                        }
                        for (int x = 0; x < row.Length; x++) row[x] = (byte)(sum[x] / all);
                        Marshal.Copy(row, 0, new IntPtr(d.Scan0.ToInt64() + y * d.Stride), row.Length);
                    }
                }
                finally { to.UnlockBits(d); }
                return to;
            }

            /// The same as it is meant to be seen.
            Bitmap Upright(int k)
            {
                var b = Smaller(k);
                if (Math.Abs(now.Wide - 1) > .01)
                    using (var narrow = b) b = Picture.Draw(narrow, new RectangleF(0, 0, narrow.Width, narrow.Height), Math.Max(1, (int)Math.Round(narrow.Width * now.Wide)), narrow.Height);
                if (turn == 90) b.RotateFlip(RotateFlipType.Rotate90FlipNone);
                if (turn == 180) b.RotateFlip(RotateFlipType.Rotate180FlipNone);
                if (turn == 270) b.RotateFlip(RotateFlipType.Rotate270FlipNone);
                return b;
            }

            int Short { get { return Math.Min(now.Seen.Width, now.Seen.Height); } }

            public override Bitmap Show()
            {
                var b = Upright(Math.Max(1, Short / 480));
                if (Shown.IsEmpty || b.Size == Shown) return b;
                using (b) return Picture.Draw(b, new RectangleF(0, 0, b.Width, b.Height), Shown.Width, Shown.Height); // some change their size on the way
            }

            public override byte[] Cut(RectangleF part, int side)
            {
                double real = (double)Short * part.Width / Math.Min(Shown.Width, Shown.Height); // so many pixels of the video
                using (var b = Upright(Math.Max(1, (int)(real / (2 * side)))))
                {
                    float x = b.Width / (float)Shown.Width, y = b.Height / (float)Shown.Height;
                    return Picture.Cut(b, new RectangleF(part.X * x, part.Y * y, part.Width * x, part.Height * y), side);
                }
            }

            void Close()
            {
                Drop();
                Free(r);
                r = null;
            }

            public override void Dispose() { Close(); }
        }

        [DllImport("mfplat.dll")] static extern int MFCreateAttributes(out IMFAttributes a, int size);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSourceReaderFromURL(string url, IMFAttributes attributes, out IMFSourceReader r);

        [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFAttributes
        {
            void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void a10(); void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18();
            [PreserveSig] int SetUINT32(ref Guid key, int v);
        }

        /// PROPVARIANT, for whole numbers.
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct Variant
        {
            [FieldOffset(0)] public short Type;
            [FieldOffset(8)] public long Value;
        }
    }

    /// Plays the chosen part over and over, in a thread of its own, until it is thrown away.
    public class Player : IDisposable
    {
        public class Frame { public Bitmap Picture; public byte[] Small; public RectangleF Part; public double At; }

        readonly FilmFile file;
        readonly object gate = new object();
        // all of these belong to `gate`
        double from, to;
        RectangleF part;
        int asked = 1;     // goes up when it has to start again
        bool stop, paused, failed;
        double gap = .03;  // seconds from one frame to the next, at least
        Frame ready;
        /// There is one to Take. Comes from the other thread.
        public event Action Ready;

        public Player(FilmFile file, double from, double to, RectangleF part)
        {
            this.file = file;
            this.from = from;
            this.to = to;
            this.part = part;
        }

        public void Start() { FilmFile.Apart(Work); }

        /// Another part of the time. It starts again if its beginning is another one.
        public void Play(double a, double b)
        {
            lock (gate)
            {
                if (a != from) asked++;
                from = a;
                to = b;
                Monitor.PulseAll(gate);
            }
        }

        /// Another part of the picture.
        public RectangleF Part { set { lock (gate) part = value; } }
        public bool Paused { get { lock (gate) return paused; } set { lock (gate) { paused = value; Monitor.PulseAll(gate); } } }
        /// How long the window took for the last frame, in seconds. It gets the next one after at least twice as long: a slow PC shows
        /// fewer frames, but still has time for the mouse.
        public double Took { set { lock (gate) gap = Math.Max(.03, Math.Min(.25, 2 * value)); } }
        /// It couldn't be read any further.
        public bool Failed { get { lock (gate) return failed; } }

        /// The newest frame, once; whoever takes it throws its picture away.
        public Frame Take()
        {
            lock (gate)
            {
                var f = ready;
                ready = null;
                return f;
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                stop = true;
                if (ready != null) ready.Picture.Dispose();
                ready = null;
                Monitor.PulseAll(gate);
            }
        }

        void Work()
        {
            while (true)
            {
                int tried;
                lock (gate) tried = asked;
                try
                {
                    using (var film = file.Open()) Show(film);
                    return;
                }
                catch (Exception) { }
                // the last frame stays, until another part is chosen: that one may be good
                lock (gate)
                {
                    failed = true;
                    while (!stop && asked == tried) Monitor.Wait(gate);
                    if (stop) return;
                }
            }
        }

        void Show(Film film)
        {
            int done = 0;
            double begin = 0, zero = 0; // `zero`: the time in the film when the clock started
            var clock = new Stopwatch();
            Func<double> time = () => zero + clock.Elapsed.TotalSeconds;
            Action start = () => { zero = film.At; clock.Restart(); };
            var looking = new Stopwatch();
            // while the line is pulled, each new place is shown; but no long search for one that isn't wanted any more
            film.Enough = () => { lock (gate) return stop || (done != asked && looking.ElapsedMilliseconds > 400); };
            while (true)
            {
                lock (gate)
                {
                    if (stop) return;
                    if (done != asked) { done = asked; begin = from; clock.Reset(); }
                }
                if (!clock.IsRunning)
                {
                    looking.Restart();
                    film.Go(begin);
                    if (film.Until <= begin && film.Enough()) { clock.Reset(); continue; }
                    zero = begin;
                    clock.Restart();
                }
                Give(film);
                bool held = false;
                double end, apart;
                lock (gate)
                {
                    // (there may also be nothing at all from there on, in a damaged file)
                    while ((paused || Portrait.Calm || film.Until <= begin) && !stop && done == asked) { held = true; Monitor.Wait(gate); }
                    if (stop) return;
                    if (done != asked) continue;
                    end = Math.Min(to, film.Seconds);
                    apart = gap;
                }
                if (held) start();
                // the next one that isn't over yet, and not too soon
                double shown = film.At;
                bool more;
                while ((more = film.Next() && film.At < end) && (film.At < shown + apart || film.Until <= time()))
                    if (time() - film.At > .25) { start(); break; } // a slow PC, or a large video: slower then, not in jumps
                if (Wait(done, (more ? film.At : Math.Max(Math.Min(end, film.Until), shown + .1)) - time()) && !more) clock.Reset(); // from the beginning again
            }
        }

        /// False if something else is wanted meanwhile.
        bool Wait(int done, double seconds)
        {
            var since = Stopwatch.StartNew();
            lock (gate)
                while (!stop && done == asked)
                {
                    int left = (int)(seconds * 1000 - since.ElapsedMilliseconds);
                    if (left <= 0) return true;
                    Monitor.Wait(gate, left);
                }
            return false;
        }

        void Give(Film film)
        {
            var f = new Frame { Picture = film.Show(), At = film.At };
            lock (gate) f.Part = part;
            f.Small = Picture.Cut(f.Picture, f.Part, Picture.Side);
            bool first;
            lock (gate)
            {
                if (stop) { f.Picture.Dispose(); return; }
                first = ready == null;
                if (!first) ready.Picture.Dispose(); // nobody had time for that one
                ready = f;
            }
            if (first && Ready != null) Ready();
        }
    }

    /// Which part of a GIF or a video is used: the bright piece of a line, with a grip at both ends.
    public class PartSlider : Control
    {
        public const double Most = LargePicture.MaxTime;
        const int Pad = 14, Grip = 8; // the grips are outside of the piece, so that they never lie on each other
        readonly double all, least;
        double from, to, at = -1, held;
        int drag; // 1: its beginning, 2: its end, 3: all of it
        bool over;
        public event Action Changed;

        public PartSlider(double seconds, double first)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            all = seconds;
            least = Math.Min(.5, seconds);
            to = Math.Min(seconds, first);
        }

        public double From { get { return from; } }
        public double To { get { return to; } }
        /// What is playing.
        public double At { get { return at; } set { at = value; Invalidate(); } }

        /// In tenths of a second, but the very end stays the end.
        double Round(double t) { return t >= all - .05 ? all : Math.Max(0, Math.Round(t, 1)); }

        void Set(double a, double b)
        {
            if (a == from && b == to) return;
            from = a;
            to = b;
            Invalidate();
            if (Changed != null) Changed();
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        }

        /// Its beginning. The end comes along if it would become too long.
        public void Begin(double t)
        {
            double a = Round(Math.Min(t, to - least));
            Set(a, Math.Min(to, a + Most));
        }

        public void End(double t)
        {
            double b = Round(Math.Max(t, from + least));
            Set(Math.Max(from, b - Most), b);
        }

        /// All of it, as long as it is.
        public void MoveTo(double t)
        {
            double length = to - from, a = t >= all - length - .05 ? all - length : Math.Max(0, Math.Round(t, 1));
            Set(a, Math.Min(all, a + length));
        }

        float X(double t, int w) { return (float)(Pad + (w - 2 * Pad) * t / all); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            int w = Math.Max(1, Look.Units(Width));
            float x = e.X / Look.Scale, a = X(from, w), b = X(to, w);
            // of a long video the piece is only a pixel or two wide: the middle still has room for the mouse, and the grips lie further out
            float inside = Math.Min(6, (b - a - 12) / 2);
            double t = Time(e.X);
            drag = x >= a - Grip - 5 && x < a + inside ? 1 : x > b - inside && x <= b + Grip + 5 ? 2 : 3;
            if (drag == 3 && (x < a || x > b)) MoveTo(t - (to - from) / 2);
            held = t - (drag == 2 ? to : from);
            Invalidate();
        }

        double Time(int x) { return (x / Look.Scale - Pad) * all / Math.Max(1, Look.Units(Width) - 2 * Pad); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            double t = Time(e.X) - held;
            if (drag == 1) Begin(t);
            if (drag == 2) End(t);
            if (drag == 3) MoveTo(t);
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = 0; Invalidate(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) { drag = 0; Invalidate(); } }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); MoveTo(from + Math.Sign(e.Delta) * .5); }
        protected override bool IsInputKey(Keys k) { var c = k & Keys.KeyCode; return c == Keys.Left || c == Keys.Right || c == Keys.Up || c == Keys.Down || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            double by = e.KeyCode == Keys.Left || e.KeyCode == Keys.Down ? -.5 : e.KeyCode == Keys.Right || e.KeyCode == Keys.Up ? .5 : 0;
            if (by == 0) return;
            if (e.Shift) End(to + by); else if (e.Control) Begin(from + by); else MoveTo(from + by);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            float a = X(from, W), b = X(to, W), top = H / 2f - 9, high = 18;
            Look.Fill(g, Look.Down, new RectangleF(Pad - Grip, top + 5, W - 2 * (Pad - Grip), high - 10), 4);
            using (var back = new SolidBrush(BackColor)) g.FillRectangle(back, a - Grip - 1, top, b - a + 2 * Grip + 2, high);
            using (var piece = new SolidBrush(Color.FromArgb(110, Look.Acc))) g.FillRectangle(piece, a, top, b - a, high);
            Look.Fill(g, Look.Acc, new RectangleF(a - Grip, top, Grip, high), 3);
            Look.Fill(g, Look.Acc, new RectangleF(b, top, Grip, high), 3);
            using (var ink = new Pen(Look.Ink, 1.5f))
            {
                g.DrawLine(ink, a - Grip / 2f, top + 5, a - Grip / 2f, top + high - 5);
                g.DrawLine(ink, b + Grip / 2f, top + 5, b + Grip / 2f, top + high - 5);
            }
            if (at >= from && at <= to) using (var p = new Pen(Look.Head, 1.5f)) { float x = X(at, W); g.DrawLine(p, x, top, x, top + high); }
            if (over || drag != 0) using (var p = new Pen(Look.Acc, 1)) { g.DrawLine(p, a, top + .5f, b, top + .5f); g.DrawLine(p, a, top + high - .5f, b, top + high - .5f); }
            if (Focused && ShowFocusCues) using (var p = new Pen(Look.Acc, 2)) g.DrawRectangle(p, a - Grip - 3, top - 3, b - a + 2 * Grip + 6, high + 6);
        }

        public string Says { get { return FilmFile.Clock(from) + " to " + FilmFile.Clock(to) + ", " + (to - from).ToString("0.#", CultureInfo.InvariantCulture) + " s"; } }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Told(this); }

        class Told : ControlAccessibleObject
        {
            readonly PartSlider s;
            public Told(PartSlider s) : base(s) { this.s = s; }
            public override AccessibleRole Role { get { return AccessibleRole.Slider; } }
            public override string Value { get { return s.Says; } set { } }
        }
    }
}

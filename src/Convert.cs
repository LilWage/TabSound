// Turns sound files that aren't mp3 or wav into one of those, so every friend's PC can play them.
// Windows does the decoding (Media Foundation): m4a, mp4, flac, wma, aac, webm and others, also the sound of a video.
// It can't open .ogg, so that is unpacked here: voice messages (Opus) are handed to Windows in a wrapper it knows,
// and Ogg Vorbis is decoded in Vorbis.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PartySoundboard
{
    /// Decoded sound: 16-bit samples, channel after channel.
    public class Pcm
    {
        public int Rate, Channels;
        public short[] Samples;
        public double Seconds { get { return Samples.Length / (double)(Rate * Channels); } }

        public byte[] ToWav()
        {
            int n = Samples.Length * 2;
            var m = new MemoryStream(44 + n);
            var w = new BinaryWriter(m);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
            w.Write((short)1); w.Write((short)Channels); w.Write(Rate); w.Write(Rate * Channels * 2); w.Write((short)(Channels * 2)); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n);
            var b = new byte[n];
            Buffer.BlockCopy(Samples, 0, b, 0, n);
            w.Write(b);
            return m.ToArray();
        }
    }

    /// The packets inside an .ogg file.
    public class Ogg
    {
        public readonly List<byte[]> Packets = new List<byte[]>();
        public long LastGranule = -1; // where the sound ends, in samples

        public static bool Is(byte[] b) { return b.Length > 60 && b[0] == 'O' && b[1] == 'g' && b[2] == 'g' && b[3] == 'S'; }
        public bool IsOpus { get { return Packets.Count > 2 && Packets[0].Length >= 19 && Encoding.ASCII.GetString(Packets[0], 0, 8) == "OpusHead"; } }
        public bool IsVorbis { get { return Packets.Count > 3 && Packets[0].Length >= 30 && Packets[0][0] == 1 && Encoding.ASCII.GetString(Packets[0], 1, 6) == "vorbis"; } }

        public Ogg(byte[] b)
        {
            int at = 0, serial = 0;
            bool any = false;
            var part = new MemoryStream();
            while (at + 27 <= b.Length)
            {
                if (b[at] != 'O' || b[at + 1] != 'g' || b[at + 2] != 'g' || b[at + 3] != 'S') { at++; continue; }
                int segs = b[at + 26], data = at + 27 + segs;
                if (data > b.Length) break;
                int size = 0;
                for (int i = 0; i < segs; i++) size += b[at + 27 + i];
                int id = BitConverter.ToInt32(b, at + 14);
                if (!any) { serial = id; any = true; }
                if (id == serial) // the first of several sounds
                {
                    if ((b[at + 5] & 1) == 0) part.SetLength(0); // doesn't go on with a packet from the page before
                    int p = data;
                    for (int i = 0; i < segs; i++)
                    {
                        int len = b[at + 27 + i], have = Math.Max(0, Math.Min(len, b.Length - p));
                        if (have > 0) part.Write(b, p, have);
                        p += len;
                        if (len == 255) continue;
                        if (have == len) Packets.Add(part.ToArray());
                        part.SetLength(0);
                    }
                    long g = BitConverter.ToInt64(b, at + 6);
                    if (g > 0) LastGranule = g;
                }
                at = data + size;
            }
        }
    }

    public static partial class Converter
    {
        public const int MaxSeconds = 600; // what is worth decoding at all
        public const int WavUpTo = 500 * 1024; // longer ones become mp3
        const int Mp3Rate = 16000;         // bytes per second: 128 kbit/s

        /// What Windows' file dialog offers.
        public const string Filter = "Sounds and videos|*.mp3;*.wav;*.ogg;*.oga;*.opus;*.m4a;*.aac;*.flac;*.wma;*.mp4;*.webm;*.mka;*.mkv;*.mov;*.3gp;*.amr|All files|*.*";

        /// The file as mp3 or wav, small enough for friends. Throws InvalidDataException with a reason.
        public static byte[] Convert(string path)
        {
            byte[] made = null;
            Exception bad = null;
            // in a thread of its own: the window's thread has rules Windows' decoders don't like
            var t = new Thread(() =>
            {
                try { made = Work(path); }
                catch (Exception ex) { bad = ex; }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
            t.Join();
            if (bad is InvalidDataException) throw bad;
            if (bad is DllNotFoundException) throw new InvalidDataException("Windows can't convert that here. Use mp3 or wav.");
            if (bad is FileNotFoundException || bad is UnauthorizedAccessException) throw new InvalidDataException("That file couldn't be opened.");
            if (bad != null || made == null) throw new InvalidDataException("That file has no sound that can be read.");
            return made;
        }

        static byte[] Work(string path)
        {
            var s = Decode(path);
            if (s.Samples.Length < s.Rate * s.Channels / 50) throw new InvalidDataException("That file has no sound that can be read.");
            if (44 + s.Samples.Length * 2L <= WavUpTo) return s.ToWav();
            NotTooLong(s.Seconds);
            return ToMp3(s);
        }

        static double Most { get { return SoundFormat.MaxSize / Mp3Rate - 1; } }

        public static void NotTooLong(double seconds)
        {
            if (seconds > Most) throw new InvalidDataException("Too long: " + Length(seconds) + ". The most is " + Length(Most) + ".");
        }

        static string Length(double s) { return (int)s / 60 + ":" + ((int)s % 60).ToString("00"); }

        public static Pcm Decode(string path)
        {
            var head = new byte[64];
            byte[] all = null;
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                f.Read(head, 0, 64);
                if (Ogg.Is(head))
                {
                    if (f.Length > 100 * 1024 * 1024) throw new InvalidDataException("Too big: " + SoundFormat.SizeText(f.Length) + ".");
                    all = new byte[f.Length];
                    f.Position = 0;
                    int at = 0, n;
                    while (at < all.Length && (n = f.Read(all, at, all.Length - at)) > 0) at += n;
                }
            }
            if (all == null) return Windows(path);
            var o = new Ogg(all);
            if (o.IsVorbis) return Vorbis.Decode(o);
            if (o.IsOpus) return Opus(o);
            throw new InvalidDataException("That kind of ogg file can't be read.");
        }

        // ---- Opus

        /// How long a packet is, in samples at 48 kHz; from its first bytes.
        public static int OpusSamples(byte[] p)
        {
            if (p.Length == 0) return 0;
            int c = p[0] >> 3, one = c < 12 ? new[] { 480, 960, 1920, 2880 }[c & 3] : c < 16 ? new[] { 480, 960 }[c & 1] : 120 << (c & 3);
            int count = (p[0] & 3) == 0 ? 1 : (p[0] & 3) < 3 ? 2 : p.Length > 1 ? p[1] & 63 : 0;
            return one * count;
        }

        static Pcm Opus(Ogg o)
        {
            byte[] head = o.Packets[0];
            int channels = head[9], skip = BitConverter.ToUInt16(head, 10);
            if (channels < 1 || channels > 2) throw new InvalidDataException("Sounds with more than two channels can't be read.");
            var packets = o.Packets.Skip(2).Where(p => OpusSamples(p) > 0).ToList();
            long total = packets.Sum(p => (long)OpusSamples(p));
            NotTooLong(total / 48000.0);
            string temp = Path.Combine(Path.GetTempPath(), "PartySoundboard " + Guid.NewGuid().ToString("N") + ".webm");
            try
            {
                File.WriteAllBytes(temp, Webm(head, channels, skip, packets));
                var s = Windows(temp);
                // Windows may or may not have left out the start, which is only there to warm up the decoder
                long frames = s.Samples.Length / s.Channels, wanted = o.LastGranule > skip && o.LastGranule <= total ? o.LastGranule - skip : total - skip;
                long cut = s.Rate == 48000 && frames > total - skip ? Math.Min(skip, frames) : 0, keep = s.Rate == 48000 ? Math.Min(wanted, frames - cut) : frames;
                if (cut > 0 || keep < frames) s.Samples = s.Samples.Skip((int)cut * s.Channels).Take((int)keep * s.Channels).ToArray();
                return s;
            }
            finally { try { File.Delete(temp); } catch { } }
        }

        static byte[] El(uint id, byte[] data)
        {
            var m = new MemoryStream();
            for (int i = 3; i >= 0; i--) if (id >> (8 * i) != 0) m.WriteByte((byte)(id >> (8 * i)));
            m.WriteByte(0x01); // a length of eight bytes
            for (int i = 6; i >= 0; i--) m.WriteByte((byte)((ulong)data.Length >> (8 * i)));
            m.Write(data, 0, data.Length);
            return m.ToArray();
        }

        static byte[] El(uint id, long v)
        {
            var b = BitConverter.GetBytes(v).Reverse().SkipWhile(x => x == 0).ToArray();
            return El(id, b.Length == 0 ? new byte[1] : b);
        }

        static byte[] El(uint id, double v) { return El(id, BitConverter.GetBytes(v).Reverse().ToArray()); }
        static byte[] El(uint id, string v) { return El(id, Encoding.ASCII.GetBytes(v)); }
        static byte[] Join(params byte[][] parts) { return parts.SelectMany(x => x).ToArray(); }

        /// The same packets in a .webm file.
        static byte[] Webm(byte[] head, int channels, int skip, List<byte[]> packets)
        {
            long total = packets.Sum(p => (long)OpusSamples(p));
            var clusters = new MemoryStream();
            long at = 0;
            for (int i = 0; i < packets.Count;)
            {
                long start = at / 48;
                var c = new MemoryStream();
                byte[] t = El(0xE7, start);
                c.Write(t, 0, t.Length);
                while (i < packets.Count && at / 48 - start < 5000)
                {
                    int rel = (int)(at / 48 - start);
                    byte[] b = El(0xA3, Join(new byte[] { 0x81, (byte)(rel >> 8), (byte)rel, 0x80 }, packets[i]));
                    c.Write(b, 0, b.Length);
                    at += OpusSamples(packets[i++]);
                }
                byte[] whole = El(0x1F43B675, c.ToArray());
                clusters.Write(whole, 0, whole.Length);
            }
            byte[] info = El(0x1549A966, Join(El(0x2AD7B1, 1000000L), El(0x4489, total / 48.0), El(0x4D80, "x"), El(0x5741, "x")));
            byte[] track = El(0x1654AE6B, El(0xAE, Join(El(0xD7, 1L), El(0x73C5, 1L), El(0x83, 2L), El(0x86, "A_OPUS"), El(0x63A2, head),
                El(0x56AA, skip * 1000000000L / 48000), El(0x56BB, 80000000L), El(0xE1, Join(El(0xB5, 48000.0), El(0x9F, (long)channels))))));
            byte[] ebml = El(0x1A45DFA3, Join(El(0x4286, 1L), El(0x42F7, 1L), El(0x42F2, 4L), El(0x42F3, 8L), El(0x4282, "webm"), El(0x4287, 4L), El(0x4285, 2L)));
            return Join(ebml, El(0x18538067, Join(info, track, clusters.ToArray())));
        }

        // ---- Windows' own decoders

        [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IMFMediaType t);
        [DllImport("mfplat.dll")] static extern int MFCreateSample(out IMFSample s);
        [DllImport("mfplat.dll")] static extern int MFCreateMemoryBuffer(int size, out IMFMediaBuffer b);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IMFSourceReader r);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSinkWriterFromURL(string url, IntPtr stream, IntPtr attributes, out IMFSinkWriter w);

        static Guid Major = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Sub = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), Audio = new Guid("73647561-0000-0010-8000-00aa00389b71"),
            PcmSub = new Guid("00000001-0000-0010-8000-00aa00389b71"), Mp3Sub = new Guid("00000055-0000-0010-8000-00aa00389b71"), KeyChannels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"),
            KeyRate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), KeyBytes = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731"), KeyAlign = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d"),
            KeyBits = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");

        /// Some Windows versions (N, Server) come without it.
        public static bool HasWindowsDecoders { get { return File.Exists(Path.Combine(Environment.SystemDirectory, "mfreadwrite.dll")); } }

        static void Check(int hr) { if (hr < 0) throw new COMException("Media Foundation", hr); }
        static void Free(object o) { if (o != null) Marshal.ReleaseComObject(o); }

        static readonly object starting = new object();
        static bool started;
        static void Start()
        {
            lock (starting)
            {
                if (started) return;
                Check(MFStartup(0x00020070, 1));
                started = true;
            }
        }

        static IMFMediaType Type(Guid sub, int channels, int rate, int bytes, int align)
        {
            IMFMediaType t;
            Check(MFCreateMediaType(out t));
            Check(t.SetGUID(ref Major, ref Audio));
            Check(t.SetGUID(ref Sub, ref sub));
            if (align == 2 * channels || sub == PcmSub) Check(t.SetUINT32(ref KeyBits, 16));
            if (channels == 0) return t;
            Check(t.SetUINT32(ref KeyChannels, channels));
            Check(t.SetUINT32(ref KeyRate, rate));
            Check(t.SetUINT32(ref KeyBytes, bytes));
            Check(t.SetUINT32(ref KeyAlign, align));
            return t;
        }

        static Pcm Windows(string path)
        {
            Start();
            const int First = unchecked((int)0xFFFFFFFD), All = unchecked((int)0xFFFFFFFE); // the first audio track
            IMFSourceReader r = null;
            IMFMediaType want = null, got = null;
            try
            {
                Check(MFCreateSourceReaderFromURL(path, IntPtr.Zero, out r));
                Check(r.SetStreamSelection(All, false));
                Check(r.SetStreamSelection(First, true));
                want = Type(PcmSub, 0, 0, 0, 0);
                Check(r.SetCurrentMediaType(First, IntPtr.Zero, want));
                Check(r.GetCurrentMediaType(First, out got));
                int channels, rate;
                Check(got.GetUINT32(ref KeyChannels, out channels));
                Check(got.GetUINT32(ref KeyRate, out rate));
                if (channels < 1 || channels > 8 || rate < 1000 || rate > 400000) throw new InvalidDataException("That file has no sound that can be read.");
                var all = new MemoryStream();
                long most = 2L * channels * rate * MaxSeconds;
                while (true)
                {
                    int stream, flags;
                    long time;
                    IMFSample s;
                    Check(r.ReadSample(First, 0, out stream, out flags, out time, out s));
                    if (s != null)
                    {
                        IMFMediaBuffer b = null;
                        try
                        {
                            Check(s.ConvertToContiguousBuffer(out b));
                            IntPtr p;
                            int max, len;
                            Check(b.Lock(out p, out max, out len));
                            var part = new byte[len];
                            Marshal.Copy(p, part, 0, len);
                            b.Unlock();
                            all.Write(part, 0, len);
                        }
                        finally { Free(b); Free(s); }
                    }
                    if ((flags & 0x21) != 0) break; // an error, or another format from here on
                    if ((flags & 2) != 0) break;    // the end
                    if (all.Length > most) throw new InvalidDataException("Too long. The most is " + Length(Most) + ".");
                }
                var x = new short[all.Length / 2 / channels * channels];
                Buffer.BlockCopy(all.GetBuffer(), 0, x, 0, x.Length * 2);
                return Simple(new Pcm { Rate = rate, Channels = channels, Samples = x });
            }
            finally { Free(got); Free(want); Free(r); }
        }

        /// One or two channels, at a rate every player knows.
        public static Pcm Simple(Pcm s)
        {
            if (s.Channels > 2)
            {
                // left and right, and half as much of everything else
                int c = s.Channels, n = s.Samples.Length / c;
                var two = new short[n * 2];
                for (int i = 0; i < n; i++)
                {
                    double rest = 0;
                    for (int k = 2; k < c; k++) rest += s.Samples[i * c + k];
                    for (int k = 0; k < 2; k++) two[i * 2 + k] = Short((s.Samples[i * c + k] + rest / 2) / 1.5);
                }
                s = new Pcm { Rate = s.Rate, Channels = 2, Samples = two };
            }
            if (s.Rate == 32000 || s.Rate == 44100 || s.Rate == 48000) return s;
            return Resample(s, s.Rate % 11025 == 0 ? 44100 : 48000);
        }

        public static short Short(double v) { return (short)Math.Max(-32768, Math.Min(32767, Math.Round(v))); }

        /// Band-limited, so nothing new is heard.
        static Pcm Resample(Pcm s, int rate)
        {
            const int Half = 16;
            int c = s.Channels, n = s.Samples.Length / c, m = (int)((long)n * rate / s.Rate);
            double step = s.Rate / (double)rate, low = Math.Min(1, 1 / step), reach = Half / low;
            var x = new short[m * c];
            for (int i = 0; i < m; i++)
            {
                double at = i * step;
                int from = Math.Max(0, (int)Math.Ceiling(at - reach)), to = Math.Min(n - 1, (int)Math.Floor(at + reach));
                double a = 0, b = 0, sum = 0;
                for (int j = from; j <= to; j++)
                {
                    double d = (at - j) * low, w = (d == 0 ? 1 : Math.Sin(Math.PI * d) / (Math.PI * d)) * (0.5 + 0.5 * Math.Cos(Math.PI * (at - j) / reach));
                    sum += w;
                    a += w * s.Samples[j * c];
                    if (c == 2) b += w * s.Samples[j * c + 1];
                }
                if (sum == 0) continue;
                x[i * c] = Short(a / sum);
                if (c == 2) x[i * c + 1] = Short(b / sum);
            }
            return new Pcm { Rate = rate, Channels = c, Samples = x };
        }

        // ---- mp3

        static byte[] ToMp3(Pcm s)
        {
            Start();
            int n = s.Samples.Length / s.Channels;
            var two = s.Samples;
            if (s.Channels == 1)
            {
                two = new short[n * 2];
                for (int i = 0; i < n; i++) two[2 * i] = two[2 * i + 1] = s.Samples[i];
            }
            string temp = Path.Combine(Path.GetTempPath(), "PartySoundboard " + Guid.NewGuid().ToString("N") + ".mp3");
            IMFSinkWriter w = null;
            IMFMediaType to = null, from = null;
            try
            {
                Check(MFCreateSinkWriterFromURL(temp, IntPtr.Zero, IntPtr.Zero, out w));
                to = Type(Mp3Sub, 2, s.Rate, Mp3Rate, 1);
                from = Type(PcmSub, 2, s.Rate, s.Rate * 4, 4);
                int stream;
                Check(w.AddStream(to, out stream));
                Check(w.SetInputMediaType(stream, from, IntPtr.Zero));
                Check(w.BeginWriting());
                for (int at = 0; at < n; at += s.Rate)
                {
                    int count = Math.Min(s.Rate, n - at);
                    IMFMediaBuffer b = null;
                    IMFSample x = null;
                    try
                    {
                        Check(MFCreateMemoryBuffer(count * 4, out b));
                        IntPtr p;
                        int max, len;
                        Check(b.Lock(out p, out max, out len));
                        Marshal.Copy(two, at * 2, p, count * 2);
                        b.Unlock();
                        Check(b.SetCurrentLength(count * 4));
                        Check(MFCreateSample(out x));
                        Check(x.AddBuffer(b));
                        Check(x.SetSampleTime(at * 10000000L / s.Rate));
                        Check(x.SetSampleDuration(count * 10000000L / s.Rate));
                        Check(w.WriteSample(stream, x));
                    }
                    finally { Free(x); Free(b); }
                }
                Check(w.Finish());
                Free(w);
                w = null;
                return File.ReadAllBytes(temp);
            }
            finally { Free(from); Free(to); Free(w); try { File.Delete(temp); } catch { } }
        }

        // Only what is used has a real description; the others just hold their place.

        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaType
        {
            void a1(); void a2(); void a3(); void a4();
            [PreserveSig] int GetUINT32(ref Guid key, out int v);
            [PreserveSig] int GetUINT64(ref Guid key, out long v);
            void a7();
            [PreserveSig] int GetGUID(ref Guid key, out Guid v);
            void a9(); void a10(); void a11(); void a12();
            [PreserveSig] int GetBlob(ref Guid key, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] b, int size, out int got);
            void a14(); void a15(); void a16(); void a17(); void a18();
            [PreserveSig] int SetUINT32(ref Guid key, int v);
            void a20(); void a21();
            [PreserveSig] int SetGUID(ref Guid key, ref Guid v);
        }

        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSample
        {
            void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void a10(); void a11(); void a12(); void a13(); void a14(); void a15();
            void a16(); void a17(); void a18(); void a19(); void a20(); void a21(); void a22(); void a23(); void a24(); void a25(); void a26(); void a27(); void a28(); void a29(); void a30();
            void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime();
            [PreserveSig] int SetSampleTime(long t);
            void GetSampleDuration();
            [PreserveSig] int SetSampleDuration(long t);
            void GetBufferCount(); void GetBufferByIndex();
            [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer b);
            [PreserveSig] int AddBuffer(IMFMediaBuffer b);
        }

        [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaBuffer
        {
            [PreserveSig] int Lock(out IntPtr p, out int max, out int length);
            [PreserveSig] int Unlock();
            void GetCurrentLength();
            [PreserveSig] int SetCurrentLength(int n);
        }

        [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSourceReader
        {
            void GetStreamSelection();
            [PreserveSig] int SetStreamSelection(int stream, [MarshalAs(UnmanagedType.Bool)] bool on);
            [PreserveSig] int GetNativeMediaType(int stream, int index, out IMFMediaType t);
            [PreserveSig] int GetCurrentMediaType(int stream, out IMFMediaType t);
            [PreserveSig] int SetCurrentMediaType(int stream, IntPtr reserved, IMFMediaType t);
            [PreserveSig] int SetCurrentPosition(ref Guid format, ref Variant position);
            [PreserveSig] int ReadSample(int stream, int control, out int actual, out int flags, out long time, out IMFSample s);
            void Flush(); void GetServiceForStream();
            [PreserveSig] int GetPresentationAttribute(int stream, ref Guid key, out Variant v);
        }

        [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSinkWriter
        {
            [PreserveSig] int AddStream(IMFMediaType t, out int stream);
            [PreserveSig] int SetInputMediaType(int stream, IMFMediaType t, IntPtr parameters);
            [PreserveSig] int BeginWriting();
            [PreserveSig] int WriteSample(int stream, IMFSample s);
            void SendStreamTick(); void PlaceMarker(); void NotifyEndOfSegment(); void Flush();
            [PreserveSig] int Finish(); // "Finalize" in Windows; that name means something else here
        }
    }
}

// The sound files: which ones are allowed, where they are kept, playing them, and recording new ones.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PartySoundboard
{
    /// A sound as friends talk about it: what it is called, how large it is, and a fingerprint of the file.
    public class SoundRef
    {
        public string Hash, Ext, Title;
        public int Size;

        public string Pack() { return Hash + "~" + Size + "~" + Ext + "~" + Title; }

        public static bool IsHash(string s) { return s != null && s.Length == 20 && s.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')); }

        /// Null if it isn't one.
        public static SoundRef Parse(string s)
        {
            string[] p = (s ?? "").Split('~');
            int size;
            if (p.Length != 4 || !IsHash(p[0]) || !int.TryParse(p[1], out size) || size <= 0 || size > SoundFormat.MaxSize || !SoundFormat.Known.Contains(p[2])) return null;
            return new SoundRef { Hash = p[0], Size = size, Ext = p[2], Title = SoundFormat.Title(p[3]) };
        }

        public static string PackAll(IEnumerable<SoundRef> all) { return string.Join(";", all.Select(x => x.Pack())); }

        public static SoundRef[] ParseAll(string s)
        {
            return (s ?? "").Split(';').Take(16).Select(Parse).Where(x => x != null).GroupBy(x => x.Hash).Select(x => x.First()).ToArray();
        }
    }

    public static class SoundFormat
    {
        public const int MaxSize = 1900 * 1024;                    // the relay takes files up to 2 MB
        public static readonly string[] Known = { "mp3", "wav" }; // what every Windows can play

        public static string Hash(byte[] b)
        {
            using (var sha = SHA256.Create()) return Room.Hex(sha.ComputeHash(b)).Substring(0, 20);
        }

        /// What the file really is, by its contents and not by its name. Null: not a sound that may be shared.
        public static string Of(byte[] b)
        {
            if (b == null || b.Length < 64) return null;
            if (Is(b, 0, "RIFF") && Is(b, 8, "WAVE"))
            {
                long at = 12;
                bool plain = false;
                while (at + 8 <= b.Length)
                {
                    uint len = BitConverter.ToUInt32(b, (int)at + 4);
                    if (Is(b, (int)at, "fmt "))
                    {
                        if (plain || !Plain(b, (int)at + 8, len)) return null; // a second one could say something else
                        plain = true;
                    }
                    at += 8 + (long)len + (len & 1);
                }
                return plain ? "wav" : null;
            }
            return IsMp3(b) ? "mp3" : null;
        }

        static readonly byte[] SubFormat = { 0, 0, 0, 0, 0x10, 0, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71 }; // after the two bytes of the tag

        /// Plain samples only, also when the format is spelled out in the longer way.
        static bool Plain(byte[] b, int at, uint len)
        {
            if (len < 16 || at + (long)len > b.Length) return false;
            int tag = BitConverter.ToUInt16(b, at), channels = BitConverter.ToUInt16(b, at + 2), bits = BitConverter.ToUInt16(b, at + 14);
            uint rate = BitConverter.ToUInt32(b, at + 4);
            if (tag == 0xFFFE)
            {
                if (len < 40) return false;
                tag = BitConverter.ToUInt16(b, at + 24);
                for (int i = 0; i < SubFormat.Length; i++) if (b[at + 26 + i] != SubFormat[i]) return false;
            }
            return (tag == 1 || tag == 3) && channels >= 1 && channels <= 8 && rate >= 1000 && rate <= 400000 && bits >= 8 && bits <= 64 && bits % 8 == 0;
        }

        /// Three pieces of mp3 right after each other, at the start or after the notes about the song.
        static bool IsMp3(byte[] b)
        {
            long at = 0;
            while (at + 10 <= b.Length && Is(b, (int)at, "ID3"))
            {
                int i = (int)at;
                if ((b[i + 6] | b[i + 7] | b[i + 8] | b[i + 9]) > 127) return false;
                at += 10 + (b[i + 6] << 21 | b[i + 7] << 14 | b[i + 8] << 7 | b[i + 9]) + ((b[i + 5] & 0x10) != 0 ? 10 : 0);
            }
            bool notes = at > 0;
            while (notes && at < b.Length && b[at] == 0) at++;
            for (int skip = 0; skip <= (notes ? 4096 : 0); skip++) // some programs get the length of the notes a little wrong
            {
                long p = at + skip;
                int n = 0, first = 0;
                for (; n < 3; n++)
                {
                    int len = Piece(b, p);
                    if (len == 0) break;
                    int kind = b[p + 1] & 0xFE | (b[p + 2] & 0x0C) << 8; // version, layer and rate stay the same
                    if (n == 0) first = kind; else if (kind != first) break;
                    p += len;
                }
                if (n == 3) return true;
            }
            return false;
        }

        static readonly int[][] Rates = {
            new[] { 0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448 }, // version 1: layers 1, 2 and 3
            new[] { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384 },
            new[] { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 },
            new[] { 0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256 },    // version 2 and 2.5: layer 1, and the others
            new[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 } };

        /// How long the piece of mp3 that starts there is; 0 if none does.
        static int Piece(byte[] b, long at)
        {
            if (at + 4 > b.Length || b[at] != 0xFF || (b[at + 1] & 0xE0) != 0xE0) return 0;
            int version = b[at + 1] >> 3 & 3, layer = 4 - (b[at + 1] >> 1 & 3), speed = b[at + 2] >> 4, rate = b[at + 2] >> 2 & 3, pad = b[at + 2] >> 1 & 1;
            if (version == 1 || layer == 4 || speed == 0 || speed == 15 || rate == 3) return 0;
            int hz = new[] { 44100, 48000, 32000 }[rate] >> (version == 3 ? 0 : version == 2 ? 1 : 2);
            int bits = 1000 * Rates[version == 3 ? layer - 1 : layer == 1 ? 3 : 4][speed];
            return layer == 1 ? (12 * bits / hz + pad) * 4 : (layer == 3 && version != 3 ? 72 : 144) * bits / hz + pad;
        }

        static bool Is(byte[] b, int at, string s)
        {
            for (int i = 0; i < s.Length; i++) if (b[at + i] != s[i]) return false;
            return true;
        }

        /// A short name that is safe in a message and as a file name.
        public static string Title(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "")
                if (!char.IsControl(c) && !char.IsSurrogate(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format && "|;~\\/:*?\"<>".IndexOf(c) < 0) sb.Append(c);
            string t = Regex.Replace(sb.ToString(), @"\s+", " ").Trim(' ', '.');
            if (t.Length > 24) t = t.Substring(0, 24).Trim(' ', '.');
            return t.Length == 0 ? "sound" : t;
        }

        public static string SizeText(long n) { return n < 1024 * 1024 ? Math.Max(1, (n + 512) / 1024) + " KB" : (n / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB"; }
    }

    public class SoundFile
    {
        public SoundRef Ref;
        public string Path;
        public string Name { get { return System.IO.Path.GetFileName(Path); } }
    }

    /// The "sounds" folder: copies of your own sounds, and the ones accepted from friends.
    public class Library
    {
        const int MaxFiles = 300;
        public readonly string Folder;
        readonly object gate = new object();
        readonly Dictionary<string, SoundFile> all = new Dictionary<string, SoundFile>();

        public Library(string folder) { Folder = folder; }

        /// Looks through the folder; also finds files someone put there by hand.
        public void Load()
        {
            try
            {
                if (!Directory.Exists(Folder)) return;
                foreach (string f in Directory.GetFiles(Folder).Take(MaxFiles)) Look(f);
            }
            catch { }
        }

        /// One file of the folder; null if it isn't a sound.
        public SoundFile Look(string path)
        {
            try
            {
                lock (gate) { var known = all.Values.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)); if (known != null && File.Exists(path)) return known; }
                return Remember(Read(path), path);
            }
            catch { return null; }
        }

        /// Files of the folder carry a piece of their fingerprint in the name: "air horn (12ab34cd).mp3".
        static string TitleOf(string path) { return SoundFormat.Title(Regex.Replace(Path.GetFileNameWithoutExtension(path), @" \([0-9a-f]{8}\)$", "")); }

        SoundFile Remember(byte[] b, string path)
        {
            string ext = SoundFormat.Of(b);
            if (ext == null) return null;
            var s = new SoundFile { Path = path, Ref = new SoundRef { Hash = SoundFormat.Hash(b), Ext = ext, Size = b.Length, Title = TitleOf(path) } };
            lock (gate)
            {
                SoundFile old;
                if (all.TryGetValue(s.Ref.Hash, out old) && File.Exists(old.Path)) return old;
                all[s.Ref.Hash] = s;
            }
            return s;
        }

        static byte[] Read(string path)
        {
            var i = new FileInfo(path);
            if (!i.Exists) throw new InvalidDataException("That file isn't there.");
            if (i.Length > SoundFormat.MaxSize) throw new InvalidDataException("Too big: " + SoundFormat.SizeText(i.Length) + ". The most is " + SoundFormat.SizeText(SoundFormat.MaxSize) + ".");
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var b = new byte[i.Length];
                int at = 0, n;
                while (at < b.Length && (n = f.Read(b, at, b.Length - at)) > 0) at += n;
                if (at != b.Length) throw new InvalidDataException("That file couldn't be read.");
                return b;
            }
        }

        /// Describes a file anywhere, without copying it. Throws with a reason if it can't be shared.
        public static SoundFile Describe(string path)
        {
            byte[] b = Read(path);
            string ext = SoundFormat.Of(b);
            if (ext == null) throw new InvalidDataException("Only mp3 and wav work here.");
            return new SoundFile { Path = path, Ref = new SoundRef { Hash = SoundFormat.Hash(b), Ext = ext, Size = b.Length, Title = TitleOf(path) } };
        }

        /// Copies a file into the folder, as mp3 or wav, so it still works when the original is moved or deleted.
        public SoundFile Add(string path)
        {
            var i = new FileInfo(path);
            if (!i.Exists) throw new InvalidDataException("That file isn't there.");
            byte[] b = i.Length <= SoundFormat.MaxSize ? Read(path) : null;
            if (SoundFormat.Of(b) == null) b = Converter.Convert(path); // another kind, or too big as it is
            return Keep(b, new SoundRef { Hash = SoundFormat.Hash(b), Ext = SoundFormat.Of(b), Size = b.Length, Title = TitleOf(path) });
        }

        /// A recording: a short one as wav, a longer one as mp3, so friends get it quickly. Without a name it gets a number.
        public SoundFile AddRecorded(Pcm s, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                lock (gate) { int n = 1; while (all.Values.Any(x => x.Ref.Title == "recording " + n)) n++; name = "recording " + n; }
            byte[] b = s.ToWav();
            if (b.Length > Converter.WavUpTo)
            {
                string temp = Path.Combine(Path.GetTempPath(), "PartySoundboard " + Guid.NewGuid().ToString("N") + ".wav");
                try { File.WriteAllBytes(temp, b); b = Converter.Convert(temp); }
                catch (InvalidDataException) { if (b.Length > SoundFormat.MaxSize) throw; } // no mp3 on this PC: wav will do while it is small enough
                finally { try { File.Delete(temp); } catch { } }
            }
            return Keep(b, new SoundRef { Hash = SoundFormat.Hash(b), Ext = SoundFormat.Of(b), Size = b.Length, Title = SoundFormat.Title(name) });
        }

        /// The sound that comes with the program, as a file of the folder.
        public SoundFile Default()
        {
            var known = Find(Sound.DefaultHash);
            if (known != null) return known;
            byte[] b = Sound.Default();
            return Keep(b, new SoundRef { Hash = Sound.DefaultHash, Ext = "wav", Size = b.Length, Title = "scoreboard" });
        }

        /// A file from a friend: kept only if it is exactly what was announced.
        public SoundFile AddReceived(byte[] b, SoundRef r)
        {
            if (b == null || b.Length != r.Size || SoundFormat.Hash(b) != r.Hash || SoundFormat.Of(b) != r.Ext) return null;
            return Keep(b, r);
        }

        SoundFile Keep(byte[] b, SoundRef r)
        {
            var known = Find(r.Hash);
            if (known != null) return known;
            Directory.CreateDirectory(Folder);
            string path = Path.Combine(Folder, r.Title + " (" + r.Hash.Substring(0, 8) + ")." + r.Ext), part = path + ".part";
            File.WriteAllBytes(part, b);
            if (File.Exists(path)) File.Delete(path);
            File.Move(part, path);
            var s = new SoundFile { Path = path, Ref = r };
            lock (gate) all[r.Hash] = s;
            return s;
        }

        public SoundFile Find(string hash)
        {
            lock (gate)
            {
                SoundFile s;
                if (!all.TryGetValue(hash, out s)) return null;
                if (File.Exists(s.Path)) return s;
                all.Remove(hash);
                return null;
            }
        }

        public byte[] Bytes(string path)
        {
            try { return Read(path); } catch { return null; }
        }
    }

    /// Records with the microphone Windows uses by default. It is open only from Start to Stop. Call it from the window's
    /// thread, and Take many times a second while it records: the buffers hold one second.
    public sealed class Recorder : IDisposable
    {
        public const int Rate = 44100, MaxSeconds = 120;
        const int Buffers = 10, Bytes = Rate / 10 * 2; // a tenth of a second each

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct WaveFormat { public ushort Tag, Channels; public uint PerSecond, BytesPerSecond; public ushort Align, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)]
        struct WaveHeader { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }

        [DllImport("winmm.dll")]
        static extern int waveInOpen(out IntPtr h, uint device, ref WaveFormat f, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")]
        static extern int waveInPrepareHeader(IntPtr h, IntPtr header, int size);
        [DllImport("winmm.dll")]
        static extern int waveInUnprepareHeader(IntPtr h, IntPtr header, int size);
        [DllImport("winmm.dll")]
        static extern int waveInAddBuffer(IntPtr h, IntPtr header, int size);
        [DllImport("winmm.dll")]
        static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")]
        static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")]
        static extern int waveInClose(IntPtr h);

        static readonly int HeaderSize = Marshal.SizeOf(typeof(WaveHeader));
        readonly IntPtr[] buffers = new IntPtr[Buffers]; // each a header with its samples behind it
        readonly List<short> samples = new List<short>();
        IntPtr mic;
        /// Tests: records nothing, but as if there were a microphone.
        public static bool Pretend;
        bool pretends;
        int next;
        DateTime heard; // when something last arrived

        public bool On { get { return pretends || mic != IntPtr.Zero; } }
        public double Seconds { get { return samples.Count / (double)Rate; } }
        /// The loudest of the last tenth of a second, 0 to 1.
        public double Level { get; private set; }
        /// The microphone went away while it recorded, like one that was unplugged.
        public bool Lost { get; private set; }

        /// Null if it records, otherwise why not.
        public string Start()
        {
            Stop();
            samples.Clear();
            Level = 0;
            Lost = false;
            next = 0;
            heard = DateTime.UtcNow;
            if (Pretend) { pretends = true; return null; }
            var f = new WaveFormat { Tag = 1, Channels = 1, PerSecond = Rate, BytesPerSecond = Rate * 2, Align = 2, Bits = 16 };
            int e = waveInOpen(out mic, 0xFFFFFFFF, ref f, IntPtr.Zero, IntPtr.Zero, 0); // the default one
            if (e != 0) { mic = IntPtr.Zero; return Why(e); }
            for (int i = 0; i < Buffers && e == 0; i++)
            {
                buffers[i] = Marshal.AllocHGlobal(HeaderSize + Bytes);
                Marshal.StructureToPtr(new WaveHeader { Data = buffers[i] + HeaderSize, Length = Bytes }, buffers[i], false);
                e = waveInPrepareHeader(mic, buffers[i], HeaderSize);
                if (e == 0) e = waveInAddBuffer(mic, buffers[i], HeaderSize);
            }
            if (e == 0) e = waveInStart(mic);
            if (e == 0) return null;
            Stop();
            return Why(e);
        }

        static string Why(int error)
        {
            if (error == 2 || error == 6) return "No microphone was found. Plug one in, or turn it on in Windows' sound settings.";
            if (error == 4) return "Another program keeps the microphone for itself.";
            return "The microphone didn't start (error " + error + "). Does Windows let desktop apps use it?";
        }

        /// Collects what was recorded since the last time.
        public void Take()
        {
            if (pretends) return;
            for (int n = 0; n < Buffers && On && !Lost; n++)
            {
                if (!Collect()) break;
                if (waveInAddBuffer(mic, buffers[next], HeaderSize) != 0) Lost = true;
                next = (next + 1) % Buffers;
            }
            if (On && (DateTime.UtcNow - heard).TotalSeconds > 3) Lost = true; // some just stop sending
        }

        /// The next buffer, if Windows is done with it.
        bool Collect()
        {
            var b = (WaveHeader)Marshal.PtrToStructure(buffers[next], typeof(WaveHeader));
            if ((b.Flags & 1) == 0) return false;
            var s = new short[Math.Min(b.Recorded, (uint)Bytes) / 2];
            Marshal.Copy(b.Data, s, 0, s.Length);
            samples.AddRange(s);
            if (s.Length > 0) heard = DateTime.UtcNow;
            int most = 0;
            foreach (short x in s) most = Math.Max(most, Math.Abs((int)x));
            Level = most / 32768.0;
            return true;
        }

        /// Closes the microphone. Everything it recorded; nothing if it didn't.
        public short[] Stop()
        {
            if (!On || pretends) { pretends = false; return new short[0]; }
            waveInReset(mic); // hands back every buffer, also the one it was filling
            for (int i = 0; i < Buffers; i++)
            {
                if (buffers[next] != IntPtr.Zero && !Lost) Collect();
                next = (next + 1) % Buffers;
            }
            for (int i = 0; i < Buffers; i++)
            {
                if (buffers[i] == IntPtr.Zero) continue;
                waveInUnprepareHeader(mic, buffers[i], HeaderSize);
                Marshal.FreeHGlobal(buffers[i]);
                buffers[i] = IntPtr.Zero;
            }
            waveInClose(mic);
            mic = IntPtr.Zero;
            Level = 0;
            var all = samples.ToArray();
            samples.Clear();
            return all;
        }

        public void Dispose() { Stop(); }

        /// Without the quiet at both ends, so it starts right when its key is pressed. Nothing if it is all quiet.
        public static short[] Trim(short[] s)
        {
            const int Step = Rate / 100, Before = 5, After = 20, Fade = Rate / 200; // steps of 10 ms: 50 ms stay before it, 200 ms after it
            var loud = new int[s.Length / Step];
            for (int i = 0; i < loud.Length; i++)
                for (int k = 0; k < Step; k++) loud[i] = Math.Max(loud[i], Math.Abs((int)s[i * Step + k]));
            int most = loud.Length == 0 ? 0 : loud.Max(), quiet = Math.Max(80, most / 32);
            if (most < 100) return new short[0]; // 50 dB below the loudest there is: only noise, or a microphone that is off
            int from = Math.Max(0, Array.FindIndex(loud, x => x >= quiet) - Before) * Step;
            int last = Array.FindLastIndex(loud, x => x >= quiet) + 1 + After, to = last >= loud.Length ? s.Length : last * Step;
            var cut = new short[to - from];
            Array.Copy(s, from, cut, 0, cut.Length);
            // no click where it was cut
            for (int i = 0; i < Fade && i < cut.Length; i++)
            {
                cut[i] = (short)(cut[i] * i / Fade);
                cut[cut.Length - 1 - i] = (short)(cut[cut.Length - 1 - i] * i / Fade);
            }
            return cut;
        }
    }

    /// Plays sounds through Windows' own player (MCI). One at a time: a new one always ends the one before.
    /// Call it from the window's thread.
    public static class Sound
    {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern int mciSendStringW(string command, StringBuilder ret, int retLen, IntPtr callback);

        const int MaxOpen = 16; // kept open, so they start at once
        class Opened { public string Key, Value, Stamp; } // path, name in MCI, size and time of the file
        static readonly List<Opened> open = new List<Opened>(); // last used at the end
        static int next;
        static string now; // MCI's name of the one that plays

        static int Mci(string cmd) { return mciSendStringW(cmd, null, 0, IntPtr.Zero); }

        static string StampOf(string path)
        {
            try { var i = new FileInfo(path); return i.Length + "|" + i.LastWriteTimeUtc.Ticks; } catch { return ""; }
        }

        static string Open(string path, out int error)
        {
            error = 0;
            string stamp = StampOf(path);
            int i = open.FindIndex(x => string.Equals(x.Key, path, StringComparison.OrdinalIgnoreCase));
            if (i >= 0 && open[i].Stamp != stamp) { CloseAt(i); i = -1; } // another file under the same name
            if (i >= 0)
            {
                var e = open[i];
                open.RemoveAt(i);
                open.Add(e);
                return e.Value;
            }
            string name = "party" + ++next;
            error = Mci("open \"" + path + "\" type mpegvideo alias " + name);
            if (error != 0) return null;
            open.Add(new Opened { Key = path, Value = name, Stamp = stamp });
            while (open.Count > MaxOpen) CloseAt(open[0].Value == now ? 1 : 0);
            return name;
        }

        static void CloseAt(int i)
        {
            if (open[i].Value == now) now = null;
            Mci("close " + open[i].Value);
            open.RemoveAt(i);
        }

        /// Opens it ahead of time, so the first press is as quick as the others.
        public static void Prepare(string path)
        {
            int e;
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) Open(path, out e);
        }

        /// Null if it plays, otherwise why not.
        public static string Play(string path, int volume)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "The sound file is missing. Pick it again.";
            int e;
            string name = Open(path, out e);
            if (name == null) return "Windows can't play this file (error " + e + "). Try an mp3 or wav.";
            if (now != null && now != name) Mci("stop " + now);
            now = name;
            SetVolume(volume);
            int r = Mci("play " + name + " from 0");
            return r == 0 ? null : "Windows can't play this file (error " + r + ").";
        }

        /// 0 to 100; also changes a sound that is playing right now.
        public static void SetVolume(int volume)
        {
            if (now != null) Mci("setaudio " + now + " volume to " + Math.Max(0, Math.Min(100, volume)) * 10);
        }

        public static string Mode() { return Ask("mode"); }
        public static string Ask(string what) { return now == null ? "" : Ask(now, what); }

        static string Ask(string name, string what)
        {
            var sb = new StringBuilder(128);
            mciSendStringW("status " + name + " " + what, sb, 128, IntPtr.Zero);
            return sb.ToString();
        }

        /// For the checks: never more than one.
        public static int Playing() { return open.Count(x => Ask(x.Value, "mode") == "playing"); }
        public static string Current { get { return open.Where(x => x.Value == now).Select(x => x.Key).FirstOrDefault(); } }

        public static void Close(string path)
        {
            int i = open.FindIndex(x => string.Equals(x.Key, path, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) CloseAt(i);
        }

        public static void Close() { while (open.Count > 0) CloseAt(open.Count - 1); }

        // the chime that came with TabSound before v1.2
        const string OldChime = "09ca4b0b488b4d2bc4de223df8c29da3835b5cbeb21113ffc6b835af06ec27d5";

        public static bool IsOldChime(string path)
        {
            try
            {
                if (new FileInfo(path).Length != 48554) return false;
                using (var sha = SHA256.Create()) return Room.Hex(sha.ComputeHash(File.ReadAllBytes(path))) == OldChime;
            }
            catch { return false; }
        }

        public static byte[] Default()
        {
            using (var s = typeof(Sound).Assembly.GetManifestResourceStream("sound.wav"))
            {
                var m = new MemoryStream();
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        static string defaultHash;
        /// Everyone has the sound that comes with the program: nothing to share.
        public static string DefaultHash { get { return defaultHash ?? (defaultHash = SoundFormat.Hash(Default())); } }

        /// The sound that comes with PartySoundboard, so it works before anyone picks one.
        public static void WriteDefault(string path) { File.WriteAllBytes(path, Default()); }
    }
}

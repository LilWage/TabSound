// The sound files: which ones are allowed, where they are kept, and playing them.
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
                while (at + 24 <= b.Length)
                {
                    uint len = BitConverter.ToUInt32(b, (int)at + 4);
                    if (Is(b, (int)at, "fmt "))
                    {
                        int tag = BitConverter.ToUInt16(b, (int)at + 8);
                        return tag == 1 || tag == 3 || tag == 0xFFFE ? "wav" : null; // plain samples only
                    }
                    at += 8 + (long)len + (len & 1);
                }
                return null;
            }
            if (Is(b, 0, "ID3") || (b[0] == 0xFF && (b[1] & 0xE0) == 0xE0 && (b[1] & 0x06) != 0 && (b[1] & 0x18) != 0x08)) return "mp3";
            return null;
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

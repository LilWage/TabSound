// More checks: keys, sound files, sharing, and that nothing in the windows moves.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PartySoundboard
{
    static partial class Tests
    {
        static string Temp(string name)
        {
            string d = Path.Combine(Path.GetTempPath(), "partysoundboard " + name + " " + System.Diagnostics.Process.GetCurrentProcess().Id);
            if (Directory.Exists(d)) Directory.Delete(d, true);
            Directory.CreateDirectory(d);
            return d;
        }

        /// A real little wav file.
        static byte[] Tone(int hz, int ms)
        {
            int n = 8000 * ms / 1000;
            var m = new MemoryStream(); var w = new BinaryWriter(m);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(8000); w.Write(16000); w.Write((short)2); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
            for (int i = 0; i < n; i++) w.Write((short)(8000 * Math.Sin(2 * Math.PI * hz * i / 8000)));
            return m.ToArray();
        }

        /// Recording, as far as it goes without a microphone.
        static void RecordChecks()
        {
            const int R = Recorder.Rate; var rnd = new Random(3);
            Func<double, int, short[]> tone = (loud, ms) => Enumerable.Range(0, R / 1000 * ms).Select(i => (short)(loud * Math.Sin(2 * Math.PI * 441 * i / R))).ToArray();
            Func<int, short[]> hush = ms => Enumerable.Range(0, R / 1000 * ms).Select(_ => (short)rnd.Next(-40, 41)).ToArray();
            foreach (var q in new[] { new short[0], new short[7], new short[R], hush(2000) }) Ok("nothing to hear in " + q.Length, Recorder.Trim(q).Length == 0);
            var cut = Recorder.Trim(hush(1500).Concat(tone(8000, 500)).Concat(hush(1200)).ToArray()); double took = cut.Length * 1000.0 / R;
            Ok("the quiet at both ends goes: " + took + " ms", took >= 740 && took <= 770 && cut.Max() > 7900); Ok("without a click", cut[0] == 0 && cut[cut.Length - 1] == 0);
            var whole = tone(8000, 1000); Ok("all sound: stays whole", Recorder.Trim(whole).Length == whole.Length);
            var pause = tone(8000, 300).Concat(hush(900)).Concat(tone(1000, 300)).ToArray(); Ok("a pause and a quieter end stay", Recorder.Trim(pause).Length == pause.Length);
            Ok("a quiet microphone works too", Recorder.Trim(tone(300, 500)).Length > 0);

            // the grey words in the box for its name: the middle of the box, with and without them. In an open window: elsewhere
            // Windows may leave out what is typed
            Func<string, string, int[]> inside = (hint, typed) =>
            {
                using (var open = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, ClientSize = new Size(230, 32) }) using (var q = new Field(0, 0, 230, 32) { Hint = hint }) using (var pic = new Bitmap(230, 32, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    open.Controls.Add(q); open.Show(); q.Box.Text = typed; PumpFor(30); q.DrawToBitmap(pic, new Rectangle(0, 0, 230, 32)); return Enumerable.Range(0, 200 * 20).Select(i => pic.GetPixel(15 + i % 200, 6 + i / 200).ToArgb()).ToArray();
                }
            };
            int black = Look.Bg.ToArgb(), grey = inside("Name it", "").Count(x => x != black); Ok("the hint shows while nothing is typed: " + grey, grey > 30 && inside("", "").All(x => x == black));
            int[] with = inside("Name it", "horn"), without = inside("", "horn"); int lit = without.Count(x => x != black), other = with.Zip(without, (x, y) => x != y).Count(x => x);
            Ok("and goes when something is: " + lit + " lit, " + other + " differ", lit > 30 && other == 0);
            // how loud it is, at every scale: a tenth of the loudest is 20 dB less, so three fifths of the bar
            foreach (float k in Scales) using (var p = new Panel { Size = new Size(230, 4) }) using (var m = new Meter(0, 0, 230) { BackColor = Look.Card })
            {
                p.Controls.Add(m); Look.Rescale(p, k);
                using (var pic = new Bitmap(m.Width, m.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    Func<double, int> full = v => { m.Level = 0; m.Level = v; m.DrawToBitmap(pic, new Rectangle(Point.Empty, pic.Size)); return Enumerable.Range(0, 100).Count(i => !Near(pic.GetPixel(i * (pic.Width - 1) / 99, pic.Height / 2), Look.Box)); };
                    int none = full(0), some = full(.1), most = full(1); Ok("loudness at " + k + ": " + none + " " + some + " " + most, pic.Width == Look.Px(230) && none <= 4 && Math.Abs(some - 60) <= 4 && most == 100);
                }
            }
            Look.Rescale(new Panel(), 1);

            string dir = Temp("record"); var lib = new Library(Path.Combine(dir, "sounds")); Func<short[], Pcm> pcm = s => new Pcm { Rate = R, Channels = 1, Samples = s };
            var a = lib.AddRecorded(pcm(whole), ""); var b = lib.AddRecorded(pcm(cut), "  "); var c = lib.AddRecorded(pcm(pause), "Air: horn?");
            Ok("names: " + a.Ref.Title + ", " + b.Ref.Title + ", " + c.Ref.Title, a.Ref.Title == "recording 1" && b.Ref.Title == "recording 2" && c.Ref.Title == "Air horn");
            Ok("a wav friends can have", a.Ref.Ext == "wav" && File.ReadAllBytes(a.Path).Length == 44 + whole.Length * 2 && SoundRef.Parse(a.Ref.Pack()) != null);
            var far = lib.AddRecorded(pcm(tone(8000, 8000)), "long"); Ok("a long one: " + far.Ref.Ext + " " + far.Ref.Size, far.Ref.Size <= SoundFormat.MaxSize && (far.Ref.Ext == "mp3" || !Converter.HasWindowsDecoders));
            Directory.Delete(dir, true);

            using (var rec = new Recorder())
            {
                Ok("nothing before the start", !rec.On && rec.Stop().Length == 0); rec.Take();
                string why = rec.Start(); if (why != null) Console.WriteLine("  " + why);
                if (why == null) { Thread.Sleep(400); rec.Take(); Ok("records", rec.On && rec.Seconds > .1 && rec.Stop().Length > R / 10 && !rec.On); }
                else Ok("says why it can't record", why.Length > 20 && !rec.On && rec.Stop().Length == 0);
            }
        }

        static void KeyChecks()
        {
            foreach (var c in new[] { new Combo(1, 0x31), new Combo(2, 0x70), new Combo(4, 0x47), new Combo(7, 0x65), new Combo(0, 0x74), new Combo(0, 0x61), new Combo(2, 0x46) })
                Ok("key fine " + c.Name, c.Problem() == null && Combo.Load(c.Save()).Equals(c));
            foreach (var c in new[] { new Combo(0, 0x41), new Combo(0, 0x31), new Combo(0, 9), new Combo(2, 9), new Combo(4, 9), new Combo(1, 9), new Combo(4, 0x73), new Combo(1, 'C'), new Combo(1, 'V'), new Combo(5, 0x2E), new Combo(1, 0x11), new Combo(1, 0x1B), new Combo(9, 0x31), new Combo(0, 0) })
                Ok("key refused " + c.Mods + "." + c.Vk, c.Problem() != null && Combo.Load(c.Save()).IsNone);
            foreach (var s in new[] { null, "", ".", "1", "1.2.3", "x.49", "-1.49", "99.49", "1.999", "1.0" }) Ok("not a key: " + s, Combo.Load(s).IsNone);
            Ok("names", new Combo(1, 0x31).Name == "Ctrl+1" && new Combo(6, 0x6B).Name == "Shift+Alt+Num +" && new Combo(0, 0x7B).Name == "F12");

            var now = new DateTime(2026, 1, 1); var t = new Trigger();
            Combo c1 = new Combo(1, 0x31), s1 = new Combo(2, 0x31), f5 = new Combo(0, 0x74), pad = new Combo(2, 0x61);
            t.Watch(new[] { Combo.Tab, c1, s1, f5, pad, new Combo() });
            Func<int, bool, int, Combo> at = (vk, up, mods) => { now = now.AddSeconds(1); return t.Press(vk, up, mods, now); };
            at(0x11, false, 1); Ok("ctrl+1", at(0x31, false, 1).Equals(c1));
            Ok("held down", at(0x31, false, 1).IsNone && at(0x31, false, 1).IsNone);
            at(0x31, true, 1); at(0x11, true, 0); at(0x10, false, 2); Ok("shift+1", at(0x31, false, 2).Equals(s1)); at(0x31, true, 2); at(0x10, true, 0);
            Ok("1 alone is nothing", at(0x31, false, 0).IsNone); at(0x31, true, 0);
            at(0x11, false, 1); at(0x10, false, 3); Ok("ctrl+shift+1 is nothing", at(0x31, false, 3).IsNone); at(0x31, true, 3); at(0x10, true, 1); at(0x11, true, 0);
            Ok("tab", at(9, false, 0).Equals(Combo.Tab)); at(9, true, 0);
            at(0x12, false, 4); Ok("alt+tab is nothing", at(9, false, 4).IsNone); at(9, true, 4); at(0x12, true, 0);
            Ok("F5 alone", at(0x74, false, 0).Equals(f5)); at(0x74, true, 0);
            Ok("F5 with the Windows key is nothing", at(0x74, false, 8).IsNone); at(0x74, true, 0);
            Ok("a letter is nothing", at(0x41, false, 0).IsNone && at(0x41, false, 1).IsNone);
            // ctrl pressed and let go before we got round to it
            now = now.AddSeconds(5); t.Press(0x11, false, 0, now); Ok("late ctrl+1", t.Press(0x31, false, 0, now).Equals(c1)); t.Press(0x11, true, 0, now); t.Press(0x31, true, 0, now);
            now = now.AddSeconds(5); Ok("two keys", t.Press(0x31, false, 1, now).Equals(c1) && t.Press(0x74, false, 0, now.AddSeconds(0.2)).IsNone); t.Press(0x74, true, 0, now); Ok("a moment later", t.Press(0x74, false, 0, now.AddSeconds(0.5)).Equals(f5));

            // shift and the number pad: the keyboard pretends that shift is let go and End is pressed
            Func<int, int, byte[]> raw = (vk, flags) => { var b = new byte[RawKeys.Header + 16]; b[0] = 1; b[RawKeys.Header + 2] = (byte)flags; b[RawKeys.Header + 6] = (byte)vk; return b; };
            int k; bool u;
            Ok("pad 1 with shift", RawKeys.Parse(raw(0x23, 0), out k, out u) && k == 0x61);
            Ok("the real End", RawKeys.Parse(raw(0x23, 2), out k, out u) && k == 0x23);
            Ok("pretended keys", !RawKeys.Parse(raw(0x10, 3), out k, out u) && !RawKeys.Parse(raw(0xFF, 0), out k, out u) && RawKeys.Parse(raw(0x10, 1), out k, out u));
        }

        static void FileChecks()
        {
            byte[] wav = Tone(440, 300);
            Ok("wav", SoundFormat.Of(wav) == "wav");
            var odd = (byte[])wav.Clone(); odd[20] = 0x55; Ok("wav with something else inside", SoundFormat.Of(odd) == null);
            Func<string, byte[]> fake = s => Encoding.ASCII.GetBytes(s).Concat(new byte[100]).ToArray();
            byte[] piece = new byte[] { 0xFF, 0xFB, 0x90, 0 }.Concat(new byte[413]).ToArray(), song = piece.Concat(piece).Concat(piece).Concat(piece).ToArray(); // 128 kbit/s, 44.1 kHz: 417 bytes each
            Func<int, byte[]> notes = n => new byte[] { (byte)'I', (byte)'D', (byte)'3', 3, 0, 0, 0, 0, (byte)(n >> 7), (byte)(n & 127) }.Concat(Enumerable.Repeat((byte)7, n)).ToArray();
            Ok("mp3", SoundFormat.Of(song) == "mp3"); Ok("mp3 with notes about the song", SoundFormat.Of(notes(300).Concat(song).ToArray()) == "mp3" && SoundFormat.Of(notes(300).Concat(notes(20)).Concat(new byte[2000]).Concat(song).ToArray()) == "mp3");
            var low = new byte[] { 0xFF, 0xF3, 0x40, 0xC0 }.Concat(new byte[100]).ToArray(); Ok("mp3 at 22 kHz", SoundFormat.Of(low.Concat(low).Concat(low).ToArray()) == "mp3");
            Ok("only looks like mp3", SoundFormat.Of(fake("ID3")) == null && SoundFormat.Of(piece) == null && SoundFormat.Of(new byte[10].Concat(song).ToArray()) == null && SoundFormat.Of(notes(300).Concat(new byte[9000]).ToArray()) == null && SoundFormat.Of(new byte[] { (byte)'I', (byte)'D', (byte)'3', 3, 0, 0, 127, 127, 127, 127 }.Concat(song).ToArray()) == null);
            Func<int, int, byte[]> wide = (tag, tail) => Encoding.ASCII.GetBytes("RIFF....WAVEfmt ").Concat(BitConverter.GetBytes(40)).Concat(new byte[] { 0xFE, 0xFF, 1, 0, 0x44, 0xAC, 0, 0, 0x88, 0x58, 1, 0, 2, 0, 16, 0, 22, 0, 16, 0, 4, 0, 0, 0, (byte)tag, 0, 0, 0, 0, 0, 0x10, 0, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, (byte)tail }).Concat(Encoding.ASCII.GetBytes("data")).Concat(BitConverter.GetBytes(200)).Concat(new byte[200]).ToArray();
            Ok("wav, spelled out: samples or not", SoundFormat.Of(wide(1, 0x71)) == "wav" && SoundFormat.Of(wide(3, 0x71)) == "wav" && SoundFormat.Of(wide(0x55, 0x71)) == null && SoundFormat.Of(wide(1, 0x72)) == null);
            Ok("wav that says it twice", SoundFormat.Of(wav.Take(36).Concat(wav.Skip(12).Take(24)).Concat(wav.Skip(36)).ToArray()) == null); var none = (byte[])wav.Clone(); none[22] = 0; Ok("wav without channels", SoundFormat.Of(none) == null);
            Ok("m4a: Windows' player can't", SoundFormat.Of(fake("\0\0\0\u0020ftypM4A ")) == null);
            foreach (var s in new[] { "MZ", "PK", "<html>", "#EXTM3U\nhttp://x", "RIFF....AVI ", "OggS", "[playlist]" }) Ok("not a sound: " + s.Substring(0, 2), SoundFormat.Of(fake(s)) == null);
            Ok("not a sound: wma", SoundFormat.Of(new byte[] { 0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11 }.Concat(new byte[100]).ToArray()) == null && SoundFormat.Of(new byte[3]) == null && SoundFormat.Of(null) == null);
            for (int n = 0; n < 64; n++) { var cut = wav.Take(n).ToArray(); try { SoundFormat.Of(cut); } catch (Exception) { Ok("cut off at " + n, false); } }
            var endless = fake("RIFF....WAVEjunk"); endless[16] = endless[17] = endless[18] = endless[19] = 0xFF; Ok("broken wav", SoundFormat.Of(endless) == null);

            foreach (var q in new[] { new[] { "air horn", "air horn" }, new[] { "..\\..\\evil", "evil" }, new[] { "a|b;c~d/e:f*g?h\"i<j>k", "abcdefghijk" }, new[] { "", "sound" }, new[] { " . ", "sound" }, new[] { "x\u202Egpj.exe\r\n", "xgpj.exe" }, new[] { new string('w', 60), new string('w', 24) } })
                Ok("title " + q[0].Length, SoundFormat.Title(q[0]) == q[1]);
            var r = new SoundRef { Hash = SoundFormat.Hash(wav), Ext = "wav", Size = wav.Length, Title = "Zoë 1" };
            var back = SoundRef.Parse(r.Pack()); Ok("told and understood", back != null && back.Hash == r.Hash && back.Size == r.Size && back.Ext == r.Ext && back.Title == r.Title);
            string h = r.Hash;
            foreach (var s in new[] { null, "", "x", h + "~5~wav", h + "~5~wav~a~b", h + "~0~wav~a", h + "~-5~wav~a", h + "~99999999~wav~a", h + "~5~exe~a", h + "~5~../wav~a", h.ToUpper() + "x~5~wav~a", h.Substring(1) + "~5~wav~a" }) Ok("odd sound: " + s, SoundRef.Parse(s) == null);
            Ok("a long list is cut", SoundRef.ParseAll(string.Join(";", Enumerable.Range(0, 500).Select(i => i.ToString("x20") + "~5~wav~a"))).Length == 16);
            Ok("the same twice", SoundRef.ParseAll(r.Pack() + ";" + r.Pack() + ";;x").Length == 1);

            string dir = Temp("files"), sounds = Path.Combine(dir, "sounds"), mine = Path.Combine(dir, "air horn.txt.wav");
            var lib = new Library(sounds); File.WriteAllBytes(mine, wav);
            var a = lib.Add(mine); File.Delete(mine);
            Ok("a copy is kept", File.Exists(a.Path) && a.Ref.Title == "air horn.txt" && Path.GetDirectoryName(a.Path) == sounds && lib.Find(a.Ref.Hash) == a && lib.Bytes(a.Path).SequenceEqual(wav));
            var again = new Library(sounds); again.Load(); var f = again.Find(a.Ref.Hash); Ok("found again", f != null && f.Ref.Title == "air horn.txt" && f.Ref.Pack() == a.Ref.Pack());
            string big = Path.Combine(dir, "big.wav"); File.WriteAllBytes(big, Tone(440, 130000)); string why = null; try { lib.Add(big); } catch (InvalidDataException ex) { why = ex.Message; } Ok("too big: " + why, why != null && why == (Converter.HasWindowsDecoders ? "Too long: 2:10. The most is 2:00." : "Windows can't convert that here. Use mp3 or wav."));
            string txt = Path.Combine(dir, "t.mp3"); File.WriteAllText(txt, new string('x', 500)); why = null; try { lib.Add(txt); } catch (InvalidDataException ex) { why = ex.Message; } Ok("not a sound: " + why, why != null);
            File.WriteAllText(Path.Combine(sounds, "notes.txt"), "hello"); File.WriteAllBytes(Path.Combine(sounds, "by hand.wav"), Tone(300, 100)); var third = new Library(sounds); third.Load(); Ok("files put there by hand", third.Find(SoundFormat.Hash(Tone(300, 100))) != null);
            byte[] other = Tone(600, 200); var want = new SoundRef { Hash = SoundFormat.Hash(other), Ext = "wav", Size = other.Length, Title = "..\\..\\x" };
            want = SoundRef.Parse(want.Pack());
            Ok("something else than announced", lib.AddReceived(wav, want) == null && lib.AddReceived(null, want) == null && lib.AddReceived(other, new SoundRef { Hash = want.Hash, Ext = "mp3", Size = other.Length, Title = "x" }) == null);
            var got = lib.AddReceived(other, want); Ok("stays in the folder", got != null && Path.GetDirectoryName(Path.GetFullPath(got.Path)) == sounds && Directory.GetFiles(dir).Length == 2);
            File.Delete(got.Path); Ok("deleted by hand", lib.Find(want.Hash) == null);
            Directory.Delete(dir, true);
        }

        /// One sound at a time, whatever is pressed.
        static void OneAtATime()
        {
            string dir = Temp("player"); var files = new List<string>();
            for (int i = 0; i < 20; i++) { files.Add(Path.Combine(dir, i + ".wav")); File.WriteAllBytes(files[i], Tone(200 + i * 30, 4000)); }
            bool one = true, right = true;
            for (int i = 0; i < 60; i++)
            {
                string f = files[(i * 7) % 20]; string e = Sound.Play(f, 0);
                if (e != null) { Ok("plays " + i + ": " + e, false); break; }
                one &= Sound.Playing() == 1; right &= Sound.Current == f;
            }
            Ok("only one sound at a time", one); Ok("always the newest", right);
            Sound.Play(files[3], 0); int at = int.Parse("0" + Sound.Ask("position")); Wait(() => int.Parse("0" + Sound.Ask("position")) > at + 200, 4000);
            Sound.Play(files[3], 0); Ok("the same one starts over", Sound.Playing() == 1 && int.Parse("0" + Sound.Ask("position")) < 200);
            var sw = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 10; i++) Sound.Play(files[i % 2 == 0 ? 3 : 10], 0); Console.WriteLine("  changing the sound takes " + sw.ElapsedMilliseconds / 10 + " ms");
            Sound.Close(files[3]); File.Delete(files[3]); Ok("a closed file can be deleted", !File.Exists(files[3]) && Sound.Play(files[3], 0) != null);
            Sound.Close(); Ok("nothing left playing", Sound.Playing() == 0); Directory.Delete(dir, true);
        }

        class Giver
        {
            public Box Box; public Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(); public List<KeyValuePair<SoundRef, byte[]>> Got = new List<KeyValuePair<SoundRef, byte[]>>();
            public Giver(string name, string relay, bool hidden)
            {
                Box = new Box(name, relay, true, hidden) { Loud = false }; Box.Net.StunServers = new string[0]; Box.Net.RetryMs = 1500;
                Box.Net.ReadMine = h => Files.ContainsKey(h) ? Files[h] : null;
                Box.Net.Arrived += (s, b) => { lock (Got) Got.Add(new KeyValuePair<SoundRef, byte[]>(s, b)); };
            }
            public Net Net { get { return Box.Net; } }
            public SoundRef Add(string title, byte[] b) { var r = new SoundRef { Hash = SoundFormat.Hash(b), Ext = "wav", Size = b.Length, Title = title }; Files[r.Hash] = b; return r; }
            public SoundRef[] From(string who) { var o = Net.Shared().FirstOrDefault(x => x.Name == who); return o == null ? new SoundRef[0] : o.Sounds; }
            public byte[] Has(SoundRef r) { lock (Got) return Got.Where(x => x.Key.Hash == r.Hash).Select(x => x.Value).LastOrDefault(); }
            public bool Failed(SoundRef r) { lock (Got) return Got.Any(x => x.Key.Hash == r.Hash && x.Value == null); }
            public string Id(string who) { return Net.Shared().First(x => x.Name == who).Id; }
        }

        static void ShareChecks()
        {
            var relay = new FakeRelay(); var room = new Room(Room.NewCode());
            var ann = new Giver("Ann", FakeRelay.Url, false); var ben = new Giver("Ben", FakeRelay.Url, false); var cy = new Giver("Cy", FakeRelay.Url, true);
            byte[] b1 = Tone(400, 2000), b2 = Tone(500, 3000), b3 = Tone(600, 1000), secret = Tone(700, 500);
            var s1 = ann.Add("air horn", b1); var s2 = ann.Add("bruh", b2); var s3 = ann.Add("late", b3); var hiddenOne = ann.Add("secret", secret);
            ann.Net.SetMine(new[] { s1, s2, null, s1 });
            foreach (var q in new[] { ann, ben, cy }) q.Net.Join(new Room(room.Code));
            Ok("share: everyone sees the sounds", Wait(() => ben.From("Ann").Length == 2 && cy.From("Ann").Length == 2, 20000) && ben.From("Ann")[0].Title == "air horn" && ben.From("Ann")[0].Size == b1.Length);
            Wait(() => ben.Net.Friends().Any(f => f.Name == "Ann" && f.Direct), 5000);
            Ok("share: nothing moves before Accept", relay.Uploads == 0 && relay.Fetched == 0);
            ben.Net.Want(s1, ben.Id("Ann")); Ok("share: arrives", Wait(() => ben.Has(s1) != null, 10000) && ben.Has(s1).SequenceEqual(b1));
            Ok("share: only to who accepted", cy.Got.Count == 0 && relay.Fetched == 1 && relay.Uploads == 1);
            Ok("share: the relay can't hear it", !relay.Stored.Any(x => Encoding.ASCII.GetString(x).Contains("RIFF") || Encoding.ASCII.GetString(x).Contains("WAVE")));
            cy.Net.Want(s1, cy.Id("Ann")); Ok("share: the second one needs no new upload", Wait(() => cy.Has(s1) != null, 10000) && relay.Uploads == 1);
            ben.Net.Want(s2, ben.Id("Ann")); cy.Net.Want(s2, cy.Id("Ann")); Ok("share: both at once, one upload: " + relay.Uploads, Wait(() => ben.Has(s2) != null && cy.Has(s2) != null, 10000) && relay.Uploads == 2);
            ann.Net.SetMine(new[] { s1, s2, s3 }); Ok("share: a new one is told", Wait(() => ben.From("Ann").Length == 3 && cy.From("Ann").Length == 3, 8000));

            // pressing them
            int bh = ben.Box.Count; ann.Net.Play(s2, true); Ok("share: friends know which one it is", Wait(() => ben.Box.Last != null && ben.Box.Last.Hash == s2.Hash && ben.Box.LastExtra && cy.Box.Last != null && cy.Box.Last.Hash == s2.Hash, 5000)); Thread.Sleep(450);
            ann.Net.Play(); Ok("share: Tab is still Tab", Wait(() => ben.Box.Count == bh + 2 && ben.Box.Last == null && !ben.Box.LastExtra, 5000)); Thread.Sleep(450);

            // someone in the room who plays dirty
            string annId = ann.Net.Id, bad = "00000000000000bb"; int up0 = relay.Uploads, fe0 = relay.Fetched;
            Func<string, string> box = t => Convert.ToBase64String(room.Seal(Encoding.UTF8.GetBytes(t)));
            Action<string> toAnn = t => ann.Net.FromRelay(room.Topic, box(t));
            toAnn("WANT|" + bad + "|Bad|" + Net.NowS() + "|" + annId + "|" + hiddenOne.Hash); // a file that isn't on a key
            toAnn("WANT|" + bad + "|Bad|" + (Net.NowS() - 900) + "|" + annId + "|" + s3.Hash);
            toAnn("WANT|" + bad + "|Bad|" + Net.NowS() + "|" + ben.Net.Id + "|" + s3.Hash);
            toAnn("WANT|" + bad + "|Bad|" + Net.NowS() + "|" + annId + "|..\\x,C:\\Windows,,"); toAnn("WANT|" + bad); toAnn("FILE|" + bad + "|x|y|z"); toAnn("SND|" + bad + "|x|1|" + Net.NowS() + "|nonsense");
            Thread.Sleep(600); Ok("dirty: nothing is handed out", relay.Uploads == up0);
            foreach (var url in new[] { "http://example.com/file/abcdef.bin", FakeRelay.Url + "/other/abcdef.bin", FakeRelay.Url + "/file/../../x.bin", FakeRelay.Url + "/file/a/b.bin", FakeRelay.Url + ".example.com/file/abcdef.bin", FakeRelay.Url + "/file/abc?x=1", FakeRelay.Url + "/file/", "file:///C:/x.wav", null })
                Ok("dirty address: " + url, !ben.Net.IsFile(url));
            Ok("a good address", ben.Net.IsFile(FakeRelay.Url + "/file/AbC123_x.bin"));
            ben.Net.FromRelay(room.Topic, box("FILE|" + bad + "|Bad|" + Net.NowS() + "|" + s3.Hash), "http://example.com/file/abcdef.bin"); ben.Net.FromRelay(room.Topic, box("FILE|" + bad + "|Bad|" + Net.NowS() + "|" + s3.Hash + "|" + relay.Put(room.Seal(Tone(999, 1000)))));
            Thread.Sleep(300); Ok("dirty: nobody fetches what wasn't accepted", relay.Fetched == fe0);
            ben.Net.Want(s3, ben.Id("Ann")); Ok("dirty: a wrong file is thrown away, the right one comes", Wait(() => ben.Has(s3) != null, 12000) && ben.Has(s3).SequenceEqual(b3) && !ben.Failed(s3));

            // the relay lost the file; the relay takes none; the owner is gone
            var s4 = ann.Add("again", Tone(800, 700)); ann.Net.SetMine(new[] { s1, s2, s3, s4 }); Wait(() => cy.From("Ann").Length == 4 && ben.From("Ann").Length == 4, 8000);
            ben.Net.Want(s4, ben.Id("Ann")); Wait(() => ben.Has(s4) != null, 10000); relay.Lose(); ann.Net.ForgetAge = 0; int up1 = relay.Uploads;
            cy.Net.Want(s4, cy.Id("Ann")); Ok("lost on the relay: sent again", Wait(() => cy.Has(s4) != null, 20000) && relay.Uploads > up1);
            var s5 = ann.Add("no room", Tone(900, 700)); ann.Net.SetMine(new[] { s5 }); Wait(() => ben.From("Ann").Length == 1, 8000); relay.Full = true; ann.Box.Said.Clear();
            ben.Net.Want(s5, ben.Id("Ann")); Ok("relay full: told on both sides", Wait(() => ben.Failed(s5) && ann.Box.Said.Any(x => x.StartsWith("The relay takes no more files")), 20000)); Ok("and it can be tried again", ben.Net.Waiting == 0);
            relay.Full = false; ben.Net.Want(s5, ben.Id("Ann")); Ok("which then works", Wait(() => ben.Has(s5) != null, 15000));
            cy.Net.Want(s5, cy.Id("Ann")); ann.Net.Leave(500); cy.Net.Leave(0); Ok("leaving ends it", cy.Net.Waiting == 0 && cy.Net.Shared().Count == 0);

            // long names, all keys full: older versions (up to 2048 letters) still understand who is there
            int longest = 0; Action<int> see = n => longest = Math.Max(longest, n); relay.OnMessage = see;
            ben.Net.Name = new string('\u4E16', 24); ben.Net.SetPicture(new string('a', 20), Picture.LargeRef(new string('b', 20), 10000000)); ben.Net.SetMine(Enumerable.Range(0, 12).Select(i => new SoundRef { Hash = i.ToString("x20"), Ext = "wav", Size = 1945000, Title = new string('\u4E16', 24) }));
            ann.Net.Join(new Room(room.Code)); Ok("longest message: " + longest, Wait(() => ann.Net.Shared().Any(o => o.Sounds.Length == 12), 15000) && longest > 1000 && longest <= 2048);
            foreach (var q in new[] { ann, ben, cy }) q.Net.Dispose(); relay.Stop();
        }

        // ---- pictures of people

        static byte[] Noise(int seed) { var b = new byte[Picture.Size]; new Random(seed).NextBytes(b); return b; }

        /// 200 by 100: red at the left, blue at the right. With a note how the phone was held, if turn isn't 0.
        static string Photo(string path, System.Drawing.Imaging.ImageFormat kind, int turn)
        {
            using (var pic = new Bitmap(200, 100))
            using (var g = Graphics.FromImage(pic))
            {
                g.Clear(Color.Red); g.FillRectangle(Brushes.Blue, 100, 0, 100, 100);
                if (turn > 0)
                {
                    var note = (System.Drawing.Imaging.PropertyItem)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(System.Drawing.Imaging.PropertyItem));
                    note.Id = 0x112; note.Type = 3; note.Len = 2; note.Value = new byte[] { (byte)turn, 0 }; pic.SetPropertyItem(note);
                }
                pic.Save(path, kind);
            }
            return path;
        }

        static string Hue(Bitmap pic, int x, int y) { Color c = pic.GetPixel(x, y); return c.R > 150 && c.B < 100 ? "red" : c.B > 150 && c.R < 100 ? "blue" : c.ToString(); }

        static void PictureChecks()
        {
            byte[] b = Noise(5);
            using (var pic = Picture.ToBitmap(b)) { Color c = pic.GetPixel(0, 0); Ok("a picture stays the same", pic.Width == 96 && pic.Height == 96 && Picture.ToBytes(pic).SequenceEqual(b) && c.B == b[0] && c.G == b[1] && c.R == b[2]); }
            foreach (int n in new[] { 0, Picture.Size - 1, Picture.Size + 1 }) { bool no = false; try { Picture.ToBitmap(new byte[n]); } catch (ArgumentException) { no = true; } Ok("not a picture: " + n + " bytes", no); }

            // one's own photo
            string dir = Temp("pictures"), why; Func<string, string> at = x => Path.Combine(dir, x);
            using (var pic = Picture.Open(Photo(at("a.png"), System.Drawing.Imaging.ImageFormat.Png, 0), out why)) Ok("a png: " + why, pic != null && pic.Width == 200 && pic.Height == 100 && Hue(pic, 10, 50) == "red" && Hue(pic, 190, 50) == "blue");
            foreach (var t in new[] { Tuple.Create(1, "red", "blue", false), Tuple.Create(3, "blue", "red", false), Tuple.Create(6, "red", "blue", true), Tuple.Create(8, "blue", "red", true) })
                using (var pic = Picture.Open(Photo(at("turned.jpg"), System.Drawing.Imaging.ImageFormat.Jpeg, t.Item1), out why))
                    Ok("a photo, held " + t.Item1 + ": " + why, pic != null && pic.Width == (t.Item4 ? 100 : 200) && Hue(pic, t.Item4 ? 50 : 10, t.Item4 ? 10 : 50) == t.Item2 && Hue(pic, t.Item4 ? 50 : 190, t.Item4 ? 190 : 50) == t.Item3);
            using (var big = new Bitmap(3000, 2000)) big.Save(at("big.jpg"), System.Drawing.Imaging.ImageFormat.Jpeg); using (var pic = Picture.Open(at("big.jpg"), out why)) Ok("made smaller", pic != null && pic.Width == 960 && pic.Height == 640);
            using (var huge = new Bitmap(8000, 5001, System.Drawing.Imaging.PixelFormat.Format1bppIndexed)) huge.Save(at("huge.png"), System.Drawing.Imaging.ImageFormat.Png); Ok("too large: " + new FileInfo(at("huge.png")).Length, Picture.Open(at("huge.png"), out why) == null && why.StartsWith("That picture is too large"));
            File.WriteAllBytes(at("x.jpg"), Noise(6)); Ok("no picture", Picture.Open(at("x.jpg"), out why) == null && why == "That isn't a picture that can be read."); Ok("no file", Picture.Open(at("gone.jpg"), out why) == null && why == "That file can't be opened."); File.Delete(at("a.png")); Ok("the file is free again", !File.Exists(at("a.png")));

            // the part that is cut out
            using (var photo = Picture.Open(Photo(at("b.png"), System.Drawing.Imaging.ImageFormat.Png, 0), out why)) using (var v = new CropView(photo, 0, 0, 300))
            {
                Func<string> cut = () => { using (var pic = Picture.ToBitmap(v.Cut())) return Hue(pic, 5, 48) + " " + Hue(pic, 90, 48); };
                Ok("cut: the middle first " + v.Part, v.Part == new RectangleF(50, 0, 100, 100) && cut() == "red blue"); v.MoveBy(30, 0); Ok("cut: the photo follows the mouse " + v.Part, Math.Abs(v.Part.X - 40) < .01);
                v.MoveBy(1e6, 1e6); Ok("cut: no further than its left edge " + v.Part, v.Part.X == 0 && v.Part.Y == 0 && cut() == "red red"); v.MoveBy(-1e6, -1e6); Ok("cut: nor its right one " + v.Part, v.Part.X == 100 && v.Part.Y == 0 && cut() == "blue blue");
                v.Zoom = 99; Ok("cut: four times as close " + v.Part, v.Zoom == 4 && v.Part.Width == 25); v.MoveBy(-1e6, -1e6); v.Zoom = 0; Ok("cut: never outside the photo " + v.Part, v.Zoom == 1 && v.Part == new RectangleF(100, 0, 100, 100));
            }

            // what is outside the circle isn't sent: here everything there is red
            using (var photo = new Bitmap(100, 100)) using (var g = Graphics.FromImage(photo))
            {
                g.Clear(Color.Red); g.FillEllipse(Brushes.Blue, -2, -2, 104, 104); Func<Bitmap, string> corners = x => string.Join(" ", new[] { Hue(x, 0, 0), Hue(x, 95, 0), Hue(x, 0, 95), Hue(x, 95, 95), Hue(x, 48, 48) });
                using (var all = Picture.Draw(photo, new RectangleF(0, 0, 100, 100), 96, 96)) Ok("the photo's corners: " + corners(all), corners(all) == "red red red red blue");
                using (var v = new CropView(photo, 0, 0, 300)) using (var sent = Picture.ToBitmap(v.Cut())) Ok("cut: nothing from outside the circle: " + corners(sent), corners(sent) == "blue blue blue blue blue" && !Enumerable.Range(0, 96 * 96).Any(i => sent.GetPixel(i % 96, i / 96).R > 100));
            }

            // keeping them
            string home = Temp("album"), h = SoundFormat.Hash(b); var album = new Album(home); Ok("album: empty", album.Mine == null && album.MyHash == "" && album.Find(h) == null && album.Find("") == null && album.Find("..\\x") == null);
            Ok("album: my own", album.SetMine(b) && album.Mine != null && album.MyHash == h && new Album(home).MyHash == h && new Album(home).MyBytes.SequenceEqual(b)); Ok("album: removed", album.SetMine(null) && album.Mine == null && album.MyHash == "" && new Album(home).Mine == null);
            album.Add(h, b); Ok("album: a friend's", album.Find(h) != null && new Album(home).Find(h) != null); string file = Path.Combine(Path.Combine(home, "pictures"), h + ".bin");
            File.WriteAllBytes(file, Noise(7)); Ok("album: not another one in its place", new Album(home).Find(h) == null); File.WriteAllBytes(file, new byte[9]); Ok("album: not half of one", new Album(home).Find(h) == null); album.Add(new string('a', 20), new byte[9]); Ok("album: nothing else", album.Find(new string('a', 20)) == null);
            for (int i = 100; i < 170; i++) album.Add(SoundFormat.Hash(Noise(i)), Noise(i)); Ok("album: the newest 64", Directory.GetFiles(Path.Combine(home, "pictures")).Length == 64 && album.Find(SoundFormat.Hash(Noise(169))) != null);
            File.WriteAllBytes(Path.Combine(home, "picture.bin"), new byte[9]); Ok("album: my own was damaged", new Album(home).Mine == null);

            // drawn round
            var green = Enumerable.Range(0, Picture.Size).Select(i => (byte)(i % 3 == 1 ? 200 : 20)).ToArray();
            using (var pic = new Bitmap(30, 30, System.Drawing.Imaging.PixelFormat.Format24bppRgb)) using (var g = Graphics.FromImage(pic)) using (var p = new Portrait(green))
            {
                g.Clear(Color.Black); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; Look.Face(g, "Ann", false, new RectangleF(4, 4, 22, 22), Look.Bold(8.5f), p);
                Color mid = pic.GetPixel(15, 15); Ok("round: " + mid, Math.Abs(mid.G - 200) < 4 && Math.Abs(mid.R - 20) < 4 && pic.GetPixel(4, 4).ToArgb() == Color.Black.ToArgb() && pic.GetPixel(25, 25).ToArgb() == Color.Black.ToArgb());
            }
        }

        static void PictureShareChecks()
        {
            var relay = new FakeRelay(); var room = new Room(Room.NewCode()); Func<string, string> box = t => Convert.ToBase64String(room.Seal(Encoding.UTF8.GetBytes(t)));
            var ann = new Giver("Ann", FakeRelay.Url, false); var ben = new Giver("Ben", FakeRelay.Url, false); var cy = new Giver("Cy", FakeRelay.Url, true);
            Func<byte[], SoundRef> give = b => { var r = Picture.Ref(SoundFormat.Hash(b)); ann.Files[r.Hash] = b; return r; };
            Func<Giver, string> seen = q => { var f = q.Net.Friends().FirstOrDefault(x => x.Name == "Ann"); return f == null ? "nobody" : f.Picture; };
            Action<Giver, SoundRef> want = (q, r) => q.Net.Want(r, q.Net.Friends().First(x => x.Name == "Ann").Id);
            byte[] b1 = Noise(1), b2 = Noise(2); var p1 = give(b1); var p2 = give(b2);
            ann.Net.SetPicture(p1.Hash); foreach (var q in new[] { ann, ben, cy }) q.Net.Join(new Room(room.Code));
            Ok("picture: friends hear of it", Wait(() => seen(ben) == p1.Hash && seen(cy) == p1.Hash, 20000)); Ok("picture: not sent before someone wants it", relay.Uploads == 0 && relay.Fetched == 0 && ben.Net.Shared().Count == 0);
            want(ben, p1); Ok("picture: no sound is on its way", ben.Net.Waiting == 0); Ok("picture: arrives", Wait(() => ben.Has(p1) != null, 10000) && ben.Has(p1).SequenceEqual(b1));
            want(cy, p1); Ok("picture: once for everybody", Wait(() => cy.Has(p1) != null, 10000) && relay.Uploads == 1);

            // another one, whose file is wrong at first
            ann.Files[p2.Hash] = b1; ann.Net.SetPicture(p2.Hash); Ok("picture: a new one is told", Wait(() => seen(ben) == p2.Hash && seen(cy) == p2.Hash, 8000)); ann.Box.Said.Clear();
            want(ben, p2); Ok("picture: not the wrong one: " + string.Join(" ", ann.Box.Said), Wait(() => ben.Failed(p2), 15000) && ben.Has(p2) == null && relay.Uploads == 1 && ann.Box.Said.Any(x => x.StartsWith("Your picture was changed")));
            ann.Files[p2.Hash] = b2; want(ben, p2); Ok("picture: then the right one", Wait(() => ben.Has(p2) != null, 10000) && ben.Has(p2).SequenceEqual(b2));
            var small = give(new byte[100]); ann.Net.SetPicture(small.Hash); Wait(() => seen(ben) == small.Hash, 8000); want(ben, small); Ok("picture: one of the wrong size is thrown away", Wait(() => ben.Failed(small), 20000) && ben.Has(small) == null);

            // not too many requests, and none for one that is gone
            var p3 = give(Noise(3)); ann.Net.SetPicture(p3.Hash); Wait(() => seen(ben) == p3.Hash, 8000); ben.Net.PicturesAnHour = 0; want(ben, p3); Thread.Sleep(1500); Ok("picture: waits after too many", ben.Has(p3) == null && !ben.Failed(p3) && ben.Net.IsWaiting(p3.Hash));
            ann.Net.SetPicture(""); Ok("picture: removed, nobody asks for it any more", Wait(() => seen(ben) == "" && !ben.Net.IsWaiting(p3.Hash), 8000) && !ben.Failed(p3));
            ben.Net.PicturesAnHour = 100; ann.Net.SetPicture(p3.Hash); Wait(() => seen(ben) == p3.Hash, 8000); want(ben, p3); Ok("picture: later it comes", Wait(() => ben.Has(p3) != null, 10000));
            // the large one, next to the small one that older versions fetch
            byte[] b4 = LargePicture.FromGif(RedToBlue(), new RectangleF(10, 0, 20, 20), 40); var p4 = Picture.LargeRef(SoundFormat.Hash(b4), b4.Length); ann.Files[p4.Hash] = b4; Func<Giver, SoundRef> large = q => q.Net.Friends().First(x => x.Name == "Ann").Large;
            ann.Net.SetPicture(p3.Hash, p4); Ok("large picture: friends hear of it", Wait(() => large(ben) != null && large(ben).Hash == p4.Hash && large(ben).Size == b4.Length && seen(ben) == p3.Hash && large(cy) != null && large(cy).Hash == p4.Hash, 8000)); relay.Settled(ann.Box, ben.Box, cy.Box); int up = relay.Uploads, down = relay.Fetched, told2 = relay.Messages; want(ben, large(ben)); Ok("large picture: arrives", Wait(() => ben.Has(p4) != null, 10000) && ben.Has(p4).SequenceEqual(b4) && ben.Net.Waiting == 0);
            Action nothing = () => Ok("gif: nothing of it over the relay: " + (relay.Uploads - up) + ", " + (relay.Fetched - down) + ", " + (relay.Messages - told2), relay.Uploads == up && relay.Fetched == down && relay.Messages == told2); nothing();
            // who isn't connected directly can't have it, and doesn't ask on the relay either; asked there by hand, Ann doesn't answer
            want(cy, large(cy)); Thread.Sleep(2500); Ok("gif: not without a direct connection", cy.Has(p4) == null && !cy.Failed(p4) && cy.Net.IsWaiting(p4.Hash)); nothing();
            ann.Net.FromRelay(room.Topic, box("WANT|" + cy.Net.Id + "|Cy|" + Net.NowS() + "|" + ann.Net.Id + "|" + p4.Hash)); ann.Net.FromRelay(room.Topic, box("GET|" + cy.Net.Id + "|Cy|" + Net.NowS() + "|" + p4.Hash + "|0,1")); Thread.Sleep(1000); nothing();
            // a large one, while one piece in nine gets lost, and Ann plays meanwhile
            var rnd = new Random(8); var frames = Enumerable.Range(0, 60).Select(i => { var b = new byte[LargePicture.Side * LargePicture.Side * 3]; rnd.NextBytes(b); return b; }).ToList(); byte[] b5 = LargePicture.Pack(frames, Enumerable.Repeat(4, 60).ToList()); var p5 = Picture.LargeRef(SoundFormat.Hash(b5), b5.Length); ann.Files[p5.Hash] = b5;
            int sent = 0; ann.Net.Lose = () => ++sent % 9 == 0; ann.Net.SetPicture(p3.Hash, p5); Wait(() => large(ben) != null && large(ben).Hash == p5.Hash, 8000); Ok("gif: the one from before isn't wanted any more", Wait(() => !cy.Net.IsWaiting(p4.Hash), 8000)); relay.Settled(ann.Box, ben.Box, cy.Box); up = relay.Uploads; down = relay.Fetched; var clock = System.Diagnostics.Stopwatch.StartNew(); want(ben, p5);
            Wait(() => sent > 600, 20000); int heard = ben.Box.Count; long at0 = clock.ElapsedMilliseconds; ann.Net.Play(); bool quick = Wait(() => ben.Box.Count > heard, 3000); long late = clock.ElapsedMilliseconds - at0; Ok("gif: a press meanwhile takes " + late + " ms", quick && late < 500 && ben.Has(p5) == null);
            Ok("gif: " + b5.Length + " bytes, directly", Wait(() => ben.Has(p5) != null, 60000) && ben.Has(p5).SequenceEqual(b5) && relay.Uploads == up && relay.Fetched == down); Console.WriteLine("  " + b5.Length + " bytes directly take " + clock.ElapsedMilliseconds + " ms, " + sent + " pieces"); Ok("gif: not many pieces twice: " + sent, sent < b5.Length / 660 * 1.5); ann.Net.Lose = null;
            // asked for again and again: only a few times as much as there is
            sent = 0; ann.Net.Lose = () => { sent++; return true; }; ann.Net.PiecesASecond = 100000; int most = 4 * (b4.Length / 660 + 1); ann.Net.SetPicture(p3.Hash, p4); Wait(() => large(ben) != null && large(ben).Hash == p4.Hash, 8000);
            ben.Net.RetryMs = 300; want(ben, p4); Wait(() => sent > most, 6000); Ok("gif: not endlessly: " + sent + " of " + most, sent > 0 && sent <= most + 1 && ben.Net.IsWaiting(p4.Hash)); ann.Net.Lose = null; ann.Net.PiecesASecond = 500; ben.Net.RetryMs = 1500;
            // another picture while it is on its way; rubbish; and nothing broke
            byte[] b6 = (byte[])b5.Clone(); b6[4] = 9; var p6 = Picture.LargeRef(SoundFormat.Hash(b6), b6.Length); ann.Files[p6.Hash] = b6; ann.Net.SetPicture(p3.Hash, p6); Wait(() => large(ben) != null && large(ben).Hash == p6.Hash, 8000); want(ben, p6); Thread.Sleep(1000);
            Action<Giver, string> directly = (q, t) => { using (var udp = new System.Net.Sockets.UdpClient()) { var b = Encoding.ASCII.GetBytes("TS1").Concat(room.Seal(Encoding.UTF8.GetBytes(t))).ToArray(); udp.Send(b, b.Length, new IPEndPoint(IPAddress.Loopback, q.Net.Port)); } };
            foreach (string x in new[] { "0", "-1", "99999999", "x", "" }) { directly(ann, "GET|" + ben.Net.Id + "|Ben|" + Net.NowS() + "|" + p6.Hash + "|" + x); directly(ben, "BIT|" + ann.Net.Id + "|" + p6.Hash + "|" + x + "|" + Convert.ToBase64String(new byte[660])); directly(ben, "BIT|" + ann.Net.Id + "|" + p6.Hash + "|" + x + "|?"); directly(ben, "BIT|" + ann.Net.Id); }
            ann.Net.SetPicture(p3.Hash); Ok("gif: another picture ends it", Wait(() => !ben.Net.IsWaiting(p6.Hash), 8000) && ben.Has(p6) == null && !ben.Failed(p6)); Ok("gif: nothing broke: " + string.Join(" ", ann.Box.Said.Concat(ben.Box.Said)), !ann.Box.Said.Concat(ben.Box.Said).Any(x => x.StartsWith("Error")));
            // one that stands still is small enough for the relay
            byte[] b7; using (var pic = new Bitmap(50, 50)) b7 = LargePicture.Still(pic, new RectangleF(0, 0, 50, 50)); var p7 = Picture.LargeRef(SoundFormat.Hash(b7), b7.Length); ann.Files[p7.Hash] = b7; ann.Net.SetPicture(p3.Hash, p7); Wait(() => large(cy) != null && large(cy).Hash == p7.Hash, 8000); want(cy, p7); Ok("large photo: over the relay", Wait(() => cy.Has(p7) != null, 10000) && relay.Uploads == up + 1);
            var fake = Picture.LargeRef(SoundFormat.Hash(b1), b1.Length); ann.Files[fake.Hash] = b1; ann.Net.SetPicture(p3.Hash, fake); Wait(() => large(ben) != null && large(ben).Hash == fake.Hash, 8000); want(ben, fake); Ok("large picture: something else is thrown away", Wait(() => ben.Failed(fake), 20000) && ben.Has(fake) == null);
            ann.Net.SetPicture(p3.Hash); Ok("large picture: removed, the small one stays", Wait(() => large(ben) == null && seen(ben) == p3.Hash, 8000));
            foreach (string bad in new[] { "x", new string('a', 20), new string('a', 20) + ".99999999" }) { ben.Net.FromRelay(room.Topic, box("HERE|00000000000000ee|Eve|-|-|" + Net.NowS() + "|3||" + p3.Hash + "|0.0.0|0.0|" + bad)); Ok("large picture: rubbish is none: " + bad, ben.Net.Friends().Any(f => f.Name == "Eve" && f.Picture == p3.Hash && f.Large == null)); }
            foreach (string bad in new[] { "../../x", "", new string('Z', 20), new string('a', 21) }) { ben.Net.FromRelay(room.Topic, box("HERE|00000000000000ee|Eve|-|-|" + Net.NowS() + "|3||" + bad)); Ok("picture: rubbish is none: " + bad, ben.Net.Friends().Any(f => f.Name == "Eve" && f.Presses == 3 && f.Picture == "")); }
            foreach (var q in new[] { ann, ben, cy }) q.Net.Dispose(); relay.Stop();
        }

        /// A GIF made by hand, for each frame: how long it shows, a rectangle (from the left, from the top, wide, high), and its
        /// colour (0 black, 1 red, 2 blue). What a frame doesn't cover stays as it was.
        static byte[] Gif(int w, int h, params int[][] frames)
        {
            var b = new List<byte>(Encoding.ASCII.GetBytes("GIF89a")); Action<int> two = n => { b.Add((byte)n); b.Add((byte)(n >> 8)); };
            two(w); two(h); b.AddRange(new byte[] { 0xF6, 0, 0 }); var colours = new byte[128 * 3]; colours[3] = 255; colours[8] = 255; b.AddRange(colours);
            foreach (var f in frames)
            {
                b.AddRange(new byte[] { 0x21, 0xF9, 4, 4 }); two(f[0]); b.AddRange(new byte[] { 0, 0, 0x2C }); two(f[1]); two(f[2]); two(f[3]); two(f[4]); b.AddRange(new byte[] { 0, 7 });
                // codes of eight bits: "start again" before they would have to become longer
                var codes = new List<byte>(); for (int i = 0; i < f[3] * f[4]; i++) { if (i % 100 == 0) codes.Add(128); codes.Add((byte)f[5]); } codes.Add(129);
                for (int i = 0; i < codes.Count; i += 255) { var part = codes.GetRange(i, Math.Min(255, codes.Count - i)); b.Add((byte)part.Count); b.AddRange(part); } b.Add(0);
            }
            b.Add(0x3B); return b.ToArray();
        }

        /// Red all over, then blue from the left, then all blue.
        static byte[] RedToBlue() { return Gif(40, 20, new[] { 5, 0, 0, 40, 20, 1 }, new[] { 0, 0, 0, 20, 20, 2 }, new[] { 300, 0, 0, 40, 20, 2 }); }

        /// 320 by 180, 6 seconds, 25 frames each: red on the left, on the right green and from the third second on blue, a white line at the bottom.
        static string Video(string name) { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-videos", name); }

        static string Paint(Bitmap pic, int x, int y)
        {
            Color c = pic.GetPixel(x, y); Func<int, bool> on = v => v > 150, off = v => v < 70;
            return on(c.R) && on(c.G) && on(c.B) ? "white" : on(c.R) && off(c.G) && off(c.B) ? "red" : off(c.R) && on(c.G) && off(c.B) ? "green" : off(c.R) && off(c.G) && on(c.B) ? "blue" : c.ToString();
        }

        /// Windows' decoders are used in threads of this kind.
        static void InMta(Action what)
        {
            Exception bad = null; var t = new Thread(() => { try { what(); } catch (Exception ex) { bad = ex; } }); t.SetApartmentState(ApartmentState.MTA); t.Start(); t.Join();
            if (bad != null) Ok("a thread with a video: " + bad, false);
        }

        /// Videos and GIFs of one's own: opened, played, and the chosen part made into a picture that moves.
        static void FilmChecks()
        {
            string dir = Temp("films"), why = null; Bitmap first = null; FilmFile film = null; Portrait.Calm = false; Func<string, string> put = name => { string to = Path.Combine(dir, name); File.Copy(Video(name), to, true); return to; };
            // which files are tried as videos
            File.WriteAllText(Path.Combine(dir, "text.mp4"), "hello, this is no video"); foreach (var k in new[] { System.Drawing.Imaging.ImageFormat.Png, System.Drawing.Imaging.ImageFormat.Jpeg, System.Drawing.Imaging.ImageFormat.Bmp, System.Drawing.Imaging.ImageFormat.Tiff, System.Drawing.Imaging.ImageFormat.Gif }) Ok("no video: " + k, !FilmFile.MayBeVideo(Photo(Path.Combine(dir, "photo"), k, 0)));
            foreach (string n in new[] { "a.mp4", "nolength.webm", "nolength.mkv" }) Ok("maybe a video: " + n, FilmFile.MayBeVideo(Video(n))); Ok("no video: a file that isn't there", !FilmFile.MayBeVideo(Path.Combine(dir, "gone.mp4")));
            Action<string> open = path => { if (first != null) first.Dispose(); InMta(() => film = FilmFile.OfVideo(path, () => false, out first, out why)); };
            if (!Converter.HasWindowsDecoders) { Console.WriteLine("  (no Media Foundation on this Windows: no checks of videos)"); open(Video("a.mp4")); Ok("video: can't be opened here: " + why, film == null && why == "This Windows can't open videos. A GIF or a photo works."); return; }
            open(Path.Combine(dir, "text.mp4")); Ok("video: rubbish: " + why, film == null && why == "That isn't a picture or a video that Windows can read."); File.WriteAllBytes(Path.Combine(dir, "sound.wav"), Tone(440, 500)); open(Path.Combine(dir, "sound.wav")); Ok("video: only a sound: " + why, film == null && why == "That isn't a picture or a video that Windows can read.");
            open(Video("a.mp4")); Ok("video: opened: " + why, film != null && film.Shown == new Size(320, 180) && Math.Abs(film.Seconds - 6) < .05 && first.Size == film.Shown); if (film == null) return;

            // the right way up, in both ways Windows has to turn a frame into pixels
            foreach (bool better in new[] { false, true })
            {
                string how = better ? " (better)" : "";
                InMta(() =>
                {
                    using (var v = Converter.OpenVideo(Video("a.mp4"), better))
                    {
                        Func<int, int, string> at = (x, y) => { using (var b = v.Show()) return Paint(b, x, y); }; string look = at(20, 80) + " " + at(300, 80) + " " + at(20, 10) + " " + at(160, 176) + " " + at(160, 179); Ok("video: looks right" + how + ": " + look, look == "red green red white white");
                        v.Go(4); Ok("video: later" + how + ": " + v.At, Math.Abs(v.At - 4) < .001 && Math.Abs(v.Until - 4.04) < .001 && at(300, 80) == "blue"); v.Go(1); Ok("video: and back" + how + ": " + v.At, Math.Abs(v.At - 1) < .001 && at(300, 80) == "green");
                        v.Go(2.9); int n = 0; while (at(300, 80) == "green" && n++ < 10) v.Next(); Ok("video: changes at " + v.At + how, Math.Abs(v.At - 3) < .001); v.Go(5.9); n = 0; while (v.Next()) n++; Ok("video: ends" + how + ": " + n + ", " + v.Until, n == 2 && Math.Abs(v.Until - 6) < .05 && !v.Next());
                        v.Go(99); Ok("video: past its end" + how + ": " + v.At, v.At > 5.9 && at(300, 80) == "blue"); v.Go(0); Ok("video: from the beginning" + how, v.At < .001 && at(300, 80) == "green");
                    }
                    using (var v = Converter.OpenVideo(Video("turned.mp4"), better)) using (var b = v.Show()) Ok("video: held upright" + how + ": " + v.Shown + " " + Paint(b, 90, 20) + " " + Paint(b, b.Width / 2, b.Height - 20), v.Shown == new Size(180, 320) && Paint(b, 90, 20) == "green" && Paint(b, 90, 300) == "red" && Paint(b, 176, 160) == "white");
                    using (var v = Converter.OpenVideo(Video("upside.mp4"), better)) using (var b = v.Show()) Ok("video: held upside down" + how + ": " + v.Shown + " " + Paint(b, 20, 100) + " " + Paint(b, 300, 100), v.Shown == new Size(320, 180) && Paint(b, 20, 100) == "green" && Paint(b, 300, 100) == "red" && Paint(b, 160, 3) == "white");
                    using (var v = Converter.OpenVideo(Video("wide.mp4"), better)) using (var b = v.Show()) Ok("video: with wide pixels" + how + ": " + v.Shown, v.Shown == new Size(640, 180) && Paint(b, 40, 80) == "red" && Paint(b, 600, 80) == "green");
                    using (var v = Converter.OpenVideo(Video("square.mp4"), better)) using (var b = v.Show()) Ok("video: square, held upright" + how + ": " + v.Shown + " " + Paint(b, 90, 10), v.Shown == new Size(180, 180) && Paint(b, 90, 10) == "green" && Paint(b, 90, 160) == "red");
                    using (var v = Converter.OpenVideo(Video("raw.avi"), better)) using (var b = v.Show()) Ok("video: plain pixels" + how + ": " + v.Shown + " " + Paint(b, 5, 10) + " " + Paint(b, 40, 10) + " " + Paint(b, 24, 27) + " " + Paint(b, 5, 0), v.Shown == new Size(48, 28) && Paint(b, 5, 10) == "red" && Paint(b, 40, 10) == "green" && Paint(b, 24, 27) == "white" && Paint(b, 5, 0) == "red");
                });
            }
            // other kinds: what this Windows can't play has to say so
            foreach (string n in new[] { "nolength.mkv", "nolength.webm", "hevc.mp4" })
            {
                open(Video(n)); Console.WriteLine("  " + n + ": " + (film == null ? why : film.Seconds + " s")); Ok("video: " + n + ": " + why, film != null ? Math.Abs(film.Seconds - 6) < .05 && Paint(first, 20, 80) == "red" && Paint(first, 300, 80) == "green" : n != "nolength.mkv" && why.StartsWith("Windows can't play this kind of video (") && why.EndsWith("). An mp4 with H.264 works."));
                if (why != null) Fits(why);
            }

            // names with letters that mean something else in an address
            foreach (string n in new[] { "50% #1 a+b&c.mp4", "%20 \u00C4rger \u65E5\u672C.mp4" }) { File.Copy(Video("a.mp4"), Path.Combine(dir, n)); open(Path.Combine(dir, n)); Ok("video: called " + n + ": " + why, film != null); }
            // damaged ones: what can be read is used
            byte[] whole = File.ReadAllBytes(Video("big.mp4")), torn = (byte[])whole.Clone(), junk = new byte[40000]; new Random(1).NextBytes(junk); junk.CopyTo(torn, 60000);
            foreach (var x in new Dictionary<string, byte[]> { { "half.mp4", File.ReadAllBytes(Video("a.mp4")).Take(5400).ToArray() }, { "torn.mp4", torn }, { "half.mkv", File.ReadAllBytes(Video("nolength.mkv")).Take(4000).ToArray() } })
            {
                string bad = Path.Combine(dir, x.Key); File.WriteAllBytes(bad, x.Value); open(bad); byte[] some = null, little = null; double upTo = 0; if (film != null) InMta(() => { some = film.Make(new RectangleF(0, 0, 100, 100), 0, Math.Min(10, film.Seconds), q => { }, () => false, out little); using (var v = film.Open()) { v.Go(film.Seconds - .1); upTo = v.At; } });
                var made = LargePicture.Read(some); Console.WriteLine("  " + x.Key + ": " + (film == null ? why : film.Seconds + " s, " + (made == null ? 0 : made.Frames) + " frames, up to " + upTo)); Ok("video: damaged, " + x.Key, film != null && made != null && made.Frames > 20 && little != null);
            }

            // one whose list of frames was at its end, which is gone: nobody can read that
            File.WriteAllBytes(Path.Combine(dir, "noindex.mp4"), whole.Take(whole.Length / 2).ToArray()); open(Path.Combine(dir, "noindex.mp4")); Ok("video: damaged, without its index: " + why, film == null && why == "That isn't a picture or a video that Windows can read.");

            // cut: two seconds around the change
            open(Video("a.mp4")); byte[] big = null, small = null; var middle = new RectangleF(70, 0, 180, 180); var told = new List<int>(); InMta(() => big = film.Make(middle, 2, 4, told.Add, () => false, out small)); var p = LargePicture.Read(big);
            Func<int, string> looks = i => { using (var b = p.ToBitmap(i)) return Paint(b, 40, 80) + " " + Paint(b, 150, 80); }; Ok("video: cut: " + (p == null ? 0 : p.Frames) + " frames, " + big.Length + " bytes", p != null && p.Frames == 50 && p.At(1999) == 49 && p.At(2000) == 0 && big.Length < 20000);
            Ok("video: cut, before and after: " + looks(24) + ", " + looks(25), looks(0) == "red green" && looks(24) == "red green" && looks(25) == "red blue" && looks(49) == "red blue"); using (var b = Picture.ToBitmap(small)) Ok("video: the small one is its beginning", Paint(b, 20, 40) == "red" && Paint(b, 75, 40) == "green"); Ok("video: says how far it is: " + told.Count, told.Count == 50 && told[0] == 0 && told[49] == 98);
            InMta(() => big = film.Make(new RectangleF(270, 50, 45, 45), 0, 6, x => { }, () => false, out small)); p = LargePicture.Read(big); Ok("video: closer, all of it: " + p.Frames, p.Frames == 150 && looks(0) == "green green" && looks(149) == "blue blue"); InMta(() => big = film.Make(middle, 0, 6, x => { }, () => told.Count == 50, out small)); Ok("video: stops when told to", big == null);
            open(Video("turned.mp4")); InMta(() => big = film.Make(new RectangleF(0, 70, 180, 180), 1, 2, x => { }, () => false, out small)); p = LargePicture.Read(big); using (var b = p.ToBitmap(3)) Ok("video: cut upright: " + Paint(b, 80, 40), Paint(b, 80, 40) == "green" && Paint(b, 80, 150) == "red");
            // a real one: full HD, 60 frames a second
            open(Video("big.mp4")); Ok("video: full HD is shown at half its size: " + film.Shown, film.Shown == new Size(960, 540)); var took = System.Diagnostics.Stopwatch.StartNew(); InMta(() => big = film.Make(new RectangleF(210, 0, 540, 540), 0, 3, x => { }, () => false, out small)); p = LargePicture.Read(big);
            Console.WriteLine("  three seconds of full HD take " + took.ElapsedMilliseconds + " ms: " + p.Frames + " frames, " + big.Length + " bytes"); Ok("video: full HD: " + p.Frames, p.Frames == 75);

            open(Video("uhd.mp4")); took.Restart(); InMta(() => big = film.Make(new RectangleF(210, 0, 540, 540), 0, 1, x => { }, () => false, out small)); p = LargePicture.Read(big); Console.WriteLine("  a second of 4K takes " + took.ElapsedMilliseconds + " ms: " + p.Frames + " frames"); Ok("video: 4K: " + film.Shown + " " + looks(0), film.Shown == new Size(960, 540) && p.Frames == 25 && looks(0) == "red green");

            // noise that nobody sees is left out, what changes isn't
            var rnd = new Random(3); Func<int, byte[]> grey = v => Enumerable.Range(0, LargePicture.Side * LargePicture.Side).SelectMany(i => { byte q = (byte)(v + rnd.Next(-4, 5)); return new[] { q, q, q }; }).ToArray(); var film2 = Enumerable.Range(0, 20).Select(i => grey(i < 10 ? 100 : 160)).ToList(); var five = Enumerable.Repeat(5, 20).ToList();
            byte[] exact = LargePicture.Pack(film2, five), calm = LargePicture.Pack(film2, five, 10); p = LargePicture.Read(calm); Ok("noise: " + exact.Length + " to " + calm.Length, calm.Length * 5 < exact.Length); using (var b = p.ToBitmap(9)) using (var c = p.ToBitmap(10)) Ok("noise: but not what changes: " + b.GetPixel(50, 50) + " " + c.GetPixel(50, 50), Math.Abs(b.GetPixel(50, 50).G - 100) < 15 && Math.Abs(c.GetPixel(50, 50).G - 160) < 15);

            // part of a GIF: it shows for 0.05, 0.1 and 2.55 seconds
            var gif = FilmFile.OfGif(RedToBlue(), new Size(40, 20)); Ok("gif: how long: " + gif.Seconds, gif.Seconds == 2.7); var square = new RectangleF(10, 0, 20, 20); big = gif.Make(square, .1, 1, x => { }, () => false, out small); p = LargePicture.Read(big);
            Ok("gif: a part of it", p.Frames == 2 && p.At(49) == 0 && p.At(50) == 1 && p.At(899) == 1 && p.At(900) == 0 && looks(0) == "blue red" && looks(1) == "blue blue"); using (var b = Picture.ToBitmap(small)) Ok("gif: the small one is the beginning of that part", Paint(b, 20, 48) == "blue" && Paint(b, 75, 48) == "red");
            Ok("gif: all of it is as before", gif.Make(square, 0, 2.7, x => { }, () => false, out small).SequenceEqual(LargePicture.FromGif(RedToBlue(), square, 40))); p = LargePicture.Read(gif.Make(square, 1, 2, x => { }, () => false, out small)); Ok("gif: one frame of it stands still", p.Frames == 1 && looks(0) == "blue blue");

            // played over and over
            string copy = put("a.mp4"); open(copy); var seen = new List<double>(); var hues = new List<string>(); object gate = new object(); Func<FilmFile, double, double, RectangleF, Player> play = (what, a, b, part) =>
            {
                var q = new Player(what, a, b, part); q.Ready += () => { var x = q.Take(); if (x == null) return; lock (gate) { seen.Add(x.At); hues.Add(Paint(x.Picture, x.Picture.Width - 5, x.Picture.Height / 2) + (x.Small.Length == Picture.Size && x.Part == part ? "" : "?")); } x.Picture.Dispose(); }; q.Start(); return q;
            };
            Func<int> times = () => { lock (gate) return Enumerable.Range(1, Math.Max(0, seen.Count - 1)).Count(i => seen[i] < seen[i - 1]); }; Func<string> list = () => { lock (gate) return string.Join(" ", seen.Take(40).Select(x => x.ToString("0.00"))); }; Action clear = () => { lock (gate) { seen.Clear(); hues.Clear(); } };
            var player = play(film, 2.6, 3.4, middle); Ok("plays: again and again", Wait(() => times() >= 2, 10000)); lock (gate) Ok("plays: only that part, in order: " + list(), seen.All(x => x > 2.55 && x < 3.4) && hues.Contains("green") && hues.Contains("blue") && !hues.Any(x => x.EndsWith("?")) && seen.Count >= 20);
            var went = System.Diagnostics.Stopwatch.StartNew(); int before = times(); Wait(() => times() >= before + 3, 10000); Ok("plays: as fast as it should: " + went.ElapsedMilliseconds, went.ElapsedMilliseconds > 1500 && went.ElapsedMilliseconds < 5000);
            player.Play(0, 1); Thread.Sleep(300); clear(); Ok("plays: another part", Wait(() => times() >= 1, 5000)); lock (gate) Ok("plays: nothing of the old one: " + list(), seen.All(x => x < 1) && hues.All(x => x == "green"));
            player.Paused = true; Thread.Sleep(300); clear(); Thread.Sleep(400); Ok("plays: not while it is paused", seen.Count == 0); player.Play(4, 5); Ok("plays: shows where it would begin", Wait(() => { lock (gate) return seen.Count == 1; }, 3000)); Thread.Sleep(300); lock (gate) Ok("plays: and waits there: " + list(), seen.Count == 1 && Math.Abs(seen[0] - 4) < .001);
            for (int i = 0; i < 40; i++) { player.Play(i / 10.0, 5); Thread.Sleep(15); } player.Play(1.5, 5); Ok("plays: while the line is pulled: " + list(), Wait(() => { lock (gate) return seen.Count > 3 && Math.Abs(seen[seen.Count - 1] - 1.48) < .001; }, 5000)); player.Play(4, 5);
            player.Paused = false; Ok("plays: goes on", Wait(() => { lock (gate) return seen.Count > 5; }, 3000)); player.Dispose(); Thread.Sleep(300); clear(); Thread.Sleep(300); Ok("plays: until it is closed", seen.Count == 0); Ok("plays: the file is free again", Wait(() => { try { File.Delete(copy); return true; } catch (IOException) { return false; } }, 5000));
            clear(); player = play(gif, 0, 2.7, square); Ok("plays: a GIF", Wait(() => times() >= 1, 8000)); lock (gate) Ok("plays: all of its frames: " + list(), seen.Take(4).SequenceEqual(new[] { 0, .05, .15, 0 })); player.Dispose();
            Portrait.Calm = true; Thread.Sleep(200); clear(); player = play(gif, 0, 2.7, square); Thread.Sleep(700); Ok("plays: not if Windows asks for less motion", seen.Count == 1); player.Play(.15, 2); Ok("plays: then only its beginning", Wait(() => { lock (gate) return seen.Count == 2 && seen[1] == .15; }, 3000)); player.Dispose(); Portrait.Calm = false;
            player = play(new FilmFile { Video = Path.Combine(dir, "gone.mp4"), Seconds = 1 }, 0, 1, square); Ok("plays: nothing if the file is gone", Wait(() => player.Failed, 5000)); clear(); File.Copy(Video("a.mp4"), Path.Combine(dir, "gone.mp4")); player.Play(.5, 1); Ok("plays: tries again with another part", Wait(() => { lock (gate) return seen.Count > 3; }, 5000)); player.Play(70, 80); Thread.Sleep(500); clear(); Thread.Sleep(500); Ok("plays: waits if there is nothing: " + list(), seen.Count == 0); player.Dispose();

            // choosing which part
            using (var s = new PartSlider(60, 10) { Size = new Size(328, 32) })
            {
                Func<string> now = () => s.From.ToString("0.##") + "-" + s.To.ToString("0.##"); int changed = 0; s.Changed += () => changed++; Ok("part: " + s.Says, now() == "0-10" && s.Says == "0:00.0 to 0:10.0, 10 s"); s.MoveTo(30.04); Ok("part: moved " + now(), now() == "30-40" && changed == 1); s.End(100); Ok("part: at most 20 seconds " + now(), now() == "40-60");
                s.Begin(10); Ok("part: the end comes along " + now(), now() == "10-30"); s.MoveTo(-5); Ok("part: not before the beginning " + now(), now() == "0-20"); changed = 0; s.MoveTo(-9); Ok("part: nothing changed", changed == 0); s.MoveTo(99); Ok("part: nor past the end " + now(), now() == "40-60"); s.Begin(99); Ok("part: at least half a second " + now(), now() == "59.5-60" && s.Says == "0:59.5 to 1:00.0, 0.5 s");
                s.End(0); s.MoveTo(0); s.End(5); Ok("part: shorter again " + now(), now() == "0-5");
            }
            // half an hour: ten seconds are less than two pixels, and still can be moved with the mouse
            using (var box = new Form { ClientSize = new Size(Look.Px(400), Look.Px(60)) }) using (var s = new PartSlider(1800, 10) { Size = new Size(Look.Px(328), Look.Px(32)) })
            {
                box.Controls.Add(s); box.Show(); Action<int, int> pull = (a, b) => { Mouse(s, 0x201, true, Look.Px(a), Look.Px(16)); Mouse(s, 0x200, true, Look.Px(b), Look.Px(16)); Mouse(s, 0x202, false, Look.Px(b), Look.Px(16)); }; Func<double, double, bool> at = (a, b) => Math.Abs(s.From - a) < 13 && Math.Abs(s.To - s.From - b) < .01;
                pull(15, 65); Ok("part: a small piece is moved: " + s.Says, at(300, 10)); pull(60, 110); Ok("part: also from right next to it: " + s.Says, at(571, 10)); pull(200, 150); Ok("part: and from far away: " + s.Says, at(811, 10)); s.MoveTo(900); pull(155, 145); Ok("part: its grip still makes it longer: " + s.Says, at(840, 20)); box.Close();
            }
            using (var s = new PartSlider(2.75, 20)) { Ok("part: all of a short one", s.From == 0 && s.To == 2.75 && s.Says == "0:00.0 to 0:02.8, 2.8 s"); s.Begin(1); s.MoveTo(9); Ok("part: up to its very end " + s.From + "-" + s.To, Math.Abs(s.To - 2.75) < 1e-9 && Math.Abs(s.From - 1) < 1e-9); } Ok("clock", FilmFile.Clock(63.5) == "1:03.5" && FilmFile.Clock(59.96) == "1:00.0");
            if (first != null) first.Dispose();
        }

        static byte[] Packed(byte[] head, byte[] rest)
        {
            var m = new MemoryStream(); m.Write(head, 0, head.Length); using (var z = new System.IO.Compression.DeflateStream(m, System.IO.Compression.CompressionMode.Compress, true)) z.Write(rest, 0, rest.Length); return m.ToArray();
        }

        /// Large pictures and those that move: made from the person's own file, and read again.
        static void LargePictureChecks()
        {
            Portrait.Calm = false; string dir = Temp("gifs"), file = Path.Combine(dir, "a.gif"), why; File.WriteAllBytes(file, RedToBlue()); byte[] gif, big; const int px = LargePicture.Side * LargePicture.Side;
            using (var first = Picture.Open(file, out why, out gif)) { Ok("gif: opened: " + why, first != null && first.Width == 40 && Hue(first, 5, 10) == "red" && gif != null && gif.SequenceEqual(RedToBlue())); }
            using (var one = Picture.Open(Photo(Path.Combine(dir, "b.png"), System.Drawing.Imaging.ImageFormat.Png, 0), out why, out gif)) Ok("gif: a photo isn't one", one != null && gif == null);
            File.WriteAllBytes(file, Gif(40, 20, new[] { 5, 0, 0, 40, 20, 1 })); using (var one = Picture.Open(file, out why, out gif)) Ok("gif: one that stands still is like a photo", one != null && gif == null);
            big = LargePicture.FromGif(RedToBlue(), new RectangleF(10, 0, 20, 20), 40); var p = LargePicture.Read(big); Ok("gif: all frames", p != null && p.Frames == 3 && big.Length < 20000);
            Func<int, string> looks = i => { using (var b = p.ToBitmap(i)) return Hue(b, 40, 96) + " " + Hue(b, 150, 96) + " " + Hue(b, 0, 0); };
            Ok("gif: each frame: " + looks(0) + ", " + looks(1) + ", " + looks(2), looks(0) == "red red red" && looks(1) == "blue red blue" && looks(2) == "blue blue blue");
            Ok("gif: how long each shows", new long[] { 0, 49, 50, 149, 150, 2699, 2700, 2750 }.Select(p.At).SequenceEqual(new[] { 0, 0, 1, 1, 2, 2, 0, 1 }));
            // the same part when the picture was made smaller to choose it
            p = LargePicture.Read(LargePicture.FromGif(RedToBlue(), new RectangleF(5, 0, 10, 10), 20)); Ok("gif: chosen in a smaller picture", p != null && looks(1) == "blue red blue");
            // a long one: only its first 20 seconds; and one with many frames: each second one
            p = LargePicture.Read(LargePicture.FromGif(Gif(20, 20, Enumerable.Range(0, 220).Select(i => new[] { 10, 0, 0, 20, 20, 1 + i % 2 }).ToArray()), new RectangleF(0, 0, 20, 20), 20)); Ok("gif: a long one: " + (p == null ? 0 : p.Frames), p != null && p.Frames == 200 && p.At(19999) == 199 && p.At(20000) == 0);
            p = LargePicture.Read(LargePicture.FromGif(Gif(20, 20, Enumerable.Range(0, 300).Select(i => new[] { 3, 0, 0, 20, 20, 1 + i / 2 % 2 }).ToArray()), new RectangleF(0, 0, 20, 20), 20)); Ok("gif: many frames: " + (p == null ? 0 : p.Frames), p != null && p.Frames == 150 && p.At(8999) == 149 && p.At(9000) == 0 && looks(0) == "red red red" && looks(1) == "blue blue blue" && looks(149) == "blue blue blue");
            // a file of 15 MB, as people have them
            string heavy = Path.Combine(dir, "heavy.gif"); File.WriteAllBytes(heavy, Gif(640, 480, Enumerable.Range(0, 51).Select(i => new[] { 8, 0, 0, 640, 480, 1 + i % 2 }).ToArray())); var took = System.Diagnostics.Stopwatch.StartNew();
            using (var first = Picture.Open(heavy, out why, out gif)) { long opened = took.ElapsedMilliseconds; big = LargePicture.FromGif(gif, new RectangleF(80, 0, 480, 480), first.Width); long made = took.ElapsedMilliseconds; p = LargePicture.Read(big); Ok("gif: " + new FileInfo(heavy).Length / 1000000.0 + " MB: opened in " + opened + " ms, made in " + (made - opened) + " ms, " + big.Length + " bytes, " + p.Frames + " frames", gif.Length > 15 * 1024 * 1024 && p.Frames == 51 && looks(0) == "red red red" && looks(1) == "blue blue blue" && looks(50) == "red red red" && opened < 3000 && made < 30000); }
            Console.WriteLine("  a GIF of 15 MB takes " + took.ElapsedMilliseconds + " ms"); using (var f = File.Create(heavy)) f.SetLength(100 * 1024 * 1024 + 1); Ok("gif: more than 100 MB", Picture.Open(heavy, out why, out gif) == null && why == "That file is too large: up to 100 MB works.");
            // one that can't be packed well keeps all its frames
            var rnd = new Random(5); var noise = Enumerable.Range(0, 60).Select(i => { var b = new byte[px * 3]; rnd.NextBytes(b); return b; }).ToList(); big = LargePicture.Pack(noise, Enumerable.Repeat(4, 60).ToList()); p = LargePicture.Read(big);
            Ok("gif: never too large: " + big.Length + ", " + (p == null ? 0 : p.Frames) + " frames", big.Length <= LargePicture.MaxSize && p != null && p.Frames == 60 && p.At(2399) == 59 && p.At(2400) == 0);
            // colours come out nearly as they were
            var many = new byte[px * 3]; for (int i = 0; i < px; i++) { many[i * 3] = (byte)(i % 192); many[i * 3 + 1] = (byte)(i / 192); many[i * 3 + 2] = 90; } p = LargePicture.Read(LargePicture.Pack(new List<byte[]> { many, many }, new List<int> { 5, 5 }));
            using (var b = p.ToBitmap(1)) { byte[] back = Picture.ToBytes(b, LargePicture.Side); double off = Enumerable.Range(0, back.Length).Average(i => Math.Abs(back[i] - many[i])); Ok("gif: colours are off by " + off.ToString("0.0"), off < 6); }

            // a photo
            using (var pic = new Bitmap(300, 300)) using (var g = Graphics.FromImage(pic)) { g.Clear(Color.Red); g.FillEllipse(Brushes.Blue, 0, 0, 300, 300); big = LargePicture.Still(pic, new RectangleF(0, 0, 300, 300)); }
            p = LargePicture.Read(big); Ok("large photo: " + looks(0), p != null && p.Frames == 1 && big.Length == 4 + px * 3 && p.At(123456) == 0 && looks(0) == "blue blue blue");

            // what friends could send instead
            byte[] good2 = LargePicture.FromGif(RedToBlue(), new RectangleF(10, 0, 20, 20), 40), head = good2.Take(4 + 3 + 765).ToArray(), two2 = new byte[] { (byte)'P', (byte)'B', 1, 2, 5, 5 }.Concat(new byte[765]).ToArray();
            Func<byte[], Action<byte[]>, byte[]> with = (b, change) => { var x = (byte[])b.Clone(); change(x); return x; }; Ok("two frames by hand", LargePicture.Read(Packed(two2, new byte[2 * px])) != null);
            var wrong = new Dictionary<string, byte[]> { { "nothing", null }, { "empty", new byte[0] }, { "a small one", new byte[Picture.Size] }, { "noise", with(new byte[5000], x => rnd.NextBytes(x)) }, { "half of it", good2.Take(good2.Length / 2).ToArray() }, { "only its head", head }, { "a photo with one byte more", big.Concat(new byte[1]).ToArray() }, { "a photo with one byte less", big.Take(big.Length - 1).ToArray() },
                { "no frames", with(good2, x => x[3] = 0) }, { "too many frames", with(good2, x => x[3] = 151) }, { "another version", with(good2, x => x[2] = 2) }, { "too fast", with(good2, x => x[4] = 1) }, { "fewer pixels than it says", Packed(two2, new byte[2 * px - 1]) }, { "more pixels than it says", Packed(two2, new byte[2 * px + 1]) }, { "far more", Packed(two2, new byte[90 * 1000 * 1000]) },
                { "nothing before the first", Packed(two2, Enumerable.Repeat((byte)255, 2 * px).ToArray()) }, { "a sound", Tone(440, 500) }, { "a GIF", RedToBlue() }, { "too large", with(new byte[LargePicture.MaxSize + 1], x => good2.CopyTo(x, 0)) } };
            foreach (var x in wrong) { bool no = false; try { no = LargePicture.Read(x.Value) == null; } catch (Exception ex) { Console.WriteLine(ex); } Ok("not a large picture: " + x.Key, no); }
            bool calm = true; for (int i = 0; i < 300 && calm; i++) { var x = (byte[])good2.Clone(); for (int k = 0; k < 3; k++) x[rnd.Next(x.Length)] = (byte)rnd.Next(256); try { var q = LargePicture.Read(x); if (q != null) for (int k = 0; k < q.Frames; k++) q.ToBitmap(k).Dispose(); } catch (Exception ex) { calm = false; Console.WriteLine(ex); } } Ok("damaged ones do no harm", calm);
            foreach (string s in new[] { null, "", "x", new string('a', 20), new string('a', 20) + ".0", new string('a', 20) + ".-5", new string('a', 20) + ".10485761", new string('a', 20) + ".9.9", new string('z', 20) + ".9" }) Ok("not announced like that: " + s, Picture.ParseLarge(s) == null);
            var r = Picture.ParseLarge(new string('a', 20) + ".10485760"); Ok("announced", r != null && r.Size == 10485760 && Picture.PackLarge(r) == new string('a', 20) + ".10485760" && Picture.PackLarge(null) == "" && !SoundFormat.Known.Contains(r.Ext));

            // drawn, by the clock, or standing still when Windows asks for that
            using (var show = new Portrait(LargePicture.Read(good2))) using (var pic = new Bitmap(200, 200, System.Drawing.Imaging.PixelFormat.Format24bppRgb)) using (var g = Graphics.FromImage(pic))
            {
                var clock = Portrait.Clock; Func<long, int, string> at = (t, size) => { Portrait.Clock = () => t; g.Clear(Color.Black); show.Paint(g, new RectangleF(0, 0, size, size)); return Hue(pic, size / 4, size / 2) + " " + Hue(pic, size * 3 / 4, size / 2); };
                try
                {
                    foreach (int size in new[] { 22, 190 }) Ok("drawn at " + size + ": " + at(0, size) + ", " + at(60, size) + ", " + at(200, size), at(0, size) == "red red" && at(60, size) == "blue red" && at(200, size) == "blue blue" && at(2700, size) == "red red");
                    Ok("drawn again only when needed", show.Moved(0, 60) && !show.Moved(0, 40) && !show.Moved(200, 900)); Portrait.Calm = true; Ok("stands still if Windows says so", !show.Moved(0, 60) && at(60, 22) == "red red");
                }
                finally { Portrait.Calm = false; Portrait.Clock = clock; }
            }

            // kept: one's own next to the small one, friends' in their folder
            string home = Temp("large album"); byte[] small = Noise(1); string h = SoundFormat.Hash(good2); var album = new Album(home); Ok("album: large", album.SetMine(small, good2) && album.MyLarge.Hash == h && album.MyLarge.Size == good2.Length && album.MyHash == SoundFormat.Hash(small) && album.Mine.Moved(0, 60));
            var again = new Album(home); Ok("album: large, the next time", again.MyLarge != null && again.MyLarge.Hash == h && again.MyLargeBytes.SequenceEqual(good2) && again.Mine.Moved(0, 60)); string mine = Path.Combine(home, "picture-large.bin");
            File.WriteAllBytes(mine, new byte[99]); again = new Album(home); Ok("album: the large one was damaged", again.Mine != null && again.MyLarge == null && again.MyHash == SoundFormat.Hash(small)); Ok("album: only a small one", album.SetMine(Noise(2)) && album.MyLarge == null && !File.Exists(mine) && !album.Mine.Moved(0, 60));
            album.SetMine(small, good2); Ok("album: both removed", album.SetMine(null) && !File.Exists(mine) && new Album(home).MyLarge == null && album.MyLargeBytes == null);
            album.Add(h, good2, true); Ok("album: a friend's large one", album.Find(h) != null && new Album(home).Find(h) != null && new Album(home).Find(h).Moved(0, 60) && File.Exists(Path.Combine(Path.Combine(home, "pictures"), h + ".big")));
            File.WriteAllBytes(Path.Combine(Path.Combine(home, "pictures"), h + ".big"), big); Ok("album: not another large one in its place", new Album(home).Find(h) == null); album.Add(new string('b', 20), new byte[500], true); Ok("album: nothing else as a large one", album.Find(new string('b', 20)) == null);
            Directory.Delete(home, true); Directory.Delete(dir, true);
        }

        /// Homes whose routers work like most do: a program has the same door while it keeps sending, another one after a
        /// break, and through it come only answers from where it sent something a moment ago.
        class Street
        {
            class House { public Net Net; public IPAddress Ip; public int Port; public DateTime Last; public Dictionary<string, DateTime> To = new Dictionary<string, DateTime>(); }
            static readonly IPEndPoint Server = new IPEndPoint(IPAddress.Parse("198.51.100.1"), 3478), Other = new IPEndPoint(IPAddress.Parse("198.51.100.2"), 3478);
            readonly List<House> houses = new List<House>(); int next = 20000; public int CloseMs = 6000; public volatile bool Wild; // Wild: the server sees another door each time
            public void Add(Net n) { var h = new House { Net = n, Ip = IPAddress.Parse("203.0.113." + (houses.Count + 1)) }; lock (houses) houses.Add(h); n.StunServers = new[] { Server.ToString(), Other.ToString() }; n.Router = (d, to) => Out(h, d, to); }

            void Out(House h, byte[] d, IPEndPoint to)
            {
                IPEndPoint from; House other = null; int port;
                lock (houses)
                {
                    var now = DateTime.UtcNow; Func<DateTime, bool> open = t => (now - t).TotalMilliseconds < CloseMs;
                    if (!open(h.Last)) { h.Port = next += 7; h.To.Clear(); }
                    h.Last = now; h.To[to.ToString()] = now; from = new IPEndPoint(h.Ip, h.Port); port = Wild ? next += 7 : h.Port;
                    if (!to.Equals(Server) && !to.Equals(Other)) { DateTime sent; other = houses.FirstOrDefault(x => x.Ip.Equals(to.Address) && x.Port == to.Port && open(x.Last) && x.To.TryGetValue(from.ToString(), out sent) && open(sent)); if (other == null) return; }
                }
                if (other != null) { ThreadPool.QueueUserWorkItem(_ => other.Net.OnDatagram(d, from)); return; }
                byte[] a = h.Ip.GetAddressBytes(), r = new byte[32]; Buffer.BlockCopy(d, 0, r, 0, 20); r[0] = 1; r[1] = 1; r[3] = 12; r[21] = 0x20; r[23] = 8; r[25] = 1; r[26] = (byte)(port >> 8 ^ 0x21); r[27] = (byte)(port ^ 0x12); for (int i = 0; i < 4; i++) r[28 + i] = (byte)(a[i] ^ r[4 + i]);
                lock (h.To) h.Net.OnDatagram(r, to);
            }
        }

        /// Friends reach each other directly, however long somebody was alone in the room before.
        static void DoorChecks()
        {
            var relay = new FakeRelay(); var street = new Street(); Func<string, int, Giver> home = (name, ms) => { var g = new Giver(name, FakeRelay.Url, false); street.Add(g.Net); g.Net.DoorMs = ms; return g; };
            Action quiet = () => { int last = -1; do { last = relay.Messages; Thread.Sleep(2000); } while (relay.Messages != last); }; const int never = int.MaxValue;
            // as it was: the address is only asked for when coming in, and the door has closed when the friend knocks
            var ann = home("Ann", never); var ben = home("Ben", never); var room = new Room(Room.NewCode()); ann.Net.Join(room); Thread.Sleep(7000); ben.Net.Join(new Room(room.Code));
            Ok("door: they hear of each other", Wait(() => ann.Box.Sees(1, false) && ben.Box.Sees(1, false), 8000)); Thread.Sleep(6000); Ok("door: closed after a while alone", ann.Box.Sees(1, false) && ben.Box.Sees(1, false));
            ann.Net.DoorMs = ben.Net.DoorMs = 2000; Ok("door: found again, also later", Wait(() => ann.Box.Sees(1, true) && ben.Box.Sees(1, true), 10000));
            // as it is now
            var cy = home("Cy", 2000); var dan = home("Dan", 2000); var all = new[] { cy, dan, ann }; room = new Room(Room.NewCode()); cy.Net.Join(room); Thread.Sleep(7000); dan.Net.Join(new Room(room.Code)); Ok("door: open after a while alone", Wait(() => cy.Box.Sees(1, true) && dan.Box.Sees(1, true), 8000));
            ann.Net.Join(new Room(room.Code)); Ok("door: and for a third one", Wait(() => all.All(q => q.Box.Sees(2, true)), 8000)); quiet(); int m0 = relay.Messages; Thread.Sleep(7000); Ok("door: costs nothing on the relay: " + (relay.Messages - m0), relay.Messages == m0 && all.All(q => q.Box.Sees(2, true)));
            ann.Net.Play(); Ok("door: a press goes directly", Wait(() => cy.Box.Count == 1 && dan.Box.Count == 1, 3000) && relay.Messages == m0);
            // a router that shows another door each time, and a friend who can't be reached: told only now and then
            cy.Net.FromRelay(room.Topic, Convert.ToBase64String(room.Seal(Encoding.UTF8.GetBytes("ALSO|00000000000000fa|Far|203.0.113.99:5000|-|" + Net.NowS())))); street.Wild = true; Thread.Sleep(9000); int told = relay.Messages - m0; Ok("door: another one each time: " + told, told >= 1 && told <= 2);
            // whoever hides the address asks nobody for it
            var eve = home("Eve", 300); int asked = 0; var way = eve.Net.Router; eve.Net.Router = (d, to) => { asked++; way(d, to); }; eve.Net.SetHidden(true); eve.Net.Join(new Room(room.Code)); Wait(() => eve.Net.Friends().Count > 0, 8000); Thread.Sleep(1500); Ok("door: hidden stays hidden: " + asked, asked == 0 && eve.Net.Friends().All(f => !f.Direct));

            // why somebody is on the relay
            Func<Giver, string, RelayReason> why = (q, name) => { var x = q.Net.Friends().FirstOrDefault(f => f.Name == name); return x == null ? RelayReason.None : x.Reason; }; Action<Giver, string, string, string> comes = (q, id, name, where) => q.Net.FromRelay(room.Topic, Convert.ToBase64String(room.Seal(Encoding.UTF8.GetBytes("ALSO|" + id + "|" + name + "|" + where + "|" + Net.NowS()))));
            foreach (var q in new[] { ann, cy, dan, eve }) q.Net.TryingFor = 2; Ok("why: we hide: " + why(eve, "Cy"), eve.Net.Friends().All(f => f.Reason == RelayReason.WeHide)); Ok("why: they hide", Wait(() => why(cy, "Eve") == RelayReason.TheyHide, 8000)); Ok("why: no reason needed", why(cy, "Dan") == RelayReason.None);
            street.Wild = false; foreach (var q in new[] { ann, ben, cy, dan }) q.Net.Dispose(); var hal = home("Hal", 60000); hal.Net.TryingFor = 2; hal.Net.Join(new Room(room.Code)); Wait(() => hal.Net.Friends().Count > 0, 8000); comes(hal, "00000000000000fb", "Near", "203.0.113.98:5000|192.168.1.7:5000"); comes(hal, "00000000000000fc", "Mute", "-|192.168.1.8:5000"); Ok("why: first it tries", why(hal, "Near") == RelayReason.Trying);
            Ok("why: nothing gets through: " + why(hal, "Near"), Wait(() => why(hal, "Near") == RelayReason.Blocked, 6000)); Ok("why: they have no address: " + why(hal, "Mute"), Wait(() => why(hal, "Mute") == RelayReason.TheyFindNothing, 6000)); quiet(); m0 = relay.Messages; string near = hal.Net.Friends().First(f => f.Name == "Near").Id; Ok("why: tries again", hal.Net.TryAgain(near) && why(hal, "Near") == RelayReason.Trying && !hal.Net.TryAgain(near) && !hal.Net.TryAgain("nobody") && !eve.Net.TryAgain(eve.Net.Friends()[0].Id));
            Ok("why: and says so again", Wait(() => why(hal, "Near") == RelayReason.Blocked, 6000)); Ok("why: that cost nothing: " + (relay.Messages - m0), relay.Messages == m0); street.Wild = true; hal.Net.TryAgain(near); Ok("why: a strict router: " + why(hal, "Near"), Wait(() => why(hal, "Near") == RelayReason.StrictRouter, 8000)); street.Wild = false;
            var ivy = home("Ivy", 2000); ivy.Net.TryingFor = 2; ivy.Net.Router = (d, to) => { }; ivy.Net.Join(new Room(room.Code)); Wait(() => ivy.Net.Friends().Count > 0, 12000); comes(ivy, "00000000000000fb", "Near", "203.0.113.98:5000|-"); Ok("why: we have no address: " + why(ivy, "Near"), Wait(() => why(ivy, "Near") == RelayReason.WeFindNothing, 8000));
            // two who missed each other, as with v2.7: trying again finds the way
            var jon = home("Jon", never); var kim = home("Kim", never); room = new Room(Room.NewCode()); jon.Net.TryingFor = kim.Net.TryingFor = 2; jon.Net.Join(room); Thread.Sleep(7000); kim.Net.Join(new Room(room.Code)); Ok("why: they missed each other", Wait(() => why(jon, "Kim") == RelayReason.Blocked, 12000)); Ok("why: trying again finds the way", jon.Net.TryAgain(jon.Net.Friends()[0].Id) && Wait(() => jon.Box.Sees(1, true) && kim.Box.Sees(1, true), 10000));
            foreach (var q in new[] { eve, hal, ivy, jon, kim }) q.Net.Dispose(); relay.Stop();
        }

        /// The delay of friends who are connected through the relay, and what measuring it costs.
        static void DelayChecks()
        {
            var relay = new FakeRelay { LateMs = 150 }; var room = new Room(Room.NewCode()); var ann = new Giver("Ann", FakeRelay.Url, true); var ben = new Giver("Ben", FakeRelay.Url, true); var cy = new Giver("Cy", FakeRelay.Url, true); var all = new[] { ann, ben, cy };
            Func<Giver, string, int> delay = (who, name) => who.Net.Friends().Where(f => f.Name == name).Select(f => f.Rtt).DefaultIfEmpty(-2).First(); foreach (var q in all) q.Net.EchoMs = 1500;
            ann.Net.Join(room); Wait(() => relay.Messages == 1, 10000); ben.Net.Join(new Room(room.Code)); Ok("relay delay: whoever comes in sees it: " + delay(ben, "Ann"), Wait(() => delay(ben, "Ann") >= 0, 10000)); Ok("relay delay: and is seen with one: " + delay(ann, "Ben"), Wait(() => delay(ann, "Ben") >= 0, 10000));
            foreach (int ms in new[] { delay(ben, "Ann"), delay(ann, "Ben") }) Ok("relay delay: both ways: " + ms, ms >= 290 && ms < 3000);
            relay.Settled(ann.Box, ben.Box); int m0 = relay.Messages; Ok("relay delay: costs one message: " + m0, m0 == 4); Thread.Sleep(2500); Ok("relay delay: and no more", relay.Messages == m0);
            cy.Net.Join(new Room(room.Code)); Ok("relay delay: a third one", Wait(() => all.All(q => q.Net.Friends().Count == 2 && q.Net.Friends().All(f => f.Rtt >= 290 && f.Rtt < 3000 && !f.Direct)), 15000)); relay.Settled(all.Select(q => q.Box).ToArray()); Ok("relay delay: one for both: " + (relay.Messages - m0), relay.Messages - m0 == 4);
            // each press measures it again, without another message
            relay.LateMs = 600; m0 = relay.Messages; ann.Net.Play(); Wait(() => ben.Box.Count == 1, 5000); Thread.Sleep(200); ben.Net.Play(); Ok("relay delay: new with each press: " + delay(ann, "Ben"), Wait(() => delay(ann, "Ben") >= 1190, 6000) && delay(ann, "Ben") < 5000 && relay.Messages - m0 == 2); relay.LateMs = 0;
            // made by hand: no delay out of that
            Action<string> toAnn = t => ann.Net.FromRelay(room.Topic, Convert.ToBase64String(room.Seal(Encoding.UTF8.GetBytes(t)))); int n = 0; long far = Net.NowMs() + 200000; string cyId = cy.Net.Id;
            Action<long, string> echo = (clock, back) => toAnn("ECHO|" + cyId + "|Cy|" + Net.NowS() + "|" + clock + ";" + back); echo(far, ann.Net.Id + ":" + (Net.NowMs() - 7000)); int was = delay(ann, "Cy"); Ok("relay delay: by hand: " + was, was >= 7000 && was < 7500);
            foreach (string back in new[] { "", "x", ann.Net.Id, ann.Net.Id + ":", ann.Net.Id + ":x", ann.Net.Id + ":-5", ann.Net.Id + ":0", ann.Net.Id + ":" + long.MaxValue, "00000000000000ab:5", ann.Net.Id + ":" + (Net.NowMs() - 20000) }) { echo(far + ++n, back); Ok("relay delay: not from " + back, delay(ann, "Cy") == was); }
            echo(far, ann.Net.Id + ":" + (Net.NowMs() - 3000)); Ok("relay delay: an old one again", delay(ann, "Cy") == was); foreach (long clock in new[] { 1L << 49, long.MaxValue, far + 900000, -5 }) { echo(clock, ann.Net.Id + ":" + (Net.NowMs() - 3000)); Ok("relay delay: a clock that can't be: " + clock, delay(ann, "Cy") == was); }
            echo(far + ++n, ann.Net.Id + ":" + (Net.NowMs() - 3000)); Ok("relay delay: and the right one still counts", delay(ann, "Cy") >= 3000 && delay(ann, "Cy") < 3500);
            toAnn("ECHO|00000000000000ab|Nobody|" + Net.NowS() + "|5"); toAnn("ECHO|" + cyId); Ok("relay delay: nobody new from that", ann.Net.Friends().Count == 2);
            foreach (var q in all) q.Net.Dispose(); relay.Stop();
        }

        /// The totals from 0 again: for everyone, also for who comes later, was away or has an older version.
        static void TotalChecks()
        {
            var room = new Room(Room.NewCode()); var ann = new Box("Ann", "memory", true, false); var ben = new Box("Ben", "memory", true, false); var cy = new Box("Cy", "memory", true, true); var all = new[] { ann, ben, cy }; var told = new List<string>();
            foreach (var q in all) { var q2 = q; q.Net.MatchStarted += (who, me, total) => { lock (told) told.Add(q2.Net.Name + " " + who + " " + me + " " + total); }; }
            Func<Box, string, string> seen = (who, name) => who.Net.Friends().Where(f => f.Name == name).Select(f => f.Match + "/" + f.Presses).DefaultIfEmpty("-").First(); Func<Box, string> own = who => who.Net.Match + "/" + who.Net.Presses;
            ann.Net.Join(room, true); ben.Net.Join(new Room(room.Code)); cy.Net.Join(new Room(room.Code)); Wait(() => all.All(q => q.Net.Friends().Count == 2) && !ben.Net.CanReset, 8000);
            ann.Net.Play(); Thread.Sleep(450); ann.Net.Play(); Thread.Sleep(450); cy.Net.Play(); Thread.Sleep(450); Ok("total: before", Wait(() => seen(ben, "Ann") == "2/2" && seen(ann, "Cy") == "1/1", 5000)); ann.Net.ResetMatch(); Ok("total: goes on in a new match", Wait(() => seen(ben, "Ann") == "0/2" && own(cy) == "0/1", 5000)); Thread.Sleep(300);
            lock (told) told.Clear(); Ok("total: only the creator", !ben.Net.ResetMatch(true) && !cy.Net.ResetMatch(true) && ann.Net.ResetMatch(true)); Ok("total: all at 0", Wait(() => all.All(q => own(q) == "0/0" && q.Net.Friends().All(f => f.Match == 0 && f.Presses == 0)), 5000)); Thread.Sleep(600);
            lock (told) Ok("total: told once: " + string.Join(", ", told), told.Count == 3 && told.Contains("Ann Ann True True") && told.Contains("Ben Ann False True") && told.Contains("Cy Ann False True"));
            cy.Net.Play(); Thread.Sleep(450); Ok("total: counts again", Wait(() => seen(ann, "Cy") == "1/1" && seen(ben, "Cy") == "1/1" && own(cy) == "1/1", 5000)); ann.Net.ResetMatch(); Ok("total: and goes on in the next match", Wait(() => seen(ben, "Cy") == "0/1" && own(cy) == "0/1", 5000));
            // somebody who pressed it elsewhere before, and somebody who was away meanwhile
            var dee = new Box("Dee", "memory", true, false); dee.Net.Join(new Room(Room.NewCode())); dee.Net.Play(); Ok("total: Dee elsewhere", own(dee) == "1/1"); dee.Net.Join(new Room(room.Code)); Ok("total: a late joiner starts at 0", Wait(() => own(dee) == "0/0" && seen(ann, "Dee") == "0/0" && seen(cy, "Dee") == "0/0" && seen(dee, "Cy") == "0/1", 8000));
            ben.Net.Play(); Thread.Sleep(450); ben.Net.Leave(500); ann.Net.ResetMatch(true); Thread.Sleep(300); ben.Net.Join(new Room(room.Code)); Ok("total: reset while away", Wait(() => own(ben) == "0/0" && seen(ann, "Ben") == "0/0" && seen(ben, "Cy") == "0/0", 8000)); cy.Net.Join(new Room(room.Code)); Ok("total: kept after joining again", Wait(() => own(cy) == "0/0" && seen(ann, "Cy") == "0/0", 8000));
            ben.Net.Play(); Wait(() => seen(ann, "Ben") == "1/1", 5000); ben.Net.Join(new Room(Room.NewCode())); Ok("total: goes along into another room", own(ben) == "0/1");
            // an older version, which knows matches but no totals from 0; and one that doesn't know matches either
            Func<string, string> box = t => Convert.ToBase64String(room.Seal(Encoding.UTF8.GetBytes(t))); long no = Net.NowS() + 200; ann.Net.FromRelay(room.Topic, box("RESET|00000000000000bb|Old|" + Net.NowS() + "|" + no)); Ok("total: an older version starts only a match", ann.Net.Match == 0);
            ann.Net.FromRelay(room.Topic, box("HERE|00000000000000bb|Old|-|-|" + Net.NowS() + "|7|||" + no + ".6.0")); ann.Net.FromRelay(room.Topic, box("PLAY|00000000000000bb|Old|8|" + Net.NowS() + "||" + no + ".6.0")); Ok("total: of an older version: " + seen(ann, "Old"), seen(ann, "Old") == "2/1"); ann.Net.ResetMatch(true); Ok("total: also from 0", seen(ann, "Old") == "0/0");
            // an older version passes on the match before we hear that the totals went along with it
            ann.Net.Play(); long both = Net.NowS() + 400; ann.Net.FromRelay(room.Topic, box("PLAY|00000000000000bb|Old|9|" + Net.NowS() + "||" + both + ".9.0")); Ok("total: only the match so far", own(ann).StartsWith("0/") && own(ann) != "0/0"); lock (told) told.Clear();
            ann.Net.FromRelay(room.Topic, box("RESET|00000000000000dd|Fay|" + Net.NowS() + "|" + both + "|all")); ann.Net.FromRelay(room.Topic, box("RESET|00000000000000dd|Fay|" + Net.NowS() + "|" + both + "|all")); lock (told) Ok("total: and then the totals: " + string.Join(", ", told), own(ann) == "0/0" && told.Where(x => x.StartsWith("Ann ")).SequenceEqual(new[] { "Ann Fay False True" }));
            // rubbish, and news of it by way of somebody else
            foreach (string x in new[] { "x", "1", "-5.0", "5.-1", "1.2.3", long.MaxValue + ".0", (Net.NowS() + 99999) + ".0" }) { ann.Net.FromRelay(room.Topic, box("PLAY|00000000000000bb|Old|9|" + Net.NowS() + "|||" + x)); Ok("total: ignores " + x, own(ann) == "0/0"); }
            ann.Net.Play(); lock (told) told.Clear(); long next = Net.NowS() + 600; ann.Net.FromRelay(room.Topic, box("ALSO|00000000000000bb|Old|-|-|" + Net.NowS() + "|9|||" + next + ".9.0|" + next + ".9")); Ok("total: heard of by way of somebody else: " + string.Join(", ", told), own(ann) == "0/0" && seen(ann, "Old") == "0/0" && told.Where(x => x.StartsWith("Ann ")).SequenceEqual(new[] { "Ann  False True" }));
            // two have been here for long, and somebody whose PC slept comes back with a number from yesterday
            var home = new Room(Room.NewCode()); var gil = new Box("Gil", "memory", true, false); var hal = new Box("Hal", "memory", true, false); int over = 0; gil.Net.Ended += r => Interlocked.Increment(ref over); gil.Net.NewHereMs = hal.Net.NewHereMs = 0;
            Action<string> toGil = t => gil.Net.FromRelay(home.Topic, Convert.ToBase64String(home.Seal(Encoding.UTF8.GetBytes(t)))); gil.Net.Join(home); hal.Net.Join(new Room(home.Code)); Wait(() => gil.Net.Friends().Count == 1 && hal.Net.Friends().Count == 1, 8000);
            gil.Net.Play(); Thread.Sleep(450); hal.Net.Play(); Thread.Sleep(450); hal.Net.Play(); Wait(() => seen(gil, "Hal") == "2/2", 5000); long old = Net.NowS() - 40000;
            toGil("HERE|00000000000000ac|Vic|-|-|" + Net.NowS() + "|7"); toGil("PLAY|00000000000000ac|Vic|8|" + Net.NowS()); Ok("total: Vic has an older version: " + seen(gil, "Vic"), seen(gil, "Vic") == "1/8"); toGil("HERE|00000000000000ab|Ida|-|-|" + Net.NowS() + "|7|||" + old + ".4.0|" + old + ".2");
            Ok("total: an old number takes nothing away: " + own(gil) + " " + seen(gil, "Hal") + " " + seen(gil, "Ida"), Wait(() => own(gil) == "1/1" && seen(gil, "Hal") == "2/2" && seen(gil, "Ida") == "3/5", 9000) && over == 0);
            Ok("total: nor when all know it", Wait(() => hal.Net.Match == 2 && hal.Net.Presses == 2 && seen(hal, "Gil") == "1/1", 8000)); Thread.Sleep(4500); Ok("total: nor later", Wait(() => own(gil) == "1/1" && seen(gil, "Hal") == "2/2" && own(hal) == "2/2", 8000) && over == 0);
            old += 100; toGil("HERE|00000000000000ab|Ida|-|-|" + Net.NowS() + "|7|||" + old + ".5.0|" + old + ".5"); Ok("total: nor another old one: " + own(gil) + " " + seen(gil, "Vic") + " " + seen(gil, "Ida"), Wait(() => own(gil) == "1/1" && seen(gil, "Hal") == "2/2" && seen(gil, "Ida") == "2/2" && seen(gil, "Vic") == "1/8", 9000) && over == 0);
            long now2 = Net.NowS() + 5; toGil("HERE|00000000000000ab|Ida|-|-|" + Net.NowS() + "|7|||" + now2 + ".7.0|" + now2 + ".7"); Ok("total: a new one does", own(gil) == "0/0" && seen(gil, "Ida") == "0/0" && over == 2); gil.Net.Dispose(); hal.Net.Dispose();
            foreach (var q in all) q.Net.Dispose(); dee.Net.Dispose();
        }

        /// How matches ended: noted down, saved, and shown.
        static void HistoryChecks()
        {
            string dir = Temp("history"), file = Path.Combine(dir, "history.txt"); var day = new DateTime(2026, 3, 4, 20, 0, 0, DateTimeKind.Utc);
            Func<int, bool, int, Result> result = (minute, total, n) => new Result { When = day.AddMinutes(minute), Total = total, By = "Ann", Scores = Result.Sorted(new[] { new Score { Name = "Ben", Presses = 1 }, new Score { Name = "Ann", Presses = n } }) };
            var h = new History(dir); Ok("history: empty", h.Count == 0 && !File.Exists(file)); Ok("history: saves", h.Add(result(0, false, 5)) && h.Add(result(7, false, 0)) && h.Add(result(7, true, 5)) && h.Count == 3);
            var again = new History(dir); Ok("history: the next time", again.Count == 3 && again[0].Total && again[0].When == day.AddMinutes(7) && again[1].Scores[0].Name == "Ben" && again[2].Scores[0].Name == "Ann" && again[2].Scores[0].Presses == 5 && again[2].Sum == 6 && again[2].By == "Ann" && again[2].When.Kind == DateTimeKind.Utc);
            Ok("history: nothing of nothing", h.Add(new Result { When = day.AddMinutes(9), Scores = new[] { new Score { Name = "Ann" } } }) && h.Count == 3); var soon = result(7, false, 9); soon.When = soon.When.AddSeconds(4); Ok("history: nothing that short", h.Add(soon) && h.Count == 3);
            string kept = File.ReadAllText(file); File.WriteAllText(file, "rubbish\r\n\r\n|||||\r\n2026-13-40 00:00:00|match|Ann|Ann|1\r\n2026-03-04 20:00:00|match|Ann\r\n2026-03-04 20:00:00|match|Ann|Ann\r\n2026-03-04 20:00:00|match|Ann|Ann|x\r\n2026-03-04 20:00:00|match|Ann|Ann|-1\r\n2026-03-04 20:00:00|party|Ann|Ann|1\r\n" + kept); Ok("history: rubbish is skipped", new History(dir).Count == 3);
            for (int i = 0; i < 250; i++) h.Add(result(20 + i, false, i + 1)); again = new History(dir); Ok("history: the last 200", h.Count == 200 && again.Count == 200 && again[0].Sum == 251 && again[199].Sum == 52);
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) { var no = new History(dir); Ok("history: in use", no.Count == 0 && !no.Add(result(900, false, 1)) && no.Count == 1); } Ok("history: and not lost by that", new History(dir).Count == 200);
            string odd = new Result { When = day, By = "", Scores = new[] { new Score { Name = "\u4E16 x=1;y", Presses = 3 } } }.Save(); Ok("history: odd names", Result.Load(odd) != null && Result.Load(odd).Scores[0].Name == "\u4E16 x=1;y" && Result.Load(odd).By == "");
            using (var list = new PastMatches(h, 0, 0, 549, 128)) using (var pic = new Bitmap(549, 128)) { list.CreateControl(); list.DrawToBitmap(pic, new Rectangle(0, 0, 549, 128)); list.ScrollBy(3); Ok("history: scrolls", list.TopRow == 3); list.ScrollBy(999); Ok("history: to its end", list.TopRow == 196); list.ScrollBy(-999); Ok("history: and back", list.TopRow == 0); }
            Directory.Delete(dir, true);

            // everyone notes the same, whether they are connected directly or not
            var room = new Room(Room.NewCode()); var ann = new Box("Ann", "memory", true, false); var ben = new Box("Ben", "memory", true, false); var cy = new Box("Cy", "memory", true, true); var all = new[] { ann, ben, cy }; var noted = new List<string>();
            foreach (var q in all) { var q2 = q; q.Net.Ended += r => { lock (noted) noted.Add(q2.Net.Name + ": " + (r.Total ? "total " : "match ") + string.Join(" ", r.Scores.Select(x => x.Name + x.Presses)) + " by " + r.By); }; }
            Func<string, bool> has = x => { lock (noted) return noted.Contains(x); }; Func<string> dump = () => { lock (noted) return string.Join(" / ", noted); };
            ann.Net.Join(room, true); ben.Net.Join(new Room(room.Code)); cy.Net.Join(new Room(room.Code)); Wait(() => all.All(q => q.Net.Friends().Count == 2), 8000);
            foreach (var q in new[] { ben, ann, ben, cy }) { q.Net.Play(); Thread.Sleep(450); } Wait(() => all.All(q => q.Net.Match + q.Net.Friends().Sum(f => f.Match) == 4), 5000);
            ann.Net.ResetMatch(); Ok("history: all three note it: " + dump(), Wait(() => all.All(q => has(q.Net.Name + ": match Ben2 Ann1 Cy1 by Ann")), 5000)); Thread.Sleep(300); lock (noted) { Ok("history: once each", noted.Count == 3); noted.Clear(); }
            cy.Net.Play(); Thread.Sleep(450); Wait(() => all.All(q => q.Net.Match + q.Net.Friends().Sum(f => f.Match) == 1), 5000); ann.Net.ResetMatch(true); Ok("history: the totals as well: " + dump(), Wait(() => all.All(q => has(q.Net.Name + ": match Cy1 Ann0 Ben0 by Ann") && has(q.Net.Name + ": total Ben2 Cy2 Ann1 by Ann")), 5000)); Thread.Sleep(300); lock (noted) { Ok("history: both once", noted.Count == 6); noted.Clear(); }
            // a new match we only hear of with somebody's next press: that one doesn't belong to the old match
            Action<string> toAnn = t => ann.Net.FromRelay(room.Topic, Convert.ToBase64String(room.Seal(Encoding.UTF8.GetBytes(t)))); long no2 = Net.NowS() + 300; string kim = "00000000000000cc";
            toAnn("HERE|" + kim + "|Kim|-|-|" + Net.NowS() + "|4|||" + (no2 - 1) + ".0.0"); lock (noted) noted.Clear(); toAnn("PLAY|" + kim + "|Kim|6|" + Net.NowS() + "||" + no2 + ".5.0"); Ok("history: heard of late: " + dump(), has("Ann: match Kim5 Ann0 Ben0 Cy0 by "));
            // nothing about a match that was going on before one came in
            ann.Net.Play(); Thread.Sleep(600); /* now the others know of it too */ var dee = new Box("Dee", "memory", true, false); int notes = 0; dee.Net.Ended += r => Interlocked.Increment(ref notes); dee.Net.Join(new Room(room.Code)); Wait(() => dee.Net.Friends().Count == 3, 8000); Thread.Sleep(500); Ok("history: not of what was before", notes == 0);
            foreach (var q in all) q.Net.Dispose(); dee.Net.Dispose();
        }

        /// Something like a photo: a person in front of a wall.
        static Bitmap Someone(int w, int h, Color wall, Color shirt)
        {
            var pic = new Bitmap(w, h); float s = h / 100f, m = w / 2f;
            using (var g = Graphics.FromImage(pic)) using (var skin = new SolidBrush(Color.FromArgb(224, 172, 140))) using (var hair = new SolidBrush(Color.FromArgb(60, 40, 30))) using (var top = new SolidBrush(shirt))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.Clear(wall);
                g.FillEllipse(top, m - 36 * s, 72 * s, 72 * s, 70 * s); g.FillEllipse(hair, m - 23 * s, 14 * s, 46 * s, 50 * s); g.FillEllipse(skin, m - 19 * s, 24 * s, 38 * s, 46 * s);
            }
            return pic;
        }

        /// Pictures in the window: the question, the list, and cutting one's own.
        static void FaceChecks(string pictures)
        {
            string data = Temp("faces"), ini = Path.Combine(data, "PartySoundboard.ini"); Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", data);
            try
            {
                File.WriteAllText(ini, "name=Ann\r\nvolume=0"); const string code = "K7Q2-M9XD-4PTW"; byte[] face;
                string ago = DateTime.UtcNow.AddMinutes(-9).ToString("yyyy-MM-dd HH:mm:ss"); File.WriteAllLines(Path.Combine(data, "history.txt"), new[] { "2026-01-30 21:10:00|match|Ann|Ben|31|Ann|28|Chris|12|Dee|7|Emma|5|Finn|3|Gus|1|Hal|0", "2026-01-30 21:24:00|match||Ann|9|Ben|9", "2026-01-30 21:24:00|total|Ann|Ben|40|Ann|37|Chris|12", ago + "|match|Ann|" + new string('\u4E16', 24) + "|14|Ann|6", ago + "|total|Ann|Ann|1" });
                using (var pic = Someone(96, 96, Color.SteelBlue, Color.Gold)) using (var small = Picture.Draw(pic, new RectangleF(0, 0, 96, 96), 96, 96)) face = Picture.ToBytes(small); string h = SoundFormat.Hash(face);
                var f = new MainForm(new[] { "--local" }); f.Show(); PumpFor(200); f.JoinRoom(new Room(code)); Func<int, string> row = i => f.List.Rows.Length > i && f.List.Rows[i].Length > 3 ? f.List.Rows[i][3] : "?";
                var ben = new Giver("Ben", "memory", false); ben.Files[h] = face; ben.Net.SetPicture(h); ben.Net.Join(new Room(code));
                Ok("faces: asks once: " + f.OfferText, PumpUntil(() => f.OfferText == "Ben has a picture. Show friends' pictures?", 8000) && row(1) == ""); PumpFor(1200); Ok("faces: nothing before the answer", row(1) == "" && !Directory.Exists(Path.Combine(data, "pictures")));
                f.Answer(true); Ok("faces: Ben's shows", PumpUntil(() => row(1) == h, 10000) && File.Exists(Path.Combine(Path.Combine(data, "pictures"), h + ".bin"))); Ok("faces: no more questions: " + f.OfferText, f.OfferText == "Sounds from friends show up here.");
                var show = All(f).OfType<Toggle>().Single(c => c.Text == "Show friends' pictures"); Ok("faces: the switch is on", show.Checked); show.Checked = false; Ok("faces: off", row(1) == "" && f.OfferText == "Sounds from friends show up here."); show.Checked = true; Ok("faces: on again", row(1) == h);

                // one's own
                f.ShowPage(2); PumpFor(50); foreach (var t in TooLong(f)) Ok("text fits (Settings with pictures): " + t, false); string before = Places(f), photo = Photo(Path.Combine(data, "me.png"), System.Drawing.Imaging.ImageFormat.Png, 0);
                f.CutPicture(ini); string noVideo = Converter.HasWindowsDecoders ? "That isn't a picture or a video that Windows can read." : "This Windows can't open videos. A GIF or a photo works."; PumpUntil(() => f.StatusText == noVideo, 8000); Ok("faces: not a picture: " + f.StatusText, f.StatusText == noVideo && !All(f).OfType<Cropper>().Any()); Fits(noVideo);
                f.CutPicture(photo); PumpFor(50); var cut = All(f).OfType<Cropper>().Single(); foreach (var t in TooLong(f)) Ok("text fits (cutting): " + t, false); Ok("faces: only the photo is seen", cut.Visible && All(f).OfType<FaceButton>().All(c => !c.Visible));
                PostMessageW(cut.View.Handle, 0x100, (IntPtr)0x1B, (IntPtr)1); PumpFor(100); Ok("faces: Esc closes it", !All(f).OfType<Cropper>().Any() && cut.IsDisposed && row(0) == "" && Places(f) == before);
                f.CutPicture(photo); f.ShowPage(0); PumpFor(50); Ok("faces: another page closes it too", !All(f).OfType<Cropper>().Any() && f.Page == 0);
                f.CutPicture(photo); cut = All(f).OfType<Cropper>().Single(); cut.View.MoveBy(1e6, 0); cut.Use(); PumpFor(100); byte[] mine = File.ReadAllBytes(Path.Combine(data, "picture.bin")); string my = SoundFormat.Hash(mine);
                using (var pic = Picture.ToBitmap(mine)) Ok("faces: mine: " + f.StatusText, Hue(pic, 5, 48) == "red" && Hue(pic, 90, 48) == "red" && row(0) == my && f.Page == 2 && Places(f) == before);
                Ok("faces: Ben hears of it", PumpUntil(() => ben.Net.Friends().Any(x => x.Picture == my), 8000)); ben.Net.Want(Picture.Ref(my), ben.Net.Friends()[0].Id); Ok("faces: and can have it", PumpUntil(() => ben.Has(Picture.Ref(my)) != null, 10000) && ben.Has(Picture.Ref(my)).SequenceEqual(mine));

                // Ben gets one that moves: it is fetched in place of the small one
                byte[] moves = LargePicture.FromGif(RedToBlue(), new RectangleF(10, 0, 20, 20), 40); string mh = SoundFormat.Hash(moves); f.ShowPage(0); ben.Files[mh] = moves; ben.Net.SetPicture(h, Picture.LargeRef(mh, moves.Length));
                Ok("gif: Ben's shows", PumpUntil(() => row(1) == mh && File.Exists(Path.Combine(Path.Combine(data, "pictures"), mh + ".big")), 10000));
                // the mouse on a picture, and away from it again
                Func<int, int> px = u => Look.Px(u); Action<Control, int, int> mouse = (c, x, y) => Mouse(c, 0x200, false, px(x), px(y)); Action<Control> leave = c => SendMessageW(c.Handle, 0x2A3, IntPtr.Zero, IntPtr.Zero); var near = f.Closeup;
                mouse(f.List, 15, FriendList.HeadRow + FriendList.Row + 18); Ok("closer: Ben's: " + near.AccessibleName, near.Visible && near.AccessibleName == "Ben's picture" && f.ClientRectangle.Contains(near.Bounds)); mouse(f.List, 200, FriendList.HeadRow + FriendList.Row + 18); Ok("closer: not beside it", !near.Visible);
                mouse(f.List, 15, FriendList.HeadRow + 18); Ok("closer: mine: " + near.AccessibleName, near.Visible && near.AccessibleName == "Ann's picture"); mouse(f.List, 15, 5); Ok("closer: not on the titles", !near.Visible); mouse(f.List, 15, FriendList.HeadRow + 3 * FriendList.Row + 5); Ok("closer: nobody there", !near.Visible);
                mouse(f.List, 15, FriendList.HeadRow + FriendList.Row + 18); leave(f.List); Ok("closer: gone with the mouse", !near.Visible); mouse(f.List, 15, FriendList.HeadRow + FriendList.Row + 18); f.ShowPage(2); Ok("closer: gone with the page", !near.Visible);
                var side = All(f).OfType<Rail>().Single(); mouse(side, 32, 548 - 30); Ok("closer: at the foot of the bar", near.Visible && near.AccessibleName == "Ann's picture" && f.ClientRectangle.Contains(near.Bounds)); leave(side); Ok("closer: gone from there", !near.Visible); f.ShowPage(0);
                ben.Net.Play(); PumpFor(300); var plays = All(f).OfType<Feed>().Single(); mouse(plays, 15, 16); Ok("closer: in recent plays: " + near.AccessibleName, near.Visible && near.AccessibleName == "Ben's picture"); leave(plays);
                mouse(f.List, 15, FriendList.HeadRow + FriendList.Row + 18); show.Checked = false; near.Step(0, 1); Ok("closer: gone when pictures are turned off", !near.Visible); show.Checked = true; Ok("gif: back when they are on again", row(1) == mh);
                // two friends with the same name, and a picture that arrives meanwhile
                using (var one = new Portrait(Noise(11))) using (var two = new Portrait(Noise(12)))
                {
                    int drawn = 0; Portrait now = one; InvalidateEventHandler again2 = (s, e) => drawn++; near.Invalidated += again2; var place = new Rectangle(100, 100, 22, 22); near.Show(f.List, place, "Friend", () => now, new Size(940, 548)); drawn = 0;
                    near.Show(f.List, place, "Friend", () => now, new Size(940, 548)); Ok("closer: the same isn't drawn again", drawn == 0); near.Show(f.List, place, "Friend", () => two, new Size(940, 548)); Ok("closer: somebody else with that name is", drawn > 0);
                    near.Show(f.List, place, "Friend", () => now, new Size(940, 548)); drawn = 0; now = two; near.Step(5, 5); Ok("closer: another picture is", drawn > 0); near.Invalidated -= again2; near.Away();
                }
                // another window comes in front while the mouse stays there: then nothing opens by itself
                leave(f.List); SendMessageW(f.Handle, 6, (IntPtr)1, IntPtr.Zero); mouse(f.List, 15, FriendList.HeadRow + FriendList.Row + 18); bool shown1 = near.Visible; SendMessageW(f.Handle, 6, IntPtr.Zero, IntPtr.Zero); Ok("closer: gone with the window", shown1 && !near.Visible);
                // (without letting Windows in between: the real mouse isn't there, so it would say that the mouse left)
                mouse(f.List, 15, FriendList.HeadRow + FriendList.Row + 18); Ok("closer: and stays away", !near.Visible); var other = f.List.Rows.Select(x => (string[])x.Clone()).ToArray(); other[0][2] = "99"; f.List.ShowRows(other); Ok("closer: also when the list changes", !near.Visible && f.List.Rows[0][2] == "99"); leave(f.List); mouse(f.List, 15, FriendList.HeadRow + FriendList.Row + 18); Ok("closer: and if the mouse was away meanwhile", !near.Visible); mouse(f.List, 17, FriendList.HeadRow + FriendList.Row + 18); Ok("closer: until the mouse moves", near.Visible); leave(f.List); SendMessageW(f.Handle, 6, (IntPtr)1, IntPtr.Zero);

                // one's own that moves
                string anim = Path.Combine(data, "me.gif"), own = Path.Combine(data, "picture-large.bin"); File.WriteAllBytes(anim, RedToBlue()); string mine1 = row(0); f.ShowPage(2);
                f.CutPicture(anim); cut = All(f).OfType<Cropper>().Single(); PumpFor(30); foreach (var t in TooLong(f)) Ok("text fits (cutting a gif): " + t, false); cut.Use(); foreach (var t in TooLong(f)) Ok("text fits (while it is cut): " + t, false); cut.Cancel(); PumpFor(1000); Ok("gif: cancelled while it is cut", row(0) == mine1 && !All(f).OfType<Cropper>().Any());
                f.CutPicture(anim); cut = All(f).OfType<Cropper>().Single(); cut.Use(); Ok("gif: mine: " + f.StatusText, PumpUntil(() => row(0) != mine1, 15000) && f.Page == 2 && LargePicture.Read(File.ReadAllBytes(own)).Frames == 3 && f.StatusText == "That's your picture now.");
                Ok("gif: Ben hears of it", PumpUntil(() => ben.Net.Friends().Any(x => x.Large != null && x.Large.Hash == SoundFormat.Hash(File.ReadAllBytes(own))), 8000)); var theirs = ben.Net.Friends()[0]; ben.Net.Want(theirs.Large, theirs.Id); Ok("gif: and can have it", PumpUntil(() => ben.Has(theirs.Large) != null, 10000) && LargePicture.Read(ben.Has(theirs.Large)).Frames == 3);

                // it plays while it is cut, unless another window is in front (or Windows asks for less motion, as on GitHub's PCs)
                Console.WriteLine("  animations are " + (Look.Moves ? "on" : "off") + " on this PC"); Portrait.Calm = false; f.CutPicture(anim); cut = All(f).OfType<Cropper>().Single(); Func<string> edge = () => Paint(cut.View.Photo, 2, 10); Ok("gif: plays while it is cut", PumpUntil(() => edge() == "blue", 5000) && PumpUntil(() => edge() == "red", 8000) && cut.View.Photo.Size == new Size(40, 20)); Ok("gif: all of it is chosen", cut.When != null && cut.When.From == 0 && cut.When.To == 2.7);
                SendMessageW(f.Handle, 6, IntPtr.Zero, IntPtr.Zero); Ok("gif: not behind other windows", cut.Paused); SendMessageW(f.Handle, 6, (IntPtr)1, IntPtr.Zero); Ok("gif: and again in front", !cut.Paused); cut.When.Begin(1); string whole = row(0); cut.Use(); Ok("gif: only the chosen part", PumpUntil(() => row(0) != whole, 15000) && LargePicture.Read(File.ReadAllBytes(own)).Frames == 1);
                f.CutPicture(anim); f.ShowPage(0); PumpFor(300); Ok("gif: closed while it plays", !All(f).OfType<Cropper>().Any()); f.ShowPage(2);
                string film = Video("a.mp4");
                if (Converter.HasWindowsDecoders)
                {
                    f.CutPicture(film); Ok("video: " + f.StatusText, f.StatusText == "Opening the video…"); f.ShowPage(0); Ok("video: not wanted any more: " + f.StatusText, f.StatusText != "Opening the video…"); PumpFor(1500); Ok("video: doesn't open then", !All(f).OfType<Cropper>().Any() && f.Page == 0);
                    f.CutPicture(film); SendMessageW(f.Handle, 6, IntPtr.Zero, IntPtr.Zero); Ok("video: opens behind another window, and waits", PumpUntil(() => All(f).OfType<Cropper>().Any(), 10000) && All(f).OfType<Cropper>().Single().Paused); SendMessageW(f.Handle, 6, (IntPtr)1, IntPtr.Zero); Ok("video: until that one is gone", !All(f).OfType<Cropper>().Single().Paused); f.ShowPage(2);
                    Func<bool> opened = () => { cut = All(f).OfType<Cropper>().SingleOrDefault(); return cut != null; }; Portrait.Calm = false; f.CutPicture(film); Ok("video: opens", PumpUntil(opened, 10000) && f.Page == 2 && f.StatusText == ""); foreach (var t in TooLong(f).Concat(Covered(f))) Ok("text fits (cutting a video): " + t, false);
                    Func<string> rightHalf = () => Paint(cut.View.Photo, 300, 80); Ok("video: plays while it is cut", PumpUntil(() => cut.View.Playing && cut.When.At > .3, 5000) && rightHalf() == "green" && cut.When.From == 0 && cut.When.To == 6);
                    // the line under it, with the mouse: its beginning, its end, and all of it
                    var w = cut.When; Action<int, int> pull = (a, b) => { Mouse(w, 0x201, true, px(a), px(16)); Mouse(w, 0x200, true, px(b), px(16)); Mouse(w, 0x202, false, px(b), px(16)); }; Func<string> part = () => w.From.ToString("0.0") + "-" + w.To.ToString("0.0");
                    pull(10, 160); Ok("video: from the middle: " + part(), part() == "3.0-6.0"); Ok("video: plays from there", PumpUntil(() => rightHalf() == "blue", 5000)); pull(318, 218); Ok("video: shorter: " + part(), part() == "3.0-4.0"); pull(189, 239); Ok("video: moved: " + part(), part() == "4.0-5.0"); pull(64, 64); Ok("video: a click brings it there: " + part(), part() == "0.5-1.5");
                    PostMessageW(w.Handle, 0x100, (IntPtr)0x27, (IntPtr)1); PumpFor(50); Ok("video: the arrow keys: " + part(), part() == "1.0-2.0"); w.End(4); w.Begin(2); foreach (var t in TooLong(f)) Ok("text fits (part of a video): " + t, false);
                    whole = row(0); cut.View.MoveBy(0, 0); var said = new HashSet<string>(); cut.Use(); foreach (var t in TooLong(f)) Ok("text fits (while a video is cut): " + t, false); Ok("video: mine: " + f.StatusText, PumpUntil(() => { var b = All(f).OfType<RoundButton>().FirstOrDefault(x => x.Text.StartsWith("Cutting")); if (b != null) said.Add(b.Text); return row(0) != whole; }, 30000) && f.StatusText == "That's your picture now." && f.Page == 2);
                    var film3 = LargePicture.Read(File.ReadAllBytes(own)); using (var b = film3.ToBitmap(0)) using (var c = film3.ToBitmap(film3.Frames - 1)) Ok("video: two seconds of it: " + film3.Frames, film3.Frames == 50 && Paint(b, 150, 80) == "green" && Paint(c, 150, 80) == "blue"); using (var b = Picture.ToBitmap(File.ReadAllBytes(Path.Combine(data, "picture.bin")))) Ok("video: the small one", Paint(b, 75, 40) == "green");
                    f.CutPicture(film); PumpUntil(opened, 10000); cut.Use(); cut.Cancel(); whole = row(0); PumpFor(1500); Ok("video: cancelled while it is cut", row(0) == whole && !All(f).OfType<Cropper>().Any());
                    f.CutPicture(film); f.CutPicture(photo); PumpFor(1500); Ok("video: the later one counts", All(f).OfType<Cropper>().Single().When == null); f.ShowPage(2);
                }

                // how it looks at every scale: the room, Settings and cutting
                string big = Path.Combine(data, "big.jpg"); using (var pic = Someone(1500, 1000, Color.DarkSeaGreen, Color.MidnightBlue)) pic.Save(big, System.Drawing.Imaging.ImageFormat.Jpeg);
                f.CutPicture(big); All(f).OfType<Cropper>().Single().Use(); ben.Net.Play(); PumpFor(500); f.Press(Combo.Tab); PumpFor(300);
                if (pictures != null) PumpUntil(() => !All(f).Any(c => c is Label && c.Text.StartsWith("Windows can't play")), 8000); // where there is no sound card
                foreach (float k in Scales)
                {
                    f.Rescale(k); string at = (int)Math.Round(k * 100) + "%";
                    foreach (string what in Converter.HasWindowsDecoders ? new[] { "room", "settings", "cutting", "video" } : new[] { "room", "settings", "cutting" })
                    {
                        if (what == "cutting") f.CutPicture(big); else if (what == "video") { Portrait.Calm = false; f.CutPicture(Video("big.mp4")); PumpUntil(() => All(f).OfType<Cropper>().Any(c => c.When != null && c.When.At > .5), 10000); double slow = 0; for (int i = 0; i < 60; i++) { var one = System.Diagnostics.Stopwatch.StartNew(); Pump(); slow = Math.Max(slow, one.Elapsed.TotalMilliseconds); } Console.WriteLine("  playing at " + at + ": the window is busy for " + (int)slow + " ms at most"); Ok("video: the window has time for the mouse at " + at + ": " + (int)slow, slow < 1000); } else f.ShowPage(what == "room" ? 0 : 2);
                        PumpFor(30); foreach (var t in TooLong(f)) Ok("text fits (faces, " + what + ", " + at + "): " + t, false); foreach (var t in Covered(f)) Ok("faces, " + what + ", " + at + ", " + t, false);
                        if (pictures != null && k <= 2) SavePage(f, Path.Combine(pictures, "faces " + what + " " + (int)Math.Round(k * 100) + ".png"));
                        if (what != "room") continue;
                        if (pictures != null && k <= 2)
                        {
                            Press(f, All(f).First(c => c.Text == "Past matches")); PumpFor(30); foreach (var t in Covered(f)) Ok("past matches, " + at + ", " + t, false); SavePage(f, Path.Combine(pictures, "past matches " + (int)Math.Round(k * 100) + ".png")); Press(f, All(f).First(c => c.Text == "Recent plays"));
                        }
                        // why somebody is on the relay: every reason, next to its "?"
                        var real = f.List.Rows; var some = real.Select(x => (string[])x.Clone()).ToArray(); some[1][0] = "\u25CB" + some[1][0].Substring(1); some[1][1] = "through the relay, 148 ms";
                        foreach (RelayReason r in Enum.GetValues(typeof(RelayReason)))
                        {
                            leave(f.List); some = some.Select(x => (string[])x.Clone()).ToArray(); some[1][5] = ((int)r).ToString(); f.List.ShowRows(some); var ask = f.List.AskAt(1); if (r == RelayReason.None) { Ok("why: no ? without a reason", ask.IsEmpty); continue; }
                            mouse(f.List, ask.X + 8, ask.Y + 8); Ok("why: " + r + " at " + at + ": " + f.Why.Says, !ask.IsEmpty && f.Why.Visible && !near.Visible && !f.Why.Says.Contains("…") && f.ClientRectangle.Contains(f.Why.Bounds) && !f.Why.Bounds.IntersectsWith(f.RectangleToClient(f.List.RectangleToScreen(Look.Px(ask)))));
                            if (pictures != null && k <= 2 && (r == RelayReason.Blocked || k == 1)) SavePage(f, Path.Combine(pictures, "why " + r + " " + (int)Math.Round(k * 100) + ".png"));
                        }
                        Ok("why: also for screen readers", f.List.AccessibilityObject.GetChild(1).Description.StartsWith("Both PCs tried")); mouse(f.List, 200, FriendList.HeadRow + 18); Ok("why: gone with the mouse", !f.Why.Visible); leave(f.List); f.List.ShowRows(real);
                        mouse(f.List, 15, FriendList.HeadRow + 18); Ok("closer: inside the window at " + at, near.Visible && f.ClientRectangle.Contains(near.Bounds) && near.Width == Look.Px(176));
                        if (pictures != null && k <= 2) { mouse(f.List, 15, FriendList.HeadRow + 18); SavePage(f, Path.Combine(pictures, "closer " + (int)Math.Round(k * 100) + ".png")); } leave(f.List);
                    }
                }
                f.Rescale(1); f.ShowPage(2); PumpFor(50); Ok("faces: back at 100%", !All(f).OfType<Cropper>().Any() && Places(f) == before);
                f.SetPicture(null); Ok("faces: removed", row(0) == "" && !File.Exists(Path.Combine(data, "picture.bin")) && !File.Exists(own) && PumpUntil(() => ben.Net.Friends().Any(x => x.Picture == ""), 8000));
                f.LeaveRoom(); f.Close(); PumpFor(50); ben.Net.Dispose(); Ok("faces: the answer is saved", File.ReadAllLines(ini).Contains("pictures=on"));
            }
            catch (Exception ex) { Ok("pictures in the window: " + ex, false); }
            finally { Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", null); }
        }

        // ---- other kinds of files

        /// Packets in an .ogg file, some over several pages.
        static byte[] MakeOgg(byte[][] packets, long granule, int serial = 7)
        {
            var lace = new List<int>(); var body = new List<byte>(); var m = new MemoryStream(); var w = new BinaryWriter(m); int page = 0; bool goesOn = false;
            Action<bool> flush = last => { w.Write(Encoding.ASCII.GetBytes("OggS")); w.Write((byte)0); w.Write((byte)((goesOn ? 1 : 0) | (page == 0 ? 2 : 0) | (last ? 4 : 0))); w.Write(last ? granule : 0L); w.Write(serial); w.Write(page++); w.Write(0); w.Write((byte)lace.Count); foreach (int l in lace) w.Write((byte)l); w.Write(body.ToArray()); lace.Clear(); body.Clear(); };
            for (int i = 0; i < packets.Length; i++)
            {
                int at = 0;
                while (true) { int n = Math.Min(255, packets[i].Length - at); lace.Add(n); body.AddRange(packets[i].Skip(at).Take(n)); at += n; if (lace.Count == 255) { flush(false); goesOn = n == 255; } if (n < 255) break; }
                if (i < 2 && lace.Count > 0) { flush(false); goesOn = false; } // headers have pages of their own
            }
            flush(true); return m.ToArray();
        }

        static byte[] SilentOpus(int packets, int channels)
        {
            var head = Encoding.ASCII.GetBytes("OpusHead").Concat(new byte[] { 1, (byte)channels, 0x38, 1, 0x80, 0xBB, 0, 0, 0, 0, 0 }).ToArray(); // skips 312
            byte toc = (byte)(0xF8 | (channels == 2 ? 4 : 0));
            return MakeOgg(new[] { head, Encoding.ASCII.GetBytes("OpusTags\0\0\0\0\0\0\0\0") }.Concat(Enumerable.Repeat(new byte[] { toc, 0xFF, 0xFE }, packets)).ToArray(), packets * 960 - 100);
        }

        class BitWriter
        {
            readonly List<byte> b = new List<byte>(); int at;
            public BitWriter Add(long v, int n) { for (int i = 0; i < n; i++, at++) { if ((at & 7) == 0) b.Add(0); if ((v >> i & 1) != 0) b[at >> 3] |= (byte)(1 << (at & 7)); } return this; }
            public BitWriter Name(int type) { Add(type, 8); foreach (char c in "vorbis") Add(c, 8); return this; }
            public byte[] Bytes { get { return b.ToArray(); } }
        }

        /// A small but complete Vorbis file: blocks of 256, the given steps (0 to 3 for -1 to 2) times a flat curve.
        static byte[] SmallVorbis(int[][] blocks, int curve)
        {
            var h = new BitWriter().Name(1).Add(0, 32).Add(1, 8).Add(44100, 32).Add(0, 32).Add(0, 32).Add(0, 32).Add(8, 4).Add(8, 4).Add(1, 1);
            var s = new BitWriter().Name(5).Add(1, 8);
            s.Add(0x564342, 24).Add(1, 16).Add(2, 24).Add(0, 2).Add(0, 5).Add(0, 5).Add(0, 4);
            s.Add(0x564342, 24).Add(1, 16).Add(4, 24).Add(0, 2); for (int i = 0; i < 4; i++) s.Add(1, 5);
            s.Add(1, 4).Add(788L << 21 | 1 | 1L << 31, 32).Add(788L << 21 | 1, 32).Add(1, 4).Add(0, 1); for (int i = 0; i < 4; i++) s.Add(i, 2);
            s.Add(0, 6).Add(0, 16).Add(0, 6).Add(1, 16).Add(0, 5).Add(0, 2).Add(7, 4);
            s.Add(0, 6).Add(1, 16).Add(0, 24).Add(128, 24).Add(31, 24).Add(0, 6).Add(0, 8).Add(1, 3).Add(0, 1).Add(1, 8);
            s.Add(0, 6).Add(0, 16).Add(0, 2).Add(0, 2).Add(0, 24).Add(0, 6).Add(0, 1).Add(0, 32).Add(0, 8).Add(1, 1);
            var all = new List<byte[]> { h.Bytes, new BitWriter().Name(3).Add(0, 64).Add(1, 1).Bytes, s.Bytes };
            foreach (var x in blocks) { var p = new BitWriter().Add(0, 1).Add(1, 1).Add(curve, 8).Add(curve, 8); for (int i = 0; i < 128; i++) { if (i % 32 == 0) p.Add(0, 1); p.Add(x[i] >> 1, 1).Add(x[i] & 1, 1); } all.Add(p.Bytes); }
            return MakeOgg(all.ToArray(), (blocks.Length - 1) * 128);
        }

        /// How often it goes up through zero in a second.
        static double Pitch(Pcm p) { int n = 0; for (int i = p.Channels; i < p.Samples.Length; i += p.Channels) if (p.Samples[i - p.Channels] < 0 && p.Samples[i] >= 0) n++; return n / p.Seconds; }
        static string Why(Action a) { try { a(); return null; } catch (InvalidDataException ex) { return ex.Message; } }

        static void ConvertChecks()
        {
            string dir = Temp("convert"); var lib = new Library(Path.Combine(dir, "sounds")); Func<string, byte[], string> put = (n, b) => { string p = Path.Combine(dir, n); File.WriteAllBytes(p, b); return p; };
            // unpacking
            var rnd = new Random(5); var parts = new[] { 30, 1, 0, 254, 255, 256, 510, 70000, 3 }.Select(n => { var b = new byte[n]; rnd.NextBytes(b); return b; }).ToArray(); byte[] ogg = MakeOgg(parts, 1234);
            Func<byte[], byte[][]> un = b => new Ogg(b).Packets.ToArray(); Func<byte[][], byte[][], bool> same = (a, b) => a.Length == b.Length && a.Zip(b, (x, y) => x.SequenceEqual(y)).All(x => x);
            Ok("ogg packets", same(un(ogg), parts) && new Ogg(ogg).LastGranule == 1234 && Ogg.Is(ogg)); Ok("after rubbish", same(un(new byte[99].Concat(ogg).ToArray()), parts)); Ok("only the first of two", same(un(ogg.Concat(MakeOgg(parts, 9, 8)).ToArray()), parts));
            bool calm = true; for (int n = 0; n < ogg.Length; n += 37) try { un(ogg.Take(n).ToArray()); } catch (Exception) { calm = false; } Ok("cut off anywhere", calm);
            Ok("opus lengths", Converter.OpusSamples(new byte[] { 0xFC }) == 960 && Converter.OpusSamples(new byte[] { 0x08 }) == 960 && Converter.OpusSamples(new byte[] { 0x19 }) == 5760 && Converter.OpusSamples(new byte[] { 0xE3, 0x83 }) == 360 && Converter.OpusSamples(new byte[0]) == 0);

            // Vorbis, against the formulas in the specification
            foreach (int n in new[] { 64, 256, 2048 })
            {
                var x = new float[n / 2]; for (int i = 0; i < x.Length; i++) x[i] = (float)rnd.NextDouble() - .5f; var y = new Vorbis.Mdct(n).Inverse(x); double off = 0;
                for (int i = 0; i < n; i += n / 64) { double z = 0; for (int k = 0; k < n / 2; k++) z += x[k] * Math.Cos(2 * Math.PI / n * (i + .5 + n / 4.0) * (k + .5)); off = Math.Max(off, Math.Abs(z - y[i])); } Ok("transform " + n + " " + off, off < 1e-5);
            }
            var blocks = Enumerable.Range(0, 12).Select(_ => Enumerable.Range(0, 128).Select(i => i < 60 ? rnd.Next(4) : 1).ToArray()).ToArray(); var v = new float[12 * 128 + 128]; double gain = 1.0649863e-07 * Math.Pow(1 / 1.0649863e-07, 170 / 255.0);
            for (int b = 0; b < 12; b++) for (int i = 0; i < 256; i++) { double z = 0; for (int k = 0; k < 128; k++) z += (blocks[b][k] - 1) * gain * Math.Cos(2 * Math.PI / 256 * (i + .5 + 64) * (k + .5)); double q = Math.Sin(Math.PI * (i + .5) / 256); v[b * 128 + i] += (float)(z * Math.Sin(Math.PI / 2 * q * q)); }
            byte[] small = SmallVorbis(blocks, 170); string vf = put("small.ogg", small); var got = Converter.Decode(vf); int worst = got.Samples.Select((x, i) => Math.Abs(x - Converter.Short(v[128 + i] * 32767.0))).Max();
            Ok("vorbis: " + got.Samples.Length + " samples, off by " + worst + ", loudest " + got.Samples.Max(), got.Rate == 44100 && got.Channels == 1 && got.Samples.Length == 11 * 128 && worst <= 1 && got.Samples.Max() > 3000);
            calm = true; for (int i = 0; i < 400 && calm; i++) { var bad = (byte[])small.Clone(); for (int k = 0; k < 4; k++) bad[60 + rnd.Next(bad.Length - 60)] = (byte)rnd.Next(256); try { Converter.Decode(put("bad.ogg", bad)); } catch (InvalidDataException) { } catch (Exception ex) { calm = false; Console.WriteLine(ex); } } Ok("damaged files are only refused", calm);
            var f1 = lib.Add(put("Small (12ab34cd).ogg", SmallVorbis(Enumerable.Repeat(blocks[0], 40).ToArray(), 170))); Ok("ogg becomes wav", f1.Ref.Ext == "wav" && f1.Ref.Title == "Small" && SoundFormat.Of(File.ReadAllBytes(f1.Path)) == "wav" && f1.Ref.Size == new FileInfo(f1.Path).Length);

            // rates and channels
            foreach (int rate in new[] { 8000, 11025, 16000, 22050, 96000 })
            {
                var x = new Pcm { Rate = rate, Channels = 1, Samples = Enumerable.Range(0, rate).Select(i => (short)(9000 * Math.Sin(2 * Math.PI * 440 * i / rate))).ToArray() }; var y = Converter.Simple(x);
                double peak = y.Samples.Skip(1000).Take(y.Samples.Length - 2000).Max(q => Math.Abs((int)q)); Ok("rate " + rate + " to " + y.Rate + ": " + Pitch(y) + " Hz, " + peak, y.Rate == (rate % 11025 == 0 ? 44100 : 48000) && Math.Abs(Pitch(y) - 440) < 2 && Math.Abs(peak - 9000) < 60 && Math.Abs(y.Seconds - 1) < .001);
            }
            var six = Converter.Simple(new Pcm { Rate = 48000, Channels = 6, Samples = Enumerable.Range(0, 6000).Select(i => (short)(i % 6 == 0 ? 30000 : i % 6 == 2 ? 3000 : 0)).ToArray() }); Ok("six channels", six.Channels == 2 && six.Samples.Length == 2000 && six.Samples[0] == 21000 && six.Samples[1] == 1000);
            Func<int, int, int, byte[]> song = (sec, rate, hz) => new Pcm { Rate = rate, Channels = 2, Samples = Enumerable.Range(0, sec * rate * 2).Select(i => (short)(9000 * Math.Sin(2 * Math.PI * hz * (i / 2) / rate))).ToArray() }.ToWav();
            Ok("a wav as made here", SoundFormat.Of(song(1, 44100, 440)) == "wav");
            if (Converter.HasWindowsDecoders)
            {
                foreach (int rate in new[] { 44100, 48000, 96000 })
                {
                    var f = lib.Add(put("song " + rate + ".wav", song(20, rate, 440))); var back = f.Ref.Ext == "mp3" ? Converter.Decode(f.Path) : null;
                    Ok("large wav becomes mp3 " + rate + ": " + f.Ref.Size, back != null && f.Ref.Size < 400000 && Math.Abs(back.Seconds - 20) < .2 && Math.Abs(Pitch(back) - 440) < 3 && back.Channels == 2);
                }
                foreach (int ch in new[] { 1, 2 }) { var o = Converter.Decode(put("voice.ogg", SilentOpus(100, ch))); Ok("opus " + ch + ": " + o.Samples.Length, o.Rate == 48000 && o.Channels == ch && o.Samples.Length == (100 * 960 - 100 - 312) * ch); }
                Ok("a long opus is refused early: " + Why(() => lib.Add(put("long.ogg", SilentOpus(50 * 200, 1)))), Why(() => lib.Add(put("long.ogg", SilentOpus(50 * 200, 1)))) == "Too long: 3:20. The most is 2:00.");
                var two = song(118, 44100, 300); var l = lib.Add(put("two minutes.wav", two)); Ok("almost two minutes still fit: " + l.Ref.Size, l.Ref.Size <= SoundFormat.MaxSize && l.Ref.Ext == "mp3");
            }
            else Console.WriteLine("  (no Media Foundation on this Windows: some checks left out)");
            string no = Converter.HasWindowsDecoders ? "That file has no sound that can be read." : "Windows can't convert that here. Use mp3 or wav.";
            foreach (var q in new[] { "hello", "MZ this is a program", "" }) Ok("rubbish: " + q, Why(() => lib.Add(put("rubbish.mp3", Encoding.ASCII.GetBytes(q.PadRight(q == "" ? 0 : 5000))))) == no);
            Ok("rubbish ogg", Why(() => lib.Add(put("rubbish.ogg", MakeOgg(parts, 5)))) == "That kind of ogg file can't be read."); Ok("not there", Why(() => lib.Add(Path.Combine(dir, "nothing.ogg"))) == "That file isn't there.");
            Ok("nothing left in the temp folder", !Directory.GetFiles(Path.GetTempPath(), "PartySoundboard *").Any(x => DateTime.UtcNow - File.GetCreationTimeUtc(x) < TimeSpan.FromMinutes(1) && File.Exists(x) && new[] { ".mp3", ".webm" }.Contains(Path.GetExtension(x))));
            Directory.Delete(dir, true);
        }

        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern int GetTextFaceW(IntPtr dc, int n, StringBuilder name);

        /// White letters on black: the pixels that came out grey, white and coloured, and how far apart the colours of one are at most.
        static int[] Edges(System.Drawing.Imaging.PixelFormat kind, Action<Bitmap> draw)
        {
            var n = new int[4];
            using (var pic = new Bitmap(300, 30, kind))
            {
                draw(pic);
                for (int y = 0; y < 30; y++) for (int x = 0; x < 300; x++)
                {
                    Color c = pic.GetPixel(x, y); int apart = Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
                    if (apart > 0) { n[2]++; n[3] = Math.Max(n[3], apart); } else if (c.R == 255) n[1]++; else if (c.R > 0) n[0]++;
                }
            }
            return n;
        }

        static string Count(int[] n) { return n[0] + " grey, " + n[1] + " white, " + n[2] + " coloured" + (n[2] > 0 ? " by up to " + n[3] : ""); }
        static void Grey(string what, int[] n) { Ok(what + " is smooth: " + Count(n), n[0] > 100 && n[0] + n[1] > 300 && n[2] == 0); }

        /// Segoe UI is what Windows draws, smooth, without coloured edges and with the letters' own widths.
        static void FontChecks()
        {
            foreach (bool bold in new[] { false, true })
            {
                var f = bold ? Look.Bold(9.75f) : Look.Body(9.75f); string name = f.Name; Ok("font: " + name, name == (bold ? "Segoe UI Semibold" : "Segoe UI"));
                IntPtr dc = CreateCompatibleDC(IntPtr.Zero), h = f.ToHfont(), old = SelectObject(dc, h);
                var face = new StringBuilder(64); GetTextFaceW(dc, 64, face); Ok("Windows draws with it: " + face, face.ToString() == name);
                SelectObject(dc, old); DeleteObject(h); DeleteDC(dc);

                // drawn into a buffer and copied from there, as in the window; a label and a text box draw themselves. (On a
                // picture with transparency, Windows mixes the edges with an almost black of its own: up to 2 of 255 apart.)
                var rgb = System.Drawing.Imaging.PixelFormat.Format24bppRgb; var all = new Rectangle(0, 0, 300, 30); const string say = "Everyone hears it, 123";
                Action<Bitmap, TextRenderingHint?> buffered = (pic, hint) =>
                {
                    using (var g = Graphics.FromImage(pic))
                    using (var b = BufferedGraphicsManager.Current.Allocate(g, all))
                    {
                        b.Graphics.Clear(Color.Black);
                        if (hint == null) Look.Draw(b.Graphics, say, f, all, Color.White, Look.OneLine);
                        else { b.Graphics.TextRenderingHint = hint.Value; TextRenderer.DrawText(b.Graphics, say, f, all, Color.White, Look.OneLine); }
                        b.Render(g);
                    }
                };
                Grey(name, Edges(rgb, pic => buffered(pic, null)));
                // 40 times l, as wide as the font says (126 or 136 pixels) and not 40 times a whole pixel
                int wide; using (var pic = new Bitmap(1, 1)) using (var g = Graphics.FromImage(pic)) wide = Look.Width(g, new string('l', 40), f); Ok(name + ": letters keep their width: " + wide, Math.Abs(wide - (bold ? 136 : 126)) <= 1);
                using (var l = new Words { AutoSize = false, Size = all.Size, BackColor = Color.Black, ForeColor = Color.White, Font = f, Text = say }) Grey(name + " in a label", Edges(rgb, pic => l.DrawToBitmap(pic, all)));
                using (var w = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(-2000, -2000, 320, 80) }) // only drawn in a window that is open
                using (var box = new TextBox { BorderStyle = BorderStyle.None, Width = 300, BackColor = Color.Black, ForeColor = Color.White, Font = f, Text = say, TabIndex = 1 })
                {
                    Look.Smooth(box); w.Controls.Add(new Button { Top = 40, TabIndex = 0 }); w.Controls.Add(box); w.Show(); Application.DoEvents(); Grey(name + " in a text box", Edges(rgb, pic => box.DrawToBitmap(pic, new Rectangle(0, 0, box.Width, box.Height))));
                }
                Console.WriteLine("  " + name + " with ClearType: " + Count(Edges(rgb, pic => buffered(pic, TextRenderingHint.ClearTypeGridFit))));
                // names in letters that Windows takes from other fonts
                foreach (string other in new[] { "\u062D\u0645\u0632\u0629", "\u65E5\u672C\u8A9E" })
                {
                    var n = Edges(rgb, pic => { using (var g = Graphics.FromImage(pic)) { g.Clear(Color.Black); Look.Draw(g, other, f, all, Color.White, Look.OneLine); } }); Ok("other letters: " + other + ": " + Count(n), n[0] + n[1] > 30);
                }
            }
        }

        /// The whole window: every text fits where it is.
        static void FittingChecks()
        {
            string data = Temp("fonts"); Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", data);
            try
            {
                File.WriteAllText(Path.Combine(data, "PartySoundboard.ini"), "name=Ann\r\nvolume=0");
                var f = new MainForm(new[] { "--local" }); f.Show(); PumpFor(200);
                foreach (bool room in new[] { false, true })
                {
                    if (room) f.JoinRoom(new Room(Room.NewCode()));
                    for (int i = 0; i < 3; i++) { f.ShowPage(i); PumpFor(60); foreach (var t in TooLong(f)) Ok("text fits (page " + i + "): " + t, false); }
                }
                f.LeaveRoom(); f.Close(); PumpFor(50);
            }
            catch (Exception ex) { Ok("the whole window: " + ex, false); }
            finally { Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", null); }
        }

        // ---- every scale that Windows offers

        static readonly float[] Scales = { 1, 1.25f, 1.5f, 1.75f, 2, 2.25f, 3, 1.37f };

        /// What is outside its box, or covers something else there. (A pixel is allowed: places and sizes are rounded. Labels
        /// have an empty edge.)
        static IEnumerable<string> Covered(Form f)
        {
            foreach (var box in All(f).Where(h => h.Controls.Count > 1 && !(h is Field) && WillShow(h)))
            {
                var kids = box.Controls.Cast<Control>().Where(c => SetToShow(c) && c.GetType() != typeof(Panel) && !(c is Label && c.Text == "")).ToArray(); int low = (int)Math.Ceiling(Look.Scale);
                // Windows keeps a window no larger than the screen, also one inside another: there, as large as it should be
                var inside = new Rectangle(Point.Empty, box == f ? new Size(Look.Px(940), Look.Px(548)) : box is Form ? Look.Px(Look.At(box)).Size : box.ClientSize);
                for (int i = 0; i < kids.Length; i++)
                {
                    var r = Rectangle.Inflate(kids[i].Bounds, -1, -low); if (!inside.Contains(r)) yield return "outside: " + kids[i].GetType().Name + " " + kids[i].Text + " " + kids[i].Bounds + " in " + inside.Size;
                    for (int k = i + 1; k < kids.Length; k++) if (r.IntersectsWith(Rectangle.Inflate(kids[k].Bounds, -1, -low))) yield return "overlap: " + kids[i].Text + " " + kids[i].Bounds + " / " + kids[k].Text + " " + kids[k].Bounds;
                }
            }
        }

        /// The page that is open, as large as it is, also if this PC's screen is smaller.
        static void SavePage(Form f, string file)
        {
            using (var pic = new Bitmap(Look.Px(940), Look.Px(548), System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(pic)) g.Clear(Look.Bg);
                foreach (var c in f.Controls.Cast<Control>().Reverse().Where(c => c.Visible)) c.DrawToBitmap(pic, c.Bounds);
                // the Sounds page is a window of its own, which Windows keeps no larger than the screen
                foreach (var w in All(f).OfType<Form>().Where(Shown)) foreach (var c in w.Controls.Cast<Control>().Reverse().Where(c => c.Visible)) c.DrawToBitmap(pic, f.RectangleToClient(w.RectangleToScreen(c.Bounds)));
                pic.Save(file);
            }
        }

        static bool Near(Color a, Color b) { return Math.Abs(a.R - b.R) < 3 && Math.Abs(a.G - b.G) < 3 && Math.Abs(a.B - b.B) < 3; }

        static void ScaleChecks(string pictures)
        {
            // lines are whole pixels of one colour, not a blur over two
            foreach (float k in Scales)
                using (var p = new Panel { Size = new Size(200, 100) })
                {
                    var card = new Card(0, 0, 200, 100, "") { Outlined = true }; card.Rule(51); var field = new Field(0, 0, 200, 37); p.Controls.Add(card); p.Controls.Add(field); Look.Rescale(p, k);
                    Ok("size at " + k, card.Width == (int)Math.Round(200 * k) && field.Box.Left == (int)Math.Round(12 * k) && Math.Abs(field.Box.Top * 2 + field.Box.Height - field.Height) <= 1 && Look.At(card) == new Rectangle(0, 0, 200, 100));
                    foreach (var t in new[] { Tuple.Create((Control)card, new[] { Look.Sec, Look.Card, Look.Edge, Look.Card, Look.Sec }), Tuple.Create((Control)field, new[] { Look.Stroke, Look.Bg, Look.Stroke }) })
                        using (var pic = new Bitmap(t.Item1.Width, t.Item1.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                        {
                            t.Item1.DrawToBitmap(pic, new Rectangle(Point.Empty, pic.Size)); var down = new List<Color>(); int thick = 0; // down its middle
                            for (int y = 0; y < pic.Height; y++) { Color c = pic.GetPixel(pic.Width * 3 / 4, y); if (down.Count == 0 || !Near(c, down[down.Count - 1])) down.Add(c); if (down.Count == 1) thick++; }
                            Ok("sharp lines at " + k + ", " + t.Item1.GetType().Name + ": " + string.Join(" ", down), down.Count == t.Item2.Length && down.Zip(t.Item2, Near).All(x => x) && thick == Math.Max(1, (int)Math.Round(k - .3f)));
                        }
                    // the letters stand on whole pixels, wherever the label is: an H is as bright at its ends as in between
                    foreach (var font in new[] { Look.Body(9f), Look.Body(9.75f), Look.Bold(9.75f), Look.Bold(10.5f) }) foreach (int high in new[] { 20, 21, 22, 23 })
                        using (var l = new Words { AutoSize = false, Size = new Size(Look.Px(60), Look.Px(high)), BackColor = Color.Black, ForeColor = Color.White, Font = font, Text = "HHHH", TextAlign = ContentAlignment.MiddleLeft })
                        using (var pic = new Bitmap(l.Width, l.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                        {
                            l.DrawToBitmap(pic, new Rectangle(Point.Empty, pic.Size)); var rows = Enumerable.Range(0, pic.Height).Select(y => Enumerable.Range(0, pic.Width).Sum(x => (int)pic.GetPixel(x, y).R)).SkipWhile(n => n == 0).TakeWhile(n => n > 0).ToArray();
                            Ok("sharp letters at " + k + ", " + font.Name + " " + font.Size + " in " + high + ": " + string.Join(" ", rows), rows.Length > 6 && rows[0] == rows[1] && rows[rows.Length - 1] == rows[rows.Length - 2]);
                        }
                    Look.Rescale(p, 1);
                }

            string data = Temp("scales"); Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", data);
            try
            {
                File.WriteAllText(Path.Combine(data, "PartySoundboard.ini"), "name=Ann\r\nvolume=0"); const string code = "K7Q2-M9XD-4PTW";
                var f = new MainForm(new[] { "--local" }); f.Show(); PumpFor(200); string first = Places(f), before = null;
                Action<string> look = what =>
                {
                    foreach (float k in Scales)
                    {
                        f.Rescale(k); string at = (int)Math.Round(k * 100) + "%, " + what;
                        for (int i = 0; i < 3; i++)
                        {
                            f.ShowPage(i); PumpFor(30); foreach (var t in TooLong(f)) Ok("text fits (" + at + ", page " + i + "): " + t, false); foreach (var t in Covered(f)) Ok(at + ", page " + i + ", " + t, false);
                            if (pictures != null && (i == 0 || what == "room") && k <= 2) SavePage(f, Path.Combine(pictures, (what == "room" ? new[] { "room", "sounds", "settings" }[i] : "start") + " " + (int)Math.Round(k * 100) + ".png"));
                        }
                    }
                    f.Rescale(1); f.ShowPage(0);
                };
                look("start"); Ok("back at 100%, everything is where it was", Places(f) == first);
                f.JoinRoom(new Room(code)); var ben = new Giver("Ben", "memory", false); var chris = new Giver("Chris", "memory", true); ben.Net.Join(new Room(code)); chris.Net.Join(new Room(code));
                Ok("friends for the pictures", PumpUntil(() => f.List.Rows.Length == 3 && f.List.Rows.Any(r => r[1].StartsWith("direct")), 10000)); chris.Net.SetMine(new[] { chris.Add("drum roll", Tone(1234, 2000)) });
                ben.Net.Play(); PumpFor(500); f.Press(Combo.Tab); Ok("a question for the pictures: " + f.OfferText, PumpUntil(() => f.OfferText.StartsWith("Chris: drum roll"), 10000)); PumpFor(300); before = Places(f);
                if (pictures != null) PumpUntil(() => !All(f).Any(c => c is Label && c.Text.StartsWith("Windows can't play")), 8000); // where there is no sound card
                look("room"); Ok("back at 100% in a room", Places(f) == before);
                // what Windows sends when the window comes to another screen, and back
                var to = Marshal.AllocHGlobal(16); Marshal.Copy(new[] { 30, 40, 970, 630 }, 0, to, 4);
                SendMessageW(f.Handle, 0x2E0, (IntPtr)(144 | 144 << 16), to); float there = Look.Scale; var place = f.Location; SendMessageW(f.Handle, 0x2E0, (IntPtr)(96 | 96 << 16), to); Marshal.FreeHGlobal(to);
                Ok("another screen: " + there + " at " + place, there >= 1 && there <= 1.5f && place == new Point(30, 40) && Look.Scale == 1 && Places(f) == before);
                f.LeaveRoom(); f.Close(); PumpFor(50); ben.Net.Dispose(); chris.Net.Dispose();
                var g = new MainForm(new[] { "--local", "--scale", "1.5" }); g.Show(); PumpFor(100); Ok("--scale", Look.Scale == 1.5f && Look.At(g.List.Parent) == new Rectangle(16, 132, 565, 214) && g.List.Parent.Bounds == new Rectangle(24, 198, 848, 321)); g.Rescale(1); g.Close(); PumpFor(50);
            }
            catch (Exception ex) { Ok("the window at every scale: " + ex, false); }
            finally { Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", null); Look.Rescale(new Panel(), 1); }
        }

        [DllImport("shcore.dll")] static extern int GetProcessDpiAwareness(IntPtr process, out int how);

        /// The program itself, as built: Windows leaves its window alone instead of enlarging a picture of it.
        static void ProgramChecks(string pictures)
        {
            string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PartySoundboard.exe"), data = Temp("program"), pic = Path.Combine(data, "window.png"); if (!File.Exists(exe)) { Console.WriteLine("  (PartySoundboard.exe isn't built: not checked)"); return; }
            Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", data);
            try
            {
                var p = System.Diagnostics.Process.Start(exe, "--local --allow-second --screenshot \"" + pic + "\""); int how = -1; Wait(() => { try { return p.HasExited || (GetProcessDpiAwareness(p.Handle, out how) == 0 && how > 0); } catch (DllNotFoundException) { how = 2; return true; } }, 5000);
                Ok("draws at the scale of its screen itself: " + how, how == 2); Ok("takes its picture", p.WaitForExit(20000) && File.Exists(pic)); if (!p.HasExited) p.Kill(); if (pictures != null && File.Exists(pic)) File.Copy(pic, Path.Combine(pictures, "program.png"), true);
            }
            finally { Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", null); }
        }

        /// What a review of v2.0 found.
        static void ReviewChecks()
        {
            // a "let go" that never came, and ordinary typing
            var now = new DateTime(2026, 1, 1); var t = new Trigger(); var f5 = new Combo(0, 0x74); t.Watch(new[] { f5 });
            Ok("pressed", t.Press(0x74, false, 0, now).Equals(f5));
            bool quiet = true; for (int i = 1; i < 300; i++) quiet &= t.Press(0x74, false, 0, now.AddSeconds(i * 0.04)).IsNone; Ok("held for long", quiet);
            Ok("a missed let go is forgotten", t.Press(0x74, false, 0, now.AddSeconds(20)).Equals(f5));
            Ok("typing", new Combo(2, 0x41).IsTyping && new Combo(2, 0x31).IsTyping && new Combo(2, 0xBC).IsTyping && !new Combo(2, 0x70).IsTyping && !new Combo(2, 0x61).IsTyping && !new Combo(1, 0x41).IsTyping);
            // every key name fits on its button
            using (var f = new Font("Segoe UI", 9.5f)) for (int k = 1; k < 255; k++) { var c = new Combo(7, k); if (c.Problem() == null) { int w = TextRenderer.MeasureText(c.Name, f, Size.Empty, TextFormatFlags.NoPrefix).Width; if (w > 152) Ok("name too long: " + c.Name + " " + w, false); } }

            // settings that can't be read or written for a moment
            string env = Environment.GetEnvironmentVariable("PARTYSOUNDBOARD_DATA"), dir = Temp("settings"), ini = Path.Combine(dir, "PartySoundboard.ini"); Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", dir);
            File.WriteAllText(ini, "name=Zed\r\nvolume=11\r\nkey2=1.49:x.mp3\r\n"); string was = File.ReadAllText(ini);
            using (new FileStream(ini, FileMode.Open, FileAccess.Read, FileShare.None)) { var q = Settings.Load(); bool said = false; q.Trouble = () => said = true; q.Name = "Wrong"; q.Save(); Ok("unread settings are known as such", q.Unread && said); }
            Ok("and never overwritten", File.ReadAllText(ini) == was);
            var s = Settings.Load(); Ok("readable again", !s.Unread && s.Name == "Zed" && s.Volume == 11 && s.Keys[1] == "1.49:x.mp3");
            var lk = new FileStream(ini, FileMode.Open, FileAccess.Read, FileShare.None); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(700); lk.Dispose(); }); Ok("waits for a short lock", Settings.Load().Name == "Zed");
            int trouble = 0; s.Trouble = () => trouble++; s.Volume = 22; using (new FileStream(ini, FileMode.Open, FileAccess.Read, FileShare.None)) s.Save(); Ok("says that it couldn't save", trouble == 1);
            s.Name = "Amy"; s.Save(); var s2 = Settings.Load(); Ok("the next time saves all", trouble == 1 && s2.Name == "Amy" && s2.Volume == 22 && Directory.GetFiles(dir).Length == 1);
            string file = Path.Combine(dir, "a file"); File.WriteAllText(file, ""); string other = Path.Combine(dir, "other"); Ok("a folder that can't be written to", Settings.Pick(file, other) == other && Directory.Exists(other) && Settings.Pick(dir, other) == dir && Directory.GetFiles(dir).Length == 2);
            Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", env); Directory.Delete(dir, true);

            // the relay is away for a while
            var relay = new FakeRelay(); var room = new Room(Room.NewCode()); var ann = new Giver("Ann", FakeRelay.Url, false); var ben = new Giver("Ben", FakeRelay.Url, true); ann.Net.AwayMs = ben.Net.AwayMs = 500;
            relay.Down = true; ann.Net.Join(new Room(room.Code)); Thread.Sleep(1000); relay.Down = false; ben.Net.Join(new Room(room.Code));
            Ok("joined without internet: shows up when it is back", Wait(() => ann.Net.Friends().Count == 1 && ben.Net.Friends().Count == 1, 25000)); relay.Settled(ann.Box, ben.Box);
            int m0 = relay.Messages; relay.Cut(); Thread.Sleep(1500); relay.Down = false; Ok("after a cut both say hello again: " + (relay.Messages - m0), Wait(() => relay.Messages >= m0 + 2, 25000)); relay.Settled(ann.Box, ben.Box); Ok("without a flood: " + (relay.Messages - m0), relay.Messages - m0 <= 4 && ann.Net.Friends().Count == 1);

            // a slow upload
            var slow = ann.Add("slow", Tone(440, 900)); ann.Net.SetMine(new[] { slow }); Wait(() => ben.From("Ann").Length == 1, 8000); relay.SlowMs = 6000; ben.Net.Want(slow, ben.Id("Ann")); Ok("a slow upload still arrives", Wait(() => ben.Has(slow) != null, 12000) && !ben.Failed(slow) && relay.Uploads == 1); relay.SlowMs = 0;
            ann.Files.Clear(); var gone = ann.Add("gone", Tone(450, 900)); ann.Net.SetMine(new[] { gone }); ann.Files.Clear(); Wait(() => ben.From("Ann").Any(x => x.Title == "gone"), 8000); ann.Box.Said.Clear(); ben.Net.Want(gone, ben.Id("Ann")); Ok("a deleted file: its owner is told", Wait(() => ann.Box.Said.Any(x => x == "gone was changed or deleted. Choose it again."), 8000));

            // someone in the room who wants to use up the relay messages, or to fill the room
            relay.Settled(ann.Box, ben.Box); Func<string, byte[]> seal = x => room.Seal(Encoding.UTF8.GetBytes(x)); Func<int, string, string> here = (i, kind) => kind + "|" + (i + 70000).ToString("x16") + "|Fake|-|-|" + Net.NowS(); m0 = relay.Messages;
            using (var udp = new System.Net.Sockets.UdpClient()) for (int i = 0; i < 100; i++) { var b = Encoding.ASCII.GetBytes("TS1").Concat(seal(here(i, "HERE"))).ToArray(); udp.Send(b, b.Length, new IPEndPoint(IPAddress.Loopback, ann.Net.Port)); }
            Thread.Sleep(1200); Ok("asked directly: no answer", relay.Messages == m0 && ann.Net.Friends().Count == 1);
            for (int i = 0; i < 300; i++) { ann.Net.FromRelay(room.Topic, Convert.ToBase64String(seal(here(i, "HERE")))); Thread.Sleep(30); }
            Ok("asked 300 times in 9 s: " + (relay.Messages - m0) + " answers", relay.Messages - m0 >= 1 && relay.Messages - m0 <= 12);
            var cy = new Giver("Cy", FakeRelay.Url, true); cy.Net.Join(new Room(room.Code)); Ok("a full room still lets a friend in", Wait(() => ann.Net.Friends().Any(f => f.Name == "Cy"), 10000) && ann.Net.Friends().Count == 32);
            Wait(() => cy.Net.Friends().Count > 0, 25000); int h0 = ann.Box.Count; cy.Net.Play(); Ok("and hears them", Wait(() => ann.Box.Count > h0, 5000));
            string id = "00000000000000cc"; Action<string> toBen = x => ben.Net.FromRelay(room.Topic, Convert.ToBase64String(seal(x)));
            toBen("ALSO|" + id + "|Late|-|-|" + Net.NowS()); bool there = ben.Net.Friends().Any(f => f.Name == "Late"); toBen("BYE|" + id + "|" + Net.NowS()); toBen("ALSO|" + id + "|Late|-|-|" + Net.NowS()); Ok("a late message doesn't bring anyone back", there && !ben.Net.Friends().Any(f => f.Name == "Late"));

            // directly, nobody can be put out of the room or be made to look old, and nothing recorded earlier works again
            var dan = new Giver("Dan", FakeRelay.Url, false); var eve = new Giver("Eve", FakeRelay.Url, false); var circle = new Room(Room.NewCode()); dan.Net.Join(circle); eve.Net.Join(new Room(circle.Code)); Ok("two friends, directly", Wait(() => dan.Box.Sees(1, true) && eve.Box.Sees(1, true), 20000));
            Action<string> toDan = x => { using (var udp = new System.Net.Sockets.UdpClient()) { var b = Encoding.ASCII.GetBytes("TS1").Concat(circle.Seal(Encoding.UTF8.GetBytes(x))).ToArray(); udp.Send(b, b.Length, new IPEndPoint(IPAddress.Loopback, dan.Net.Port)); Thread.Sleep(150); } };
            toDan("BYE|" + eve.Net.Id + "|" + Net.NowS()); Ok("a goodbye that didn't come through the relay", dan.Box.Sees(1, true));
            foreach (string far in new[] { long.MaxValue.ToString(), "900000000000", "-5" }) toDan("HI|" + eve.Net.Id + "|Forged|" + far + "|0|0||" + Net.NowS()); Ok("a clock that can't be: " + dan.Net.Friends()[0].Name, dan.Net.Friends().Count == 1 && dan.Net.Friends()[0].Name == "Eve");
            toDan("HI|00000000000000dd|Ghost|5000|0|0||" + (Net.NowS() - 900)); Ok("a hello recorded earlier", dan.Net.Friends().Count == 1); toDan("HI|00000000000000dd|Older|5000|0|0"); Ok("older versions don't say when", dan.Net.Friends().Any(x => x.Name == "Older")); toDan("HI|00000000000000de|Newer|5000|0|0||" + Net.NowS()); Ok("newer ones do", dan.Net.Friends().Any(x => x.Name == "Newer"));

            // someone who asks for the same files all the time
            var many = Enumerable.Range(0, 12).Select(i => dan.Add("s" + i, Tone(300 + 50 * i, 100))).ToArray(); dan.Net.SetMine(many); relay.Settled(dan.Box, eve.Box); dan.Net.RetryMs = 100; m0 = relay.Messages;
            for (int i = 0; i < 40; i++) { dan.Net.FromRelay(circle.Topic, Convert.ToBase64String(circle.Seal(Encoding.UTF8.GetBytes("WANT|00000000000000dd|Greedy|" + Net.NowS() + "|" + dan.Net.Id + "|" + string.Join(",", many.Select(x => x.Hash)) + "|lost")))); Thread.Sleep(50); }
            Wait(() => relay.Messages - m0 >= 12, 20000); Thread.Sleep(1500); /* on a few cores the relay here waits for the same threads as the uploads */ Ok("asked for 480 files: " + (relay.Messages - m0) + " messages", relay.Messages - m0 >= 12 && relay.Messages - m0 <= 22);

            // "I'm here" fails once: said again, and friends see each circle
            var fin = new Giver("Fin", FakeRelay.Url, true); var gil = new Giver("Gil", FakeRelay.Url, true); var third = new Room(Room.NewCode()); fin.Net.AgainMs = 1500; gil.Net.Join(third); relay.Settled(gil.Box); foreach (var q in new[] { dan, eve }) q.Net.Dispose(); Thread.Sleep(1500);
            relay.BrokenIn = third.Topic; /* Ann may still have somebody to answer in the other room */ relay.Broken = 1; fin.Net.Join(new Room(third.Code)); Ok("the first hello fails", Wait(() => fin.Box.Said.Any(x => x.StartsWith("The relay can't be reached")), 10000) && gil.Net.Friends().Count == 0);
            Ok("and is said again", Wait(() => fin.Net.Friends().Count == 1 && gil.Net.Friends().Count == 1, 15000)); relay.Settled(fin.Box, gil.Box); m0 = relay.Messages; Thread.Sleep(4000); Ok("only until it works", relay.Messages == m0);
            foreach (var q in new[] { ann, ben, cy, fin, gil }) q.Net.Dispose(); relay.Stop();
        }

        // ---- the windows, shown for real (on a hidden desktop)

        static void Pump() { Application.DoEvents(); Thread.Sleep(5); }
        static bool PumpUntil(Func<bool> f, int ms)
        {
            var t = System.Diagnostics.Stopwatch.StartNew();
            while (t.ElapsedMilliseconds < ms) { Pump(); if (f()) return true; }
            return f();
        }
        static void PumpFor(int ms) { PumpUntil(() => false, ms); }

        static IEnumerable<Control> All(Control c) { return c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(All(x))); }
        /// Where everything is, but for what moves on purpose: the line at the top (it is as wide as the page leaves
        /// room for) and the text in the card of friends' sounds (beside a picture while one is offered).
        static string Places(Form f) { return f.ClientSize + " " + string.Join("\n", All(f).Where(c => !(c is Bubble) && !(c is Label && (c.Parent == f || (c.Parent is Card && ((Card)c.Parent).Title == "Sounds from friends")))).Select((c, i) => i + " " + c.GetType().Name + " " + c.Bounds)); }
        static bool Shown(Control c) { for (var p = c; p != null; p = p.Parent) if (!p.Visible && !(p is Form && p.Parent == null)) return false; return true; }

        /// Whether a control is set to show, also before its window has been shown, when Visible still says false.
        static readonly System.Reflection.MethodInfo getState = typeof(Control).GetMethod("GetState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(int) }, null);
        static readonly System.Reflection.FieldInfo isVisible = typeof(Control).GetField("is_visible", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic); // Mono
        static bool SetToShow(Control c)
        {
            if (getState != null) return (bool)getState.Invoke(c, new object[] { 2 }); // STATE_VISIBLE
            return isVisible != null ? (bool)isVisible.GetValue(c) : c.Visible;
        }
        static bool WillShow(Control c) { for (var p = c; p != null && !(p is Form && p.Parent == null); p = p.Parent) if (!SetToShow(p)) return false; return true; }

        static Bitmap Shot(Form f) { Application.DoEvents(); var b = new Bitmap(f.Width, f.Height); f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); return b; }

        /// True if the two pictures differ only inside these parts of the window.
        static bool OnlyThere(Form f, Bitmap a, Bitmap b, params Control[] parts)
        {
            Point o = f.PointToScreen(Point.Empty); int dx = o.X - f.Left, dy = o.Y - f.Top;
            var may = parts.Select(c => { var r = f.RectangleToClient(c.Parent.RectangleToScreen(c.Bounds)); r.Offset(dx, dy); r.Inflate(1, 1); return r; }).ToArray();
            for (int y = dy; y < a.Height; y++) for (int x = 0; x < a.Width; x++)
                if (a.GetPixel(x, y) != b.GetPixel(x, y) && !may.Any(r => r.Contains(x, y))) { Console.WriteLine("  differs at " + (x - dx) + "," + (y - dy)); return false; }
            return true;
        }

        [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] s);
        /// Presses keys in one of our windows, as the person would.
        static void Type(Form f, int vk, params int[] held)
        {
            var s = new byte[256]; foreach (int h in held) s[h] = 0x80;
            SetKeyboardState(s); bool alt = held.Contains(0x12);
            PostMessageW(f.Handle, alt ? 0x104 : 0x100, (IntPtr)vk, (IntPtr)((alt ? 0x20000001 : 1) | (vk == 0x2E ? 0x1000000 : 0))); // (the Del key itself, not the one of the number pad)
            Application.DoEvents(); SetKeyboardState(new byte[256]);
        }

        static void Fits(string text)
        {
            using (var small = Look.Body(9.75f)) { int w = TextRenderer.MeasureText(text, small, Size.Empty, TextFormatFlags.NoPrefix).Width; Ok("fits (" + w + "): " + text, w <= 440); }
        }

        static IEnumerable<string> TooLong(Form f)
        {
            foreach (var c in All(f))
            {
                var l = c as Label; var b = c as Button; var r = b as RoundButton;
                if (!Shown(c) || c.Text == "" || (l != null && (l.AutoSize || l.AutoEllipsis)) || (b != null && b.AutoEllipsis) || (l == null && b == null) || c is RailButton) continue;
                if (r != null && (r.Kind == RoundButton.Kinds.Play || r.Kind == RoundButton.Kinds.Clear || r.Kind == RoundButton.Kinds.Reset)) continue; // only a symbol
                var font = c.Font; int pitch = Look.Pitch(font), room = Look.Units(c.Width) - (l != null ? 2 * Look.Inset(font) : r != null && r.Icon != null ? 16 + 21 : 16);
                var lines = Look.Wrap(c.Text, font, room, l != null && Look.Units(l.Height) >= 2 * pitch ? 99 : 1); int w; using (var g = c.CreateGraphics()) w = lines.Max(x => Look.Width(g, x, font));
                if (w > room || lines.Count * pitch > Look.Units(c.Height) + 2) yield return c.Text + " (" + w + " by " + lines.Count * pitch + " in " + room + " by " + c.Height + ")";
            }
        }

        /// Closes a window in a room while the relay doesn't answer: the goodbye takes its time, but nobody sees that.
        static void CloseSlowly(MainForm f)
        {
            var silent = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); silent.Start(); string name = "PartySoundboard.Check." + Guid.NewGuid().ToString("N"); EventWaitHandle x; f.ListenForSecondStart(new EventWaitHandle(false, EventResetMode.AutoReset, name));
            var h = f.Handle; bool there = EventWaitHandle.TryOpenExisting(name, out x), shown = IsWindowVisible(h), hidden = false, given = false; if (there) x.Dispose(); f.Network.RelayBase = "http://127.0.0.1:" + ((IPEndPoint)silent.LocalEndpoint).Port;
            var watch = new Thread(() => { Thread.Sleep(700); hidden = !IsWindowVisible(h); EventWaitHandle y; given = !EventWaitHandle.TryOpenExisting(name, out y); if (!given) y.Dispose(); });
            var took = System.Diagnostics.Stopwatch.StartNew(); watch.Start(); f.Close(); long ms = took.ElapsedMilliseconds; watch.Join(); silent.Stop(); MemoryRelay.Unsubscribe(f.Network);
            Ok("closing: the goodbye takes " + ms + " ms", shown && there && ms > 1200 && ms < 5000); Ok("closing: the window is gone before that", hidden); Ok("closing: opening it again gets a new one", given);
        }

        /// Opening it again: the first one comes up, or if that is just closing, a new one starts afterwards.
        static void AgainChecks()
        {
            Func<string, int, bool?> start = (name, ms) => { bool? result = null; var t = new Thread(() => { bool first; using (var one = new Mutex(true, name, out first)) result = first ? true : Program.OnlyOne(one, name + ".show", ms); }); t.Start(); t.Join(); return result; };
            string a = "PartySoundboard.Check." + Guid.NewGuid().ToString("N"), b = a + "b"; bool mine;
            using (var held = new Mutex(true, a, out mine))
            {
                Ok("again: it doesn't listen", mine && start(a, 700) == null);
                using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, a + ".show")) Ok("again: the first one comes up", start(a, 10000) == false && show.WaitOne(0) && !show.WaitOne(0));
                held.ReleaseMutex();
            }
            // one that is closing: hears it, stops listening, and is gone a second later
            var ready = new ManualResetEvent(false); var closing = new Thread(() => { bool first; using (new Mutex(true, b, out first)) { using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, b + ".show")) { ready.Set(); show.WaitOne(5000); } Thread.Sleep(1000); } });
            closing.Start(); ready.WaitOne(); var took = System.Diagnostics.Stopwatch.StartNew(); bool? alone = start(b, 10000); Ok("again: waits for one that is closing: " + took.ElapsedMilliseconds + " ms", alone == true && took.ElapsedMilliseconds > 800 && took.ElapsedMilliseconds < 5000); closing.Join(); Ok("again: nobody is there", start(b, 100) == true);
        }

        /// The window in a room with three friends, without sounds: also where there is no sound card.
        static void WindowChecks()
        {
            string data = Temp("window"); Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", data); const string code = "K7Q2-M9XD-4PTW"; var friends = new List<Giver>();
            try
            {
                File.WriteAllText(Path.Combine(data, "PartySoundboard.ini"), "name=Ann\r\nvolume=0"); var f = new MainForm(new[] { "--local" }); f.Show(); PumpFor(200); f.JoinRoom(new Room(code)); var w = f.SoundsForm;
                Func<Form, string, Control> find = (form, text) => All(form).First(c => c.Text == text);
                for (int i = 0; i < 3; i++) { var g = new Giver("Friend " + i, "memory", i == 2); g.Net.EchoMs = 1000; friends.Add(g); g.Net.Join(new Room(code)); }
                Ok("window: three friends", PumpUntil(() => f.List.Rows.Length == 4 && friends[0].Net.Friends().Count == 3, 10000)); string places = Places(f); Action<string> still = what => { Ok("nothing moved: " + what, Places(f) == places); foreach (var t in TooLong(f).Concat(Covered(f))) Ok("text fits (" + what + "): " + t, false); };
                // a new match, with the button and with its key
                Control reset = find(f, "New match"), mkey = find(f, "Set a hotkey"); friends[1].Net.Play(); Func<int, int, string> cellOf = (row, col) => f.List.Rows[row][col];
                Ok("both counters show", PumpUntil(() => f.List.Rows.Skip(1).Any(r => r[2] == "1" && r[4] == "1"), 5000)); Press(f, reset);
                Ok("the button: " + f.StatusText, PumpUntil(() => f.List.Rows.All(r => r[4] == "0") && f.List.Rows.Any(r => r[2] == "1") && f.StatusText == "New match: everyone starts at 0.", 5000)); still("new match");
                // the totals too: asks first, and a double click is only one
                var zero = find(f, "Reset total"); Press(f, zero); Ok("total: asks first: " + f.StatusText, f.StatusText.StartsWith("Set everyone's match and total to 0?") && f.List.Rows.Any(r => r[2] == "1")); for (int i = 0; i < 15; i++) { Press(f, zero); PumpFor(100); } Ok("total: many quick clicks are one", f.List.Rows.Any(r => r[2] == "1") && f.StatusText.StartsWith("Set everyone's match and total to 0?")); foreach (var t in TooLong(f)) Ok("total: " + t, false);
                zero.Select(); PumpFor(700); PostMessageW(zero.Handle, 0x100, (IntPtr)13, (IntPtr)0x401C0001); PumpFor(100); Ok("total: Enter held down is one click", f.List.Rows.Any(r => r[2] == "1") && f.StatusText.StartsWith("Set everyone's match and total to 0?"));
                PostMessageW(zero.Handle, 0x100, (IntPtr)13, (IntPtr)0x001C0001); PumpFor(100); Ok("total: the button: " + f.StatusText, PumpUntil(() => f.List.Rows.All(r => r[2] == "0" && r[4] == "0") && f.StatusText == "All counters start at 0." && friends.All(q => q.Net.Friends().All(x => x.Presses == 0)), 5000)); still("totals reset");
                // and how it ended, in place of the recent plays
                Control swap = find(f, "Past matches"); var past = All(f).OfType<PastMatches>().Single(); var plays = All(f).OfType<Feed>().Single(); Ok("history: hidden at first", !past.Visible && plays.Visible); string[] lines = File.ReadAllLines(Path.Combine(data, "history.txt")); Ok("history: noted: " + string.Join(" / ", lines), lines.Length == 2 && lines[0].Contains("|match|Ann|Friend 1|1|") && lines[1].Contains("|total|Ann|Friend 1|1|"));
                Press(f, swap); Ok("history: shows", past.Visible && !plays.Visible && swap.Text == "Recent plays" && past.AccessibilityObject.GetChildCount() == 2 && past.AccessibilityObject.GetChild(0).Name.StartsWith("Total until ")); still("past matches"); Press(f, swap); Ok("history: and back", !past.Visible && plays.Visible && swap.Text == "Past matches"); still("recent plays");
                Ok("delay of the friend on the relay: " + string.Join(" / ", f.List.Rows.Select(r => r[1])), PumpUntil(() => f.List.Rows.Any(r => r[1].StartsWith("through the relay, ") && r[1].EndsWith(" ms")), 10000));
                Press(f, mkey); Ok("waits for its key", mkey.Text == "Press keys…"); Type(f, 0x4D); Ok("a plain letter for it: " + f.StatusText, mkey.Text == "Press keys…" && f.StatusText.StartsWith("Hold Ctrl")); Type(f, 0x09); Ok("Tab for it: " + f.StatusText, f.StatusText.StartsWith("Tab plays"));
                Type(f, 0x78, 0x11); Ok("ctrl+F9: " + f.StatusText, mkey.Text == "Ctrl+F9" && f.MatchKey.Name == "Ctrl+F9" && Settings.Load().MatchKey == f.MatchKey.Save()); foreach (var t in TooLong(f).Concat(Covered(f))) Ok("the key for a match: " + t, false);
                f.Press(Combo.Tab); PumpUntil(() => cellOf(0, 4) == "1", 3000); PumpFor(1100); f.Press(f.MatchKey); Ok("the key starts one", PumpUntil(() => cellOf(0, 4) == "0" && cellOf(0, 2) == "1", 3000) && f.Network.Presses == 1);
                Ok("not for a sound as well: " + w.StatusText, !w.SetKey(0, f.MatchKey) && w.StatusText == "Ctrl+F9 already starts a new match."); Press(f, mkey); Type(f, 0x1B); Ok("esc keeps it", mkey.Text == "Ctrl+F9");
                Press(f, mkey); Type(f, 0x2E); Ok("del removes it", mkey.Text == "Set a hotkey" && f.MatchKey.IsNone && Settings.Load().MatchKey == ""); still("no key for a match");
                friends[2].Net.Join(new Room(code), true); Ok("the creator is here: no button", PumpUntil(() => !f.Network.CanReset, 8000) && PumpUntil(() => !reset.Visible && !mkey.Visible && !zero.Visible, 3000)); friends[2].Net.Join(new Room(code)); Ok("and back", PumpUntil(() => reset.Visible && f.List.Rows.Length == 4, 8000)); still("creator gone");
                // Enter held down on the button
                int p0 = f.Network.Presses; var all = All(f).First(c => c.AccessibleName == "Play your Tab sound for everyone"); for (int i = 0; i < 6; i++) Press(f, all); Ok("many clicks at once are one: " + (f.Network.Presses - p0), f.Network.Presses == p0 + 1); PumpFor(500); Press(f, all); Ok("the next one counts", f.Network.Presses == p0 + 2); int p1 = p0 + 2;
                // the code: dots until it is clicked
                Control dots = find(f, MainForm.Dots), fresh = All(f).First(c => c.AccessibleName == "New room code"); Ok("the code is hidden", !All(f).Any(c => c.Text == code)); typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(dots, new object[] { EventArgs.Empty }); PumpFor(30); /* a sent click is lost where another window lies on top */ Ok("a click shows it", dots.Text == code); still("code shown");
                Press(f, fresh); Ok("asks first: " + f.StatusText, f.Network.Room.Code == code && f.StatusText.StartsWith("Get a new code?")); Press(f, fresh); string next = f.Network.Room.Code; Ok("a new code: " + f.StatusText, next != code && Room.Normalize(next) == next && dots.Text == MainForm.Dots && f.StatusText.StartsWith("New code.") && Settings.Load().LastCode == next); Ok("made here, without its code", Settings.Load().Made.SequenceEqual(new[] { new Room(next).Topic }));
                PumpFor(1500); Ok("nobody follows by themselves", f.Network.Friends().Count == 0 && friends[0].Net.Friends().All(x => x.Name != "Ann")); still("new code"); friends[0].Net.Join(new Room(next)); Ok("a friend with the new code does", PumpUntil(() => f.List.Rows.Any(r => r[0].EndsWith("Friend 0")), 8000));
                friends[0].Net.Join(new Room(code)); f.JoinRoom(new Room(code)); Ok("back in the first room", PumpUntil(() => f.List.Rows.Length == 4 && friends[0].Net.Friends().Count == 3, 10000));
                // the microphone closes with its page, and when the window goes into the tray
                Recorder.Pretend = true; Action record = () => { f.ShowPage(1); PumpFor(30); Press(w, find(w, "Record")); Ok("records", w.IsRecording); };
                record(); f.ShowPage(0); Ok("another page: " + f.StatusText, !w.IsRecording && f.StatusText.StartsWith("The recording was thrown away") && f.Bindings.All(b => b.Sound == null)); record(); f.ShowPage(1); Ok("the same page: goes on", w.IsRecording);
                var tray = All(f).OfType<CheckBox>().First(c => c.Text == "Closing hides it in the tray"); tray.Checked = true; f.Close(); Ok("into the tray", !f.IsDisposed && !f.Visible && !w.IsRecording); f.ShowUp(); tray.Checked = false; Recorder.Pretend = false; f.ShowPage(0); PumpFor(100); still("recorded");
                // Windows wants to shut down, and another program says no
                FormClosingEventHandler no2 = (s, e) => e.Cancel = true; f.FormClosing += no2; f.Close(); PumpFor(100); Ok("a cancelled shutdown changes nothing", !f.IsDisposed && f.Visible && f.Network.Room != null && f.Network.Friends().Count == 3); f.FormClosing -= no2;
                int heard = friends[0].Box.Count; PumpFor(450); f.Press(Combo.Tab); p1++; Ok("friends still hear it", PumpUntil(() => friends[0].Box.Count == heard + 1, 5000)); PumpFor(500);
                CloseSlowly(f); PumpFor(50); Ok("closed", f.IsDisposed);
            }
            catch (Exception ex) { Ok("the window went through: " + ex, false); }
            finally { Recorder.Pretend = false; foreach (var g in friends) g.Net.Dispose(); Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", null); }
        }

        static int UiTests(string report, string pictures)
        {
            Application.EnableVisualStyles();
            string data = Environment.GetEnvironmentVariable("PARTYSOUNDBOARD_DATA"); const string code = "K7Q2-M9XD-4PTW";
            File.WriteAllText(Path.Combine(data, "PartySoundboard.ini"), "name=Ann\r\nvolume=0\r\nroom=" + Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(code), null, System.Security.Cryptography.DataProtectionScope.CurrentUser)));
            string src = Path.Combine(data, "from"); Directory.CreateDirectory(src);
            Func<string, int, string> file = (n, hz) => { string p = Path.Combine(src, n + ".wav"); File.WriteAllBytes(p, Tone(hz, 1500)); return p; };
            try
            {
                var f = new MainForm(new[] { "--local" }); f.Show(); PumpFor(300);
                var w = f.SoundsForm; f.ShowPage(0); PumpFor(200);
                Func<Form, string, Control> find = (form, text) => All(form).First(c => c.Text == text);
                // the line at the top; the card of friends' sounds; the numbers and what was played lately
                Control status = f.Controls.OfType<Label>().First(c => c.Top == 20 && c.Height == 22), offer = All(f).OfType<Card>().First(c => c.Title == "Sounds from friends"), yes = find(f, "Accept"), no = find(f, "No");
                Control stats = All(f).OfType<Stats>().Single(), feed = All(f).OfType<Feed>().Single();
                string main0 = Places(f), more0 = Places(w); int moved = 0;
                Action<string> still = what => { if (Places(f) != main0 || Places(w) != more0) { moved++; Ok("nothing moved: " + what, false); } foreach (var t in TooLong(f).Concat(TooLong(w))) Ok("text fits (" + what + "): " + t, false); };
                still("start");
                // what is drawn again without a change looks exactly the same
                using (var a = Shot(f)) { PumpFor(1200); using (var b = Shot(f)) Ok("a quiet window stays the same to the pixel", OnlyThere(f, a, b, status)); }

                // friends come and go
                var friends = new List<Giver>(); var room = new Room(code);
                for (int i = 0; i < 9; i++)
                {
                    var g = new Giver(i == 1 ? new string('W', 24) : "Friend " + i, "memory", i % 3 == 2); friends.Add(g);
                    using (var a = Shot(f)) { g.Net.Join(new Room(code)); int n = i + 1; Ok("friend " + i + " shows up", PumpUntil(() => f.List.Rows.Length == n + 1, 8000)); using (var b = Shot(f)) Ok("only the list changes " + i, OnlyThere(f, a, b, f.List, stats, status)); }
                    still("friend " + i);
                }
                PumpUntil(() => f.List.Rows.Count(r => r.Length > 1 && r[1].StartsWith("direct")) == 6, 8000);
                f.List.ScrollBy(3); Ok("scrolls", f.List.TopRow == 3); f.List.ScrollBy(99); Ok("to the end and no further", f.List.TopRow == 5); f.List.ScrollBy(-2);
                using (var a = Shot(f))
                {
                    friends[8].Net.Play(); PumpUntil(() => f.List.Rows.Any(r => r.Length > 2 && r[2] == "1"), 5000); PumpFor(1200);
                    Ok("stays where it was scrolled to", f.List.TopRow == 3); using (var b = Shot(f)) Ok("a press changes only list, numbers, plays and status", OnlyThere(f, a, b, f.List, stats, feed, status));
                }
                still("scrolled"); foreach (var g in friends.Skip(3)) g.Net.Leave(0); Ok("friends leave", PumpUntil(() => f.List.Rows.Length == 4, 5000) && f.List.TopRow == 0); still("left");

                // a friend's sounds
                var ben = friends[0]; byte[] b1 = Tone(350, 1500), b2 = Tone(450, 1500); var s1 = ben.Add("air horn", b1); var s2 = ben.Add(new string('W', 24), b2);
                using (var a = Shot(f))
                {
                    ben.Net.SetMine(new[] { s1, s2 }); Ok("asks: " + f.OfferText, PumpUntil(() => f.OfferText.StartsWith("Friend 0: 2 sounds ("), 8000) && yes.Visible && no.Visible); PumpFor(100);
                    using (var b = Shot(f)) Ok("the question appears in its own place", OnlyThere(f, a, b, offer, status, f.List, stats));
                }
                still("asked");
                Press(f, yes); Ok("a click right away is ignored", f.OfferText.StartsWith("Friend 0: 2 sounds") && f.Network.Waiting == 0);
                PumpFor(600); Press(f, yes); Ok("accepted", PumpUntil(() => f.Sounds.Find(s1.Hash) != null && f.Sounds.Find(s2.Hash) != null, 10000) && PumpUntil(() => !yes.Visible, 3000)); still("accepted");
                ben.Net.Play(s1, true); Ok("a friend's key plays their sound: " + f.StatusText, PumpUntil(() => Sound.Current == f.Sounds.Find(s1.Hash).Path, 5000) && f.StatusText == "Friend 0 played air horn."); PumpFor(450);
                friends[1].Net.Play(); Ok("the next one takes over", PumpUntil(() => Sound.Current != null && Path.GetFileName(Sound.Current) == "sound.wav", 5000) && Sound.Playing() == 1); PumpFor(450);
                bool one = true; for (int i = 0; i < 30; i++) { friends[i % 3].Net.Play(i % 2 == 0 ? s1 : null, i % 2 == 0); PumpFor(60); one &= Sound.Playing() <= 1; } Ok("everyone at once: one sound", one); still("everyone at once");
                // one that isn't known: nothing wrong plays, and it can be accepted
                PumpFor(500); byte[] b3 = Tone(777, 800); var s3 = friends[1].Add("mystery", b3); string cur = Sound.Current; friends[1].Net.Play(s3, true);
                Ok("unknown sound: " + f.StatusText, PumpUntil(() => f.StatusText.EndsWith("played mystery. Accept it to hear it."), 5000) && Sound.Current == cur && PumpUntil(() => f.OfferText.Contains(": mystery ("), 3000)); still("unknown");
                PumpFor(600); Press(f, no); Ok("No", PumpUntil(() => !yes.Visible, 2000) && f.Sounds.Find(s3.Hash) == null); PumpFor(1200); Ok("doesn't ask again", !yes.Visible);
                f.OpenSounds(); Press(w, find(w, "Ask again")); Ok("unless wanted", PumpUntil(() => f.OfferText.Contains(": mystery ("), 3000)); still("again");

                // own keys
                w.ShowNextTo(f); string horn = file("my horn", 500), bruh = file("bruh", 600);
                Func<int, int, Control> cell = (row, col) => All(w).Single(c => c.Top == 58 + 34 * (row + 1) && c.Left == new[] { 12, 168, 500, 536 }[col]);
                using (var a = Shot(w))
                {
                    Press(w, cell(0, 0)); Ok("waits for a key", w.IsCapturing && cell(0, 0).Text == "Press keys…"); still("waiting");
                    Type(w, 0x11, 0x11); Ok("ctrl alone isn't enough", w.IsCapturing); Type(w, 0x31, 0x11); Ok("ctrl+1: " + w.StatusText, !w.IsCapturing && f.Bindings[0].Key.Name == "Ctrl+1" && cell(0, 0).Text == "Ctrl+1");
                    using (var b = Shot(w)) Ok("only that row changes", OnlyThere(w, a, b, cell(0, 0), cell(0, 1), cell(0, 2), cell(0, 3), All(w).First(c => c.Top == 440)));
                }
                Ok("sound: " + w.StatusText, w.SetSound(0, horn) && cell(0, 1).Text == "my horn" && cell(0, 2).Enabled); still("set");
                Press(w, cell(1, 0)); Type(w, 0x31, 0x11); Ok("taken: " + w.StatusText, w.IsCapturing && w.StatusText == "Ctrl+1 is already used for my horn."); Type(w, 0x41); Ok("a plain letter: " + w.StatusText, w.IsCapturing && w.StatusText.StartsWith("Hold Ctrl")); still("why not");
                Type(w, 0x46, 0x10); Ok("shift+F", f.Bindings[1].Key.Name == "Shift+F"); Press(w, cell(2, 0)); Type(w, 0x33, 0x12); Ok("alt+3", f.Bindings[2].Key.Name == "Alt+3"); Press(w, cell(3, 0)); Type(w, 0x74); Ok("F5", f.Bindings[3].Key.Name == "F5");
                Press(w, cell(4, 0)); Type(w, 0x65, 0x11, 0x10, 0x12); Ok("longest: " + f.Bindings[4].Key.Name, f.Bindings[4].Key.Name == "Ctrl+Shift+Alt+Num 5"); Press(w, cell(5, 0)); Type(w, 0x1B); Ok("esc", !w.IsCapturing && f.Bindings[5].Key.IsNone); still("keys");
                w.Drop(new[] { bruh }, 1); Ok("dropped on a row", cell(1, 1).Text == "bruh");
                w.Drop(Enumerable.Range(0, 12).Select(i => file(i == 0 ? new string('W', 40) : "more " + i, 900 + i)).ToArray(), -1); Ok("dropped many: " + w.StatusText, f.Bindings.All(b => b.Sound != null) && w.StatusText == "All 10 rows are full. 4 left out."); still("full");
                w.Drop(new[] { Path.Combine(data, "PartySoundboard.ini") }, 9); Ok("dropped rubbish: " + w.StatusText, w.StatusText == "That file has no sound that can be read."); still("rubbish");
                Press(w, cell(0, 2)); Ok("▶ plays it here", PumpUntil(() => Sound.Current == f.Bindings[0].Sound.Path, 2000) && f.Network.Presses == 0);
                Ok("friends are told", PumpUntil(() => ben.From("Ann").Length == 5, 8000) && ben.From("Ann").Any(x => x.Title == "my horn"));
                int before = ben.Box.Count; f.Press(new Combo(1, 0x31)); Ok("my key", PumpUntil(() => ben.Box.Count == before + 1 && ben.Box.Last != null && ben.Box.Last.Title == "my horn", 5000) && Sound.Current == f.Bindings[0].Sound.Path && f.StatusText == "You played my horn.");
                ben.Net.Want(ben.From("Ann").First(x => x.Title == "my horn"), ben.Id("Ann")); Ok("and a friend can have it", PumpUntil(() => ben.Got.Any(x => x.Key.Title == "my horn" && x.Value != null && x.Value.SequenceEqual(File.ReadAllBytes(horn))), 10000));
                if (pictures != null)
                {
                    foreach (int i in new[] { 9, 8, 7, 6, 5, 4 }) w.Clear(i); string[] names = { "air horn", "bruh moment", "sad trombone", "victory" }; for (int i = 0; i < 4; i++) w.SetSound(i, file(names[i], 1500 + i)); w.ActiveControl = null;
                    ben.Net.Name = "Ben"; friends[1].Net.Name = "Chris"; friends[2].Net.Leave(0); friends[2].Net.Name = "Dee"; friends[2].Net.Join(new Room(code)); friends[1].Net.SetMine(new[] { friends[1].Add("drum roll", Tone(1234, 2000)) }); PumpUntil(() => f.OfferText.StartsWith("Chris: drum roll"), 12000); PumpFor(7000); Sound.Close(); All(f).OfType<Slider>().Single().Value = 70; PumpFor(50);
                    f.ShowPage(0); PumpFor(50); MainForm.Snap(f, Path.Combine(pictures, "main.png")); f.ShowPage(1); PumpFor(50); MainForm.Snap(f, Path.Combine(pictures, "sounds.png"));
                    f.ShowPage(2); PumpFor(50); MainForm.Snap(f, Path.Combine(pictures, "settings.png")); f.ShowPage(1); All(f).OfType<Slider>().Single().Value = 0;
                }
                // deleted or replaced by hand
                w.SetKey(0, new Combo(1, 0x31)); w.SetSound(0, file("mine", 2100)); string mp = f.Bindings[0].Sound.Path; f.Press(new Combo(1, 0x31)); PumpFor(50); string len = Sound.Ask("length"); Sound.Close(mp); File.Delete(mp); File.WriteAllBytes(mp, Tone(700, 3000)); f.Press(new Combo(1, 0x31)); PumpFor(50);
                Ok("a replaced file: " + len + " then " + Sound.Ask("length"), len != Sound.Ask("length")); File.Delete(Path.Combine(src, "x")); Sound.Close(mp); File.Delete(mp); PumpFor(1000); f.Press(new Combo(1, 0x31)); PumpFor(50);
                Ok("a deleted one: " + f.StatusText, f.StatusText == "mine is gone. Choose it again in Sounds." && cell(0, 1).Text == "File is gone: choose again" && cell(0, 0).Text == "Ctrl+1"); still("deleted");
                // the sound that comes with the program, on a friend's extra key
                Func<int, Control> tab = col => cell(-1, col); const int T = SoundsWindow.TabRow; Action<string> tabRow = text => Ok("Tab row: " + tab(1).Text, tab(0).Text == "Tab" && tab(1).Text == text);
                tabRow("scoreboard (default)"); Ok("the default can't be reset", tab(2).Enabled && !tab(3).Enabled); Press(w, tab(0)); Ok("Tab's key stays: " + w.StatusText, !w.IsCapturing);
                Press(w, tab(2)); Ok("▶ plays the default", Sound.Current != null && SoundFormat.Hash(File.ReadAllBytes(Sound.Current)) == Sound.DefaultHash);
                string own = file("own tab", 2200); using (var a = Shot(w)) { Ok("another sound: " + w.StatusText, w.SetSound(T, own)); using (var b = Shot(w)) Ok("only the Tab row changes", OnlyThere(w, a, b, tab(0), tab(1), tab(2), tab(3), All(w).First(c => c.Top == 440))); }
                tabRow("own tab"); Ok("a copy of it", f.TabKey.Sound.Path.StartsWith(f.Sounds.Folder) && tab(3).Enabled); File.Delete(own); f.Press(Combo.Tab); Ok("Tab plays it: " + f.StatusText, PumpUntil(() => Sound.Current == f.TabKey.Sound.Path && f.StatusText == "You played own tab.", 3000)); still("own tab");
                Ok("friends are asked", PumpUntil(() => ben.From("Ann").Any(x => x.Title == "own tab"), 8000));
                PumpFor(450); ben.Net.Play(new SoundRef { Hash = Sound.DefaultHash, Ext = "wav", Size = 543084, Title = "sound" }, true);
                Ok("not my own Tab sound: " + f.StatusText, PumpUntil(() => f.StatusText.EndsWith(" played sound."), 5000)); Ok("but that one", Sound.Current != f.TabKey.Sound.Path && Sound.Current != null && SoundFormat.Hash(File.ReadAllBytes(Sound.Current)) == Sound.DefaultHash);
                string huge = Path.Combine(src, "huge.wav"); File.WriteAllBytes(huge, Tone(400, 130000)); Ok("too big: " + w.StatusText, !w.SetSound(T, huge) && w.StatusText.StartsWith("Too long: 2:10")); tabRow("own tab");
                string voice = Path.Combine(src, "voice message.ogg"); File.WriteAllBytes(voice, SilentOpus(100, 1)); Ok("an ogg: " + w.StatusText, w.SetSound(T, voice) && f.TabKey.Sound.Path.EndsWith(".wav")); tabRow("voice message"); still("ogg"); w.SetSound(T, f.Sounds.Folder == null ? "" : file("own tab", 2200)); tabRow("own tab");
                w.Drop(new[] { file("dropped", 2300) }, T); tabRow("dropped"); Ok("dropped on Tab, the others stay", f.TabKey.Key.Equals(Combo.Tab) && f.Bindings.All(b => b.Sound == null || b.Sound.Ref.Title != "dropped"));
                string lost = f.TabKey.Sound.Path; Sound.Close(lost); File.Delete(lost); f.Press(Combo.Tab); PumpFor(50); tabRow("File is gone: choose again"); Ok("says so: " + f.StatusText, f.StatusText == "The Tab sound is gone. Choose it again in Sounds." && !tab(2).Enabled && tab(3).Enabled); Fits(f.StatusText); still("Tab sound gone");
                Press(w, tab(3)); tabRow("scoreboard (default)"); f.Press(Combo.Tab); PumpFor(50); Ok("✕ brings the default back: " + w.StatusText, SoundFormat.Hash(File.ReadAllBytes(Sound.Current)) == Sound.DefaultHash && !tab(3).Enabled); Ok("nothing to ask friends then", PumpUntil(() => !ben.From("Ann").Any(x => x.Title == "dropped" || x.Title == "own tab"), 8000));
                w.SetSound(T, file("last tab", 2400)); still("Tab done");
                // a low screen
                using (var low = new Form { ClientSize = new Size(420, 636), FormBorderStyle = FormBorderStyle.FixedSingle }) { var b = new Button { Bounds = new Rectangle(256, 596, 76, 28) }; low.Controls.Add(b); Look.Fit(low, 600); low.Show(); PumpFor(50); low.ScrollControlIntoView(b); Ok("a low screen: everything can be reached", low.Height <= 600 && low.ClientRectangle.Contains(b.Bounds) && !low.HorizontalScroll.Visible); }
                string keys = string.Join(" ", f.Bindings.Select(b => b.Key.Save() + (b.Sound == null ? "" : b.Sound.Ref.Hash)));
                // leaving, joining, hiding
                f.LeaveRoom(); PumpFor(200); still("left the room"); f.CreateRoom(); string made = f.Network.Room.Code; Ok("a room made here is remembered", Settings.Load().Made.SequenceEqual(new[] { new Room(made).Topic }) && !File.ReadAllText(Path.Combine(data, "PartySoundboard.ini")).Contains(made)); f.LeaveRoom();
                f.JoinRoom(new Room(code)); PumpUntil(() => f.List.Rows.Length == 4, 8000); still("joined again");
                foreach (var c in All(f).OfType<CheckBox>().ToArray()) { c.Checked = !c.Checked; PumpFor(100); still(c.Text); c.Checked = !c.Checked; PumpFor(100); }
                foreach (var v in new[] { 0, 7, 100, 0 }) { All(f).OfType<Slider>().Single().Value = v; PumpFor(20); still("volume " + v); }
                w.Close(); Ok("closing it goes back to the room", !w.IsDisposed && !w.Visible && f.Visible && f.Page == 0); w.ShowNextTo(f); Ok("and Sounds opens again", w.Visible && f.Page == 1); still("open again");
                Ok("nothing ever moved", moved == 0);
                f.Close(); PumpFor(50); Ok("closed", f.IsDisposed);
                var f2 = new MainForm(new[] { "--local" }); f2.Show(); PumpFor(100); Ok("keys are remembered", string.Join(" ", f2.Bindings.Select(b => b.Key.Save() + (b.Sound == null ? "" : b.Sound.Ref.Hash))) == keys && f2.TabKey.Sound.Ref.Title == "last tab");
                File.Delete(f2.Bindings[1].Sound.Path); f2.Press(f2.Bindings[1].Key); PumpFor(100); Ok("a deleted file: " + f2.StatusText, f2.StatusText != ""); Sound.Close(); f2.Close(); PumpFor(50);
                var f3 = new MainForm(new[] { "--local" }); f3.Show(); f3.SoundsForm.ShowNextTo(f3); PumpFor(100); Ok("is shown as gone, the key stays", All(f3.SoundsForm).Any(c => c.Text == "File is gone: choose again") && !f3.Bindings[1].Key.IsNone); f3.Close(); PumpFor(50);
                // the program's folder was moved; and a file from an older version that is too big for friends
                string ini = Path.Combine(data, "PartySoundboard.ini"); Action<string> tabIs = p => File.WriteAllLines(ini, File.ReadAllLines(ini).Select(x => x.StartsWith("sound=") ? "sound=" + p : x));
                tabIs(@"C:\gone\sounds\" + Path.GetFileName(f2.TabKey.Sound.Path)); var f4 = new MainForm(new[] { "--local" }); Ok("a moved folder", f4.TabKey.Sound.Ref.Title == "last tab"); f4.Show(); f4.Close(); PumpFor(50);
                tabIs(huge); var f5 = new MainForm(new[] { "--local" }); f5.Show(); f5.SoundsForm.ShowNextTo(f5); PumpFor(50); f5.Press(Combo.Tab); Ok("a large old one still plays", PumpUntil(() => Sound.Current == huge, 3000) && All(f5.SoundsForm).Any(c => c.Text == "huge.wav (only you)")); Sound.Close(); f5.Close();
                foreach (var g in friends) g.Net.Dispose();
            }
            catch (Exception ex) { Ok("went through: " + ex, false); }
            log.AppendLine(good + " ok, " + bad + " failed"); File.WriteAllText(report, log.ToString()); return bad;
        }

        /// "Tests.exe rename folder result.txt": the folder has TabSound.exe (this version under the old name) and TabSound.ini.
        static int RenameTests(string dir, string report)
        {
            string old = Path.Combine(dir, "TabSound.exe"), exe = Path.Combine(dir, "PartySoundboard.exe"); const string code = "K7Q2-M9XD-4PTW";
            File.WriteAllText(Path.Combine(dir, "TabSound.ini"), "name=Zoë\r\nsound=" + Path.Combine(dir, "sound.wav") + "\r\nvolume=0\r\nhide=on\r\ntray=off\r\ntab=off\r\nroom=" + Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(code), null, System.Security.Cryptography.DataProtectionScope.CurrentUser)));
            File.WriteAllText(Path.Combine(dir, "TabSound.old.exe"), "v1");
            for (int round = 0; round < 2; round++)
            {
                DateTime stamp = round == 0 ? DateTime.MinValue : File.GetLastWriteTimeUtc(exe);
                var a = System.Diagnostics.Process.Start(old, "--local"); IntPtr w = IntPtr.Zero;
                Ok("the old name ends " + round, a.WaitForExit(8000)); if (!a.HasExited) a.Kill();
                Ok("the new one opens " + round, Wait(() => { w = FindWindowW(null, "PartySoundboard"); return w != IntPtr.Zero && IsWindowVisible(w); }, 8000));
                uint id; GetWindowThreadProcessId(w, out id); var n = System.Diagnostics.Process.GetProcessById((int)id);
                Ok("under its new name " + round, string.Equals(n.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase) && (round == 0 || File.GetLastWriteTimeUtc(exe) == stamp));
                Ok("in the same room " + round, Wait(() => Label(w, MainForm.Dots), 4000));
                PostMessageW(w, 0x112, (IntPtr)0xF060, IntPtr.Zero); Ok("closes " + round, n.WaitForExit(6000)); if (!n.HasExited) n.Kill();
                var q = Settings.Load(); Ok("settings " + round, q.Name == "Zoë" && q.Volume == 0 && q.Hide && !q.Tray && !q.TabOn && q.LastCode == code);
            }
            string left = string.Join(",", Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x)); Ok("left: " + left, left == "PartySoundboard.exe,PartySoundboard.ini,sound.wav,TabSound.exe");
            log.AppendLine(good + " ok, " + bad + " failed"); File.WriteAllText(report, log.ToString()); return bad;
        }

        static void Press(Form f, Control c) { SendMessageW(c.Handle, 0xF5, IntPtr.Zero, IntPtr.Zero); Application.DoEvents(); }
    }
}

// More checks: keys, sound files, sharing, and that nothing in the windows moves.
using System;
using System.Collections.Generic;
using System.Drawing;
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
            Ok("mp3", SoundFormat.Of(fake("ID3")) == "mp3" && SoundFormat.Of(new byte[] { 0xFF, 0xFB, 0x90, 0 }.Concat(new byte[100]).ToArray()) == "mp3");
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
            string big = Path.Combine(dir, "big.wav"); File.WriteAllBytes(big, Tone(440, 130000)); string why = null; try { lib.Add(big); } catch (InvalidDataException ex) { why = ex.Message; } Ok("too big: " + why, why != null && why.StartsWith("Too big: 2.0 MB"));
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
            ben.Net.Name = new string('\u4E16', 24); ben.Net.SetMine(Enumerable.Range(0, 12).Select(i => new SoundRef { Hash = i.ToString("x20"), Ext = "wav", Size = 1945000, Title = new string('\u4E16', 24) }));
            ann.Net.Join(new Room(room.Code)); Ok("longest message: " + longest, Wait(() => ann.Net.Shared().Any(o => o.Sounds.Length == 12), 15000) && longest > 1000 && longest <= 2048);
            foreach (var q in new[] { ann, ben, cy }) q.Net.Dispose(); relay.Stop();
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
            foreach (var q in new[] { ann, ben, cy }) q.Net.Dispose(); relay.Stop();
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
        static string Places(Form f) { return f.ClientSize + " " + string.Join("\n", All(f).Select((c, i) => i + " " + c.GetType().Name + " " + c.Bounds)); }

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
            PostMessageW(f.Handle, alt ? 0x104 : 0x100, (IntPtr)vk, (IntPtr)(alt ? 0x20000001 : 1));
            Application.DoEvents(); SetKeyboardState(new byte[256]);
        }

        static void Fits(string text)
        {
            using (var small = new Font("Segoe UI", 9.5f)) { int w = TextRenderer.MeasureText(text, small, Size.Empty, TextFormatFlags.NoPrefix).Width; Ok("fits (" + w + "): " + text, w <= 380); }
        }

        static IEnumerable<string> TooLong(Form f)
        {
            foreach (var c in All(f))
            {
                var l = c as Label; var b = c as Button;
                if (c.Left == 16 && b != null && c.Text.Length > 0 && TextRenderer.MeasureText(c.Text, c.Font, Size.Empty, TextFormatFlags.NoPrefix).Width > c.Width - 8) yield return c.Text + " on its button";
                if (c.Text == "" || (l != null && (l.AutoSize || l.AutoEllipsis)) || (b != null && b.AutoEllipsis) || (l == null && b == null)) continue;
                int w = TextRenderer.MeasureText(c.Text, c.Font, Size.Empty, TextFormatFlags.NoPrefix).Width;
                if (w > c.Width - (b != null ? 4 : 0)) yield return c.Text + " (" + w + " in " + c.Width + ")";
            }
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
                var w = f.SoundsForm; w.ShowNextTo(f); PumpFor(200);
                Func<Form, string, Control> find = (form, text) => All(form).First(c => c.Text == text);
                Control status = All(f).First(c => c.Bounds == new Rectangle(20, 550, 380, 20)), offer = All(f).First(c => c.Bounds == new Rectangle(20, 585, 230, 20)), yes = find(f, "Accept"), no = find(f, "No");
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
                    using (var a = Shot(f)) { g.Net.Join(new Room(code)); int n = i + 1; Ok("friend " + i + " shows up", PumpUntil(() => f.List.Rows.Length == n + 1, 8000)); using (var b = Shot(f)) Ok("only the list changes " + i, OnlyThere(f, a, b, f.List, status)); }
                    still("friend " + i);
                }
                PumpUntil(() => f.List.Rows.Count(r => r.Length > 1 && r[1].StartsWith("direct")) == 6, 8000);
                f.List.ScrollBy(3); Ok("scrolls", f.List.TopRow == 3); f.List.ScrollBy(99); Ok("to the end and no further", f.List.TopRow == 5); f.List.ScrollBy(-2);
                using (var a = Shot(f))
                {
                    friends[8].Net.Play(); PumpUntil(() => f.List.Rows.Any(r => r.Length > 2 && r[2] == "1"), 5000); PumpFor(1200);
                    Ok("stays where it was scrolled to", f.List.TopRow == 3); using (var b = Shot(f)) Ok("a press changes only list and status", OnlyThere(f, a, b, f.List, status));
                }
                still("scrolled"); foreach (var g in friends.Skip(3)) g.Net.Leave(0); Ok("friends leave", PumpUntil(() => f.List.Rows.Length == 4, 5000) && f.List.TopRow == 0); still("left");

                // a friend's sounds
                var ben = friends[0]; byte[] b1 = Tone(350, 1500), b2 = Tone(450, 1500); var s1 = ben.Add("air horn", b1); var s2 = ben.Add(new string('W', 24), b2);
                using (var a = Shot(f))
                {
                    ben.Net.SetMine(new[] { s1, s2 }); Ok("asks: " + f.OfferText, PumpUntil(() => f.OfferText.StartsWith("Friend 0: 2 sounds ("), 8000) && yes.Visible && no.Visible); PumpFor(100);
                    using (var b = Shot(f)) Ok("the question appears in its own place", OnlyThere(f, a, b, offer, yes, no, status, f.List));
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
                f.OpenSounds(); Press(w, find(w, "Ask again about refused ones")); Ok("unless wanted", PumpUntil(() => f.OfferText.Contains(": mystery ("), 3000)); still("again");

                // own keys
                w.ShowNextTo(f); string horn = file("my horn", 500), bruh = file("bruh", 600);
                Func<int, int, Control> cell = (row, col) => All(w).Single(c => c.Top == 62 + 34 * (row + 1) && c.Left == new[] { 16, 184, 356, 394 }[col]);
                using (var a = Shot(w))
                {
                    Press(w, cell(0, 0)); Ok("waits for a key", w.IsCapturing && cell(0, 0).Text == "Press keys…"); still("waiting");
                    Type(w, 0x11, 0x11); Ok("ctrl alone isn't enough", w.IsCapturing); Type(w, 0x31, 0x11); Ok("ctrl+1: " + w.StatusText, !w.IsCapturing && f.Bindings[0].Key.Name == "Ctrl+1" && cell(0, 0).Text == "Ctrl+1");
                    using (var b = Shot(w)) Ok("only that row changes", OnlyThere(w, a, b, cell(0, 0), cell(0, 1), cell(0, 2), cell(0, 3), All(w).First(c => c.Top == 442)));
                }
                Ok("sound: " + w.StatusText, w.SetSound(0, horn) && cell(0, 1).Text == "my horn" && cell(0, 2).Enabled); still("set");
                Press(w, cell(1, 0)); Type(w, 0x31, 0x11); Ok("taken: " + w.StatusText, w.IsCapturing && w.StatusText == "Ctrl+1 is already used for my horn."); Type(w, 0x41); Ok("a plain letter: " + w.StatusText, w.IsCapturing && w.StatusText.StartsWith("Hold Ctrl")); still("why not");
                Type(w, 0x46, 0x10); Ok("shift+F", f.Bindings[1].Key.Name == "Shift+F"); Press(w, cell(2, 0)); Type(w, 0x33, 0x12); Ok("alt+3", f.Bindings[2].Key.Name == "Alt+3"); Press(w, cell(3, 0)); Type(w, 0x74); Ok("F5", f.Bindings[3].Key.Name == "F5");
                Press(w, cell(4, 0)); Type(w, 0x65, 0x11, 0x10, 0x12); Ok("longest: " + f.Bindings[4].Key.Name, f.Bindings[4].Key.Name == "Ctrl+Shift+Alt+Num 5"); Press(w, cell(5, 0)); Type(w, 0x1B); Ok("esc", !w.IsCapturing && f.Bindings[5].Key.IsNone); still("keys");
                w.Drop(new[] { bruh }, 1); Ok("dropped on a row", cell(1, 1).Text == "bruh");
                w.Drop(Enumerable.Range(0, 12).Select(i => file(i == 0 ? new string('W', 40) : "more " + i, 900 + i)).ToArray(), -1); Ok("dropped many: " + w.StatusText, f.Bindings.All(b => b.Sound != null) && w.StatusText == "All 10 rows are full. 4 left out."); still("full");
                w.Drop(new[] { Path.Combine(data, "PartySoundboard.ini") }, 9); Ok("dropped rubbish: " + w.StatusText, w.StatusText.StartsWith("Only mp3")); still("rubbish");
                Press(w, cell(0, 2)); Ok("▶ plays it here", PumpUntil(() => Sound.Current == f.Bindings[0].Sound.Path, 2000) && f.Network.Presses == 0);
                Ok("friends are told", PumpUntil(() => ben.From("Ann").Length == 5, 8000) && ben.From("Ann").Any(x => x.Title == "my horn"));
                int before = ben.Box.Count; f.Press(new Combo(1, 0x31)); Ok("my key", PumpUntil(() => ben.Box.Count == before + 1 && ben.Box.Last != null && ben.Box.Last.Title == "my horn", 5000) && Sound.Current == f.Bindings[0].Sound.Path && f.StatusText == "You played my horn.");
                ben.Net.Want(ben.From("Ann").First(x => x.Title == "my horn"), ben.Id("Ann")); Ok("and a friend can have it", PumpUntil(() => ben.Got.Any(x => x.Key.Title == "my horn" && x.Value != null && x.Value.SequenceEqual(File.ReadAllBytes(horn))), 10000));
                if (pictures != null)
                {
                    foreach (int i in new[] { 9, 8, 7, 6, 5, 4 }) w.Clear(i); string[] names = { "air horn", "bruh moment", "sad trombone", "victory" }; for (int i = 0; i < 4; i++) w.SetSound(i, file(names[i], 1500 + i)); w.ActiveControl = null;
                    ben.Net.Name = "Ben"; friends[1].Net.Name = "Chris"; friends[2].Net.Leave(0); friends[2].Net.Name = "Dee"; friends[2].Net.Join(new Room(code)); friends[1].Net.SetMine(new[] { friends[1].Add("drum roll", Tone(1234, 2000)) }); PumpUntil(() => f.OfferText.StartsWith("Chris: drum roll"), 12000); PumpFor(7000); Sound.Close(); All(f).OfType<Slider>().Single().Value = 70; PumpFor(50);
                    MainForm.Snap(f, Path.Combine(pictures, "main.png")); MainForm.Snap(w, Path.Combine(pictures, "sounds.png")); All(f).OfType<Slider>().Single().Value = 0;
                }
                // deleted or replaced by hand
                w.SetKey(0, new Combo(1, 0x31)); w.SetSound(0, file("mine", 2100)); string mp = f.Bindings[0].Sound.Path; f.Press(new Combo(1, 0x31)); PumpFor(50); string len = Sound.Ask("length"); Sound.Close(mp); File.Delete(mp); File.WriteAllBytes(mp, Tone(700, 3000)); f.Press(new Combo(1, 0x31)); PumpFor(50);
                Ok("a replaced file: " + len + " then " + Sound.Ask("length"), len != Sound.Ask("length")); File.Delete(Path.Combine(src, "x")); Sound.Close(mp); File.Delete(mp); PumpFor(1000); f.Press(new Combo(1, 0x31)); PumpFor(50);
                Ok("a deleted one: " + f.StatusText, f.StatusText == "mine is gone. Choose it again in Sounds." && cell(0, 1).Text == "File is gone: choose again" && cell(0, 0).Text == "Ctrl+1"); still("deleted");
                // the sound that comes with the program, on a friend's extra key
                Func<int, Control> tab = col => cell(-1, col); const int T = SoundsWindow.TabRow; Action<string> tabRow = text => Ok("Tab row: " + tab(1).Text, tab(0).Text == "Tab" && tab(1).Text == text);
                tabRow("scoreboard (default)"); Ok("the default can't be reset", tab(2).Enabled && !tab(3).Enabled); Press(w, tab(0)); Ok("Tab's key stays: " + w.StatusText, !w.IsCapturing);
                Press(w, tab(2)); Ok("▶ plays the default", Sound.Current != null && SoundFormat.Hash(File.ReadAllBytes(Sound.Current)) == Sound.DefaultHash);
                string own = file("own tab", 2200); using (var a = Shot(w)) { Ok("another sound: " + w.StatusText, w.SetSound(T, own)); using (var b = Shot(w)) Ok("only the Tab row changes", OnlyThere(w, a, b, tab(0), tab(1), tab(2), tab(3), All(w).First(c => c.Top == 442))); }
                tabRow("own tab"); Ok("a copy of it", f.TabKey.Sound.Path.StartsWith(f.Sounds.Folder) && tab(3).Enabled); File.Delete(own); f.Press(Combo.Tab); Ok("Tab plays it: " + f.StatusText, PumpUntil(() => Sound.Current == f.TabKey.Sound.Path && f.StatusText == "You played own tab.", 3000)); still("own tab");
                Ok("friends are asked", PumpUntil(() => ben.From("Ann").Any(x => x.Title == "own tab"), 8000));
                PumpFor(450); ben.Net.Play(new SoundRef { Hash = Sound.DefaultHash, Ext = "wav", Size = 543084, Title = "sound" }, true);
                Ok("not my own Tab sound: " + f.StatusText, PumpUntil(() => f.StatusText.EndsWith(" played sound."), 5000)); Ok("but that one", Sound.Current != f.TabKey.Sound.Path && Sound.Current != null && SoundFormat.Hash(File.ReadAllBytes(Sound.Current)) == Sound.DefaultHash);
                string huge = Path.Combine(src, "huge.wav"); File.WriteAllBytes(huge, Tone(400, 130000)); Ok("too big: " + w.StatusText, !w.SetSound(T, huge) && w.StatusText.StartsWith("Too big")); tabRow("own tab");
                w.Drop(new[] { file("dropped", 2300) }, T); tabRow("dropped"); Ok("dropped on Tab, the others stay", f.TabKey.Key.Equals(Combo.Tab) && f.Bindings.All(b => b.Sound == null || b.Sound.Ref.Title != "dropped"));
                string lost = f.TabKey.Sound.Path; Sound.Close(lost); File.Delete(lost); f.Press(Combo.Tab); PumpFor(50); tabRow("File is gone: choose again"); Ok("says so: " + f.StatusText, f.StatusText == "The Tab sound is gone. Choose it again in Sounds." && !tab(2).Enabled && tab(3).Enabled); Fits(f.StatusText); still("Tab sound gone");
                Press(w, tab(3)); tabRow("scoreboard (default)"); f.Press(Combo.Tab); PumpFor(50); Ok("✕ brings the default back: " + w.StatusText, SoundFormat.Hash(File.ReadAllBytes(Sound.Current)) == Sound.DefaultHash && !tab(3).Enabled); Ok("nothing to ask friends then", PumpUntil(() => !ben.From("Ann").Any(x => x.Title == "dropped" || x.Title == "own tab"), 8000));
                w.SetSound(T, file("last tab", 2400)); still("Tab done");
                // a low screen
                using (var low = new Form { ClientSize = new Size(420, 636), FormBorderStyle = FormBorderStyle.FixedSingle }) { var b = new Button { Bounds = new Rectangle(256, 596, 76, 28) }; low.Controls.Add(b); Look.Fit(low, 600); low.Show(); PumpFor(50); low.ScrollControlIntoView(b); Ok("a low screen: everything can be reached", low.Height <= 600 && low.ClientRectangle.Contains(b.Bounds) && !low.HorizontalScroll.Visible); }
                string keys = string.Join(" ", f.Bindings.Select(b => b.Key.Save() + (b.Sound == null ? "" : b.Sound.Ref.Hash)));
                // leaving, joining, hiding
                f.LeaveRoom(); PumpFor(200); still("left the room"); f.JoinRoom(new Room(code)); PumpUntil(() => f.List.Rows.Length == 4, 8000); still("joined again");
                foreach (var c in All(f).OfType<CheckBox>().ToArray()) { c.Checked = !c.Checked; PumpFor(100); still(c.Text); c.Checked = !c.Checked; PumpFor(100); }
                foreach (var v in new[] { 0, 7, 100, 0 }) { All(f).OfType<Slider>().Single().Value = v; PumpFor(20); still("volume " + v); }
                w.Close(); Ok("closing it only hides it", !w.IsDisposed && !w.Visible && f.Visible); w.ShowNextTo(f); still("open again");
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
                Ok("in the same room " + round, Wait(() => Label(w, code), 4000));
                PostMessageW(w, 0x112, (IntPtr)0xF060, IntPtr.Zero); Ok("closes " + round, n.WaitForExit(6000)); if (!n.HasExited) n.Kill();
                var q = Settings.Load(); Ok("settings " + round, q.Name == "Zoë" && q.Volume == 0 && q.Hide && !q.Tray && !q.TabOn && q.LastCode == code);
            }
            string left = string.Join(",", Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x)); Ok("left: " + left, left == "PartySoundboard.exe,PartySoundboard.ini,sound.wav,TabSound.exe");
            log.AppendLine(good + " ok, " + bad + " failed"); File.WriteAllText(report, log.ToString()); return bad;
        }

        static void Press(Form f, Control c) { SendMessageW(c.Handle, 0xF5, IntPtr.Zero, IntPtr.Zero); Application.DoEvents(); }
    }
}

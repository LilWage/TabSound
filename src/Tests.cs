// Checks for PartySoundboard. "Tests.exe" stays on this PC; "Tests.exe online" also uses the real relay.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

namespace PartySoundboard
{
    static partial class Tests
    {
        static int good, bad;
        static readonly StringBuilder log = new StringBuilder();
        static void Ok(string what, bool cond) { if (cond) good++; else { bad++; Console.WriteLine("FAIL " + what); log.AppendLine("FAIL " + what); } }
        static bool Wait(Func<bool> f, int ms) { for (int i = 0; i < ms / 50; i++) { if (f()) return true; Thread.Sleep(50); } return f(); }

        /// A small ntfy on this PC: counts messages and open lines.
        class FakeRelay
        {
            readonly HttpListener web = new HttpListener();
            readonly List<HttpListenerResponse> lines = new List<HttpListenerResponse>();
            int next;
            public int Messages, Refused, Left = int.MaxValue; // Left: for today
            public int Uploads, Fetched; public bool Full; public List<byte[]> Stored = new List<byte[]>(); public Action<int> OnMessage; public readonly List<string> RefusedText = new List<string>();
            /// What was refused, as the room reads it.
            public string[] RefusedIn(Room r) { lock (lines) return RefusedText.Select(x => Encoding.UTF8.GetString(r.Open(Convert.FromBase64String(x)) ?? new byte[0])).ToArray(); }
            readonly Dictionary<string, byte[]> files = new Dictionary<string, byte[]>();
            public string Put(byte[] b) { lock (files) { string n = "file" + files.Count + ".bin"; files[n] = b; Stored.Add(b); return n; } }
            public void Lose() { lock (files) foreach (var k in files.Keys.ToArray()) files[k] = null; }
            public bool Down; public int SlowMs, Broken, LateMs; public string BrokenIn = ""; // Broken: so many messages fail, in this room if one is named; LateMs: how long the others take
            public void Cut() { Down = true; lock (lines) { foreach (var r in lines) try { r.Abort(); } catch (Exception) { } lines.Clear(); } }
            public bool Short;                                 // too fast, but not used up
            public DateTime Reset = DateTime.UtcNow;
            public static readonly string Url = "http://localhost:" + FreePort();

            static int FreePort()
            {
                var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start();
                int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p;
            }

            /// Everyone has finished joining: looked for their address, announced themselves and got all answers.
            /// On a slow computer some of that still goes on after they are connected.
            public bool Settled(params Box[] all)
            {
                if (!Wait(() => all.All(q => { lock (q.Heard) return q.Net.NoDirect || q.Said.Count > 0; }), 20000)) return false;
                int last = -1; var since = DateTime.UtcNow;
                return Wait(() => { if (Messages != last) { last = Messages; since = DateTime.UtcNow; } return (DateTime.UtcNow - since).TotalSeconds > 2; }, 30000);
            }

            public FakeRelay()
            {
                web.Prefixes.Add(Url + "/"); web.Start();
                var t = new Thread(() => { try { while (true) { var c = web.GetContext(); ThreadPool.QueueUserWorkItem(_ => { try { Serve(c); } catch (Exception) { } }); } } catch (Exception) { } });
                t.IsBackground = true; t.Start();
            }

            void Serve(HttpListenerContext c)
            {
                if (Down) { c.Response.Abort(); return; }
                if (c.Request.Url.AbsolutePath == "/v1/account")
                {
                    byte[] j = Encoding.UTF8.GetBytes("{\"limits\":{\"messages\":250},\"stats\":{\"messages\":9,\"messages_remaining\":" + (Left > 0 ? 50 : 0) + ",\"reset_at\":" + (long)(Reset - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds + "}}");
                    c.Response.OutputStream.Write(j, 0, j.Length); c.Response.Close(); return;
                }
                if (c.Request.Url.AbsolutePath.StartsWith("/file/"))
                {
                    byte[] b; Interlocked.Increment(ref Fetched); lock (files) files.TryGetValue(c.Request.Url.AbsolutePath.Substring(6), out b);
                    if (b == null) c.Response.StatusCode = 404; else c.Response.OutputStream.Write(b, 0, b.Length);
                    c.Response.Close(); return;
                }
                if (c.Request.HttpMethod == "PUT")
                {
                    var ms = new MemoryStream(); c.Request.InputStream.CopyTo(ms);
                    if (Full) { c.Response.StatusCode = 413; c.Response.Close(); return; }
                    Thread.Sleep(SlowMs);
                    Interlocked.Increment(ref Uploads); string att = "\"attachment\":{\"name\":\"" + c.Request.Headers["X-Filename"] + "\",\"url\":\"" + Url + "/file/" + Put(ms.ToArray()) + "\"}";
                    byte[] j = Encoding.UTF8.GetBytes("{\"id\":\"x\"," + att + "}"); c.Response.OutputStream.Write(j, 0, j.Length); c.Response.Close();
                    lock (lines) { Messages++; Tell("{\"id\":\"m" + ++next + "\",\"event\":\"message\",\"message\":\"" + c.Request.Headers["X-Message"] + "\"," + att + "}\n"); }
                    return;
                }
                if (c.Request.HttpMethod == "POST" && c.Request.Url.AbsolutePath.EndsWith(BrokenIn) && Interlocked.Decrement(ref Broken) >= 0) { c.Response.StatusCode = 500; c.Response.Close(); return; }
                if (c.Request.HttpMethod == "POST" && (Short || Interlocked.Decrement(ref Left) < 0))
                {
                    string no = new StreamReader(c.Request.InputStream).ReadToEnd(); lock (lines) RefusedText.Add(no);
                    Interlocked.Increment(ref Refused); c.Response.StatusCode = 429; c.Response.Close(); return;
                }
                if (c.Request.HttpMethod == "POST")
                {
                    string m = new StreamReader(c.Request.InputStream).ReadToEnd(); c.Response.Close(); var on = OnMessage; if (on != null) on(m.Length); if (LateMs > 0) Thread.Sleep(LateMs);
                    lock (lines) { Messages++; Tell("{\"id\":\"m" + ++next + "\",\"event\":\"message\",\"message\":\"" + m + "\"}\n"); }
                    return;
                }
                c.Response.SendChunked = true;
                lock (lines) { lines.Add(c.Response); Tell("{\"event\":\"keepalive\"}\n"); }
            }

            void Tell(string s)
            {
                byte[] b = Encoding.UTF8.GetBytes(s);
                foreach (var r in lines.ToArray()) { try { r.OutputStream.Write(b, 0, b.Length); r.OutputStream.Flush(); } catch (Exception) { lines.Remove(r); } }
            }

            public int Lines { get { lock (lines) { Tell("{\"event\":\"keepalive\"}\n"); Thread.Sleep(100); Tell("{\"event\":\"keepalive\"}\n"); return lines.Count; } } }
            public void Stop() { web.Close(); }
        }

        class Box
        {
            public Net Net;
            public List<string> Heard = new List<string>(), Said = new List<string>();
            public bool Loud = true, LastExtra;
            public SoundRef Last;
            public Box(string name, string relay, bool local, bool noDirect)
            {
                Net = new Net { Name = name, RelayBase = relay, NoDirect = noDirect, EchoMs = int.MaxValue }; // (that message would come in the middle of what is counted)
                if (local) Net.Bind = IPAddress.Loopback;
                Net.Played += (who, me, s, extra, face) => { if (!me) lock (Heard) { Heard.Add(who); Last = s; LastExtra = extra; } };
                Net.Info += s => { lock (Heard) Said.Add(s); if (Loud) Console.WriteLine("  [" + name + "] " + s); };
                Net.Start();
            }
            public int Count { get { lock (Heard) return Heard.Count; } }
            public bool Sees(int n, bool direct) { var f = Net.Friends(); return f.Count == n && f.All(x => x.Direct == direct); }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessageW(IntPtr h, int msg, IntPtr w, IntPtr l);

        static void Mouse(System.Windows.Forms.Control c, int msg, bool button, int x, int y)
        {
            SendMessageW(c.Handle, msg, (IntPtr)(button ? 1 : 0), (IntPtr)((y << 16) | (x & 0xFFFF)));
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr FindWindowW(string cls, string title);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool PostMessageW(IntPtr h, int msg, IntPtr w, IntPtr l);

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string title);

        /// "Tests.exe update PartySoundboard.exe new.zip result.txt": a real update from a web server on this PC. Both
        /// programs are built with /define:UPDATETEST, the one in new.zip as v9.9.
        static int UpdateTests(string exe, string zip, string report)
        {
            byte[] body = File.ReadAllBytes(zip);
            string sha; using (var h = System.Security.Cryptography.SHA256.Create()) sha = Room.Hex(h.ComputeHash(body));
            string claim = new string('0', 64);
            var web = new HttpListener(); web.Prefixes.Add("http://localhost:47811/"); web.Start();
            ThreadPool.QueueUserWorkItem(_ => { try { while (true) { var c = web.GetContext(); byte[] b = c.Request.Url.AbsolutePath == "/latest" ? Encoding.UTF8.GetBytes("{\"tag_name\":\"v9.9\",\"assets\":[{\"name\":\"PartySoundboard.zip\",\"browser_download_url\":\"http://localhost:47811/download/v9.9/PartySoundboard.zip\",\"digest\":\"sha256:" + claim + "\",\"size\":" + body.Length + "}]}") : body; c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); } } catch (Exception) { } });
            const string code = "K7Q2-M9XD-4PTW";
            string ini = Path.Combine(Environment.GetEnvironmentVariable("PARTYSOUNDBOARD_DATA"), "PartySoundboard.ini"), dir = Path.GetDirectoryName(exe), mine = Path.Combine(dir, "my own sound.wav");
            Sound.WriteDefault(mine);
            File.WriteAllText(ini, "name=Zoë\r\nsound=" + mine + "\r\nvolume=13\r\nhide=on\r\ntray=on\r\ntab=off\r\nroom=" + Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(code), null, System.Security.Cryptography.DataProtectionScope.CurrentUser)));
            Func<string> settings = () => { var q = Settings.Load(); return q.Name + "|" + q.Sound + "|" + q.Volume + "|" + q.Hide + "|" + q.Tray + "|" + q.TabOn + "|" + q.LastCode; };
            string before = settings(); byte[] old = File.ReadAllBytes(exe);
            var a = System.Diagnostics.Process.Start(exe, "--local"); IntPtr w = IntPtr.Zero;
            Ok("opens", Wait(() => { w = FindWindowW(null, "PartySoundboard"); return w != IntPtr.Zero && IsWindowVisible(w); }, 8000));
            Func<string, IntPtr> button = t => Find(w, t, "BUTTON");
            PostMessageW(button("Settings"), 0xF5, IntPtr.Zero, IntPtr.Zero); Thread.Sleep(300); // the page with the updates
            PostMessageW(button("Check for updates"), 0xF5, IntPtr.Zero, IntPtr.Zero);
            Ok("offers it", Wait(() => button("Update to v9.9") != IntPtr.Zero, 8000)); Thread.Sleep(1000);
            Ok("and only offers it", !a.HasExited && button("Update to v9.9") != IntPtr.Zero); PostMessageW(button("Update to v9.9"), 0xF5, IntPtr.Zero, IntPtr.Zero); Thread.Sleep(2500); // the checksum is wrong
            Ok("a damaged download isn't installed", !a.HasExited && old.SequenceEqual(File.ReadAllBytes(exe)) && Directory.GetFiles(dir, "*.new").Length == 0);
            claim = sha;
            PostMessageW(button("Update to v9.9"), 0xF5, IntPtr.Zero, IntPtr.Zero);
            Ok("one click: the old version ends", a.WaitForExit(15000)); if (!a.HasExited) a.Kill();
            Ok("the new one opens", Wait(() => { w = FindWindowW(null, "PartySoundboard"); return w != IntPtr.Zero && IsWindowVisible(w); }, 15000));
            uint id; GetWindowThreadProcessId(w, out id); var n = System.Diagnostics.Process.GetProcessById((int)id);
            Ok("it is the new program", !old.SequenceEqual(File.ReadAllBytes(exe)) && string.Equals(n.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase));
            Ok("still in the room", Wait(() => Label(w, MainForm.Dots), 4000));
            PostMessageW(button("Settings"), 0xF5, IntPtr.Zero, IntPtr.Zero); Thread.Sleep(300);
            PostMessageW(button("Check for updates"), 0xF5, IntPtr.Zero, IntPtr.Zero); Thread.Sleep(1500);
            Ok("and up to date", Label(w, "No update: you have the latest version, v9.9."));
            Ok("also on the button", button("Latest version ✓") != IntPtr.Zero);
            Ok("for a few seconds", Wait(() => button("Check for updates") != IntPtr.Zero, 9000));
            Ok("every setting kept: " + settings(), settings() == before);
            Ok("own sound kept, nothing left over", File.Exists(mine) && Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(q => q).SequenceEqual(new[] { "my own sound.wav", "PartySoundboard.exe" }));
            n.Kill(); web.Stop();
            log.AppendLine(good + " ok, " + bad + " failed");
            File.WriteAllText(report, log.ToString());
            return bad;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr h, out uint process);
        delegate bool EachWindow(IntPtr h, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool EnumChildWindows(IntPtr parent, EachWindow f, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
        static bool Label(IntPtr w, string text) { return Find(w, text, null) != IntPtr.Zero; }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);

        /// A window inside w, however deep (the pages are inside the main window), with this text and a class name
        /// that contains cls (WinForms names its classes like WindowsForms10.BUTTON.app.0.1234_r9_ad1).
        static IntPtr Find(IntPtr w, string text, string cls)
        {
            IntPtr found = IntPtr.Zero;
            EnumChildWindows(w, (h, l) =>
            {
                var s = new StringBuilder(200); GetWindowTextW(h, s, 200);
                if (s.ToString() != text) return true;
                var c = new StringBuilder(200); GetClassNameW(h, c, 200);
                if (cls != null && c.ToString().IndexOf(cls, StringComparison.OrdinalIgnoreCase) < 0) return true;
                found = h; return false;
            }, IntPtr.Zero);
            return found;
        }

        /// "Tests.exe window PartySoundboard.exe result.txt": the real program, its tray and a second start.
        static int WindowTests(string exe, string report)
        {
            string data = Environment.GetEnvironmentVariable("PARTYSOUNDBOARD_DATA"), ini = Path.Combine(data, "PartySoundboard.ini");
            foreach (bool tray in new[] { false, true })
            {
                File.WriteAllText(ini, "name=Ann\r\ntray=" + (tray ? "on" : "off"));
                var a = System.Diagnostics.Process.Start(exe, "--local");
                IntPtr w = IntPtr.Zero;
                Ok("opens", Wait(() => { w = FindWindowW(null, "PartySoundboard"); return w != IntPtr.Zero && IsWindowVisible(w); }, 8000));
                PostMessageW(w, 0x112, (IntPtr)0xF060, IntPtr.Zero); // the X
                if (!tray)
                {
                    var next = System.Diagnostics.Process.Start(exe, "--local"); // at once
                    Ok("not ticked: the X ends it", a.WaitForExit(6000) && a.ExitCode == 0); if (!a.HasExited) a.Kill();
                    Ok("opened again at once: a new one comes", Wait(() => { w = FindWindowW(null, "PartySoundboard"); return w != IntPtr.Zero && IsWindowVisible(w); }, 12000) && !next.HasExited);
                    PostMessageW(w, 0x112, (IntPtr)0xF060, IntPtr.Zero); Ok("and closes", next.WaitForExit(6000)); if (!next.HasExited) next.Kill();
                    continue;
                }
                Ok("ticked: the X hides it", Wait(() => !IsWindowVisible(w), 4000) && !a.WaitForExit(1500));
                Ok("remembers it told about the tray", File.ReadAllText(ini).Contains("tray=told"));
                for (int i = 0; i < 3; i++)
                {
                    var b = System.Diagnostics.Process.Start(exe, "--local");
                    Ok("a second start leaves", b.WaitForExit(6000)); if (!b.HasExited) b.Kill();
                    Ok("and brings the first one back", Wait(() => IsWindowVisible(w), 4000));
                    PostMessageW(w, 0x112, (IntPtr)0xF060, IntPtr.Zero);
                    Ok("hides again", Wait(() => !IsWindowVisible(w), 4000) && !a.HasExited);
                }
                PostMessageW(w, 0x11, IntPtr.Zero, IntPtr.Zero); PostMessageW(w, 0x16, (IntPtr)1, IntPtr.Zero); // Windows shuts down
                Ok("doesn't hold up a shutdown", a.WaitForExit(6000)); if (!a.HasExited) a.Kill();
            }
            // the "hide" box is remembered
            foreach (bool on in new[] { true, false })
            {
                File.WriteAllText(ini, "name=Ann\r\nhide=" + (on ? "off" : "on"));
                for (int round = 0; round < 2; round++)
                {
                    var d = System.Diagnostics.Process.Start(exe, "--local"); IntPtr dw = IntPtr.Zero;
                    Wait(() => { dw = FindWindowW(null, "PartySoundboard"); return dw != IntPtr.Zero && IsWindowVisible(dw); }, 8000);
                    PostMessageW(Find(dw, "Settings", "BUTTON"), 0xF5, IntPtr.Zero, IntPtr.Zero); Thread.Sleep(300); // the page it is on
                    IntPtr box = Find(dw, "Hide my internet address from friends (a bit slower)", "BUTTON");
                    // a click flips what it was: the second time that is only right if the first was remembered
                    bool expect = round == 0 ? on : !on;
                    SendMessageW(box, 0xF5, IntPtr.Zero, IntPtr.Zero);
                    Ok("hide " + on + ", start " + (round + 1), box != IntPtr.Zero && Wait(() => File.ReadAllText(ini).Contains("hide=" + (expect ? "on" : "off")), 2000));
                    PostMessageW(dw, 0x112, (IntPtr)0xF060, IntPtr.Zero); if (!d.WaitForExit(6000)) d.Kill();
                }
            }
            // Task Manager's way of closing ends it, ticked or not
            File.WriteAllText(ini, "tray=on");
            var c = System.Diagnostics.Process.Start(exe, "--local"); IntPtr v = IntPtr.Zero;
            Wait(() => { v = FindWindowW(null, "PartySoundboard"); return v != IntPtr.Zero && IsWindowVisible(v); }, 8000);
            PostMessageW(v, 0x10, IntPtr.Zero, IntPtr.Zero); Ok("Task Manager can end it", c.WaitForExit(6000)); if (!c.HasExited) c.Kill();
            log.AppendLine(good + " ok, " + bad + " failed");
            File.WriteAllText(report, log.ToString());
            return bad;
        }

        static bool TabKey(Trigger t, int vk, bool up, bool modifier, DateTime now) { return t.Press(vk, up, modifier ? Combo.Ctrl : 0, now).Equals(Combo.Tab); }

        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false); // labels are drawn as in the program
            Net.SettleMs = 0;
            if (args.Length == 3 && args[0] == "window") return WindowTests(args[1], args[2]);
            if (args.Length == 4 && args[0] == "update") return UpdateTests(args[1], args[2], args[3]);
            if (args.Length == 3 && args[0] == "ui") return UiTests(args[1], args[2] == "-" ? null : args[2]);
            if (args.Length == 3 && args[0] == "rename") return RenameTests(args[1], args[2]);
            KeyChecks(); FileChecks(); ConvertChecks(); string pictures = args.Contains("pictures") ? Directory.CreateDirectory("pictures").FullName : null; FontChecks(); FittingChecks(); ScaleChecks(pictures); ProgramChecks(pictures); PictureChecks(); LargePictureChecks(); FilmChecks(); FaceChecks(pictures); if (!args.Contains("nosound")) OneAtATime(); ShareChecks(); PictureShareChecks(); DelayChecks(); DoorChecks(); TotalChecks(); HistoryChecks(); ReviewChecks();
            if (args.Contains("new")) { Console.WriteLine(good + " ok, " + bad + " failed"); return bad; }
            // room codes and sealing
            Ok("code tidy", Room.Normalize(" k7q2 m9xd-4ptw ") == "K7Q2-M9XD-4PTW");
            foreach (var s in new[] { null, "", "abc", "K7Q2-M9XD-4PT0", "K7Q2-M9XD-4PTW-A", "!!!!" }) Ok("bad code " + s, Room.Normalize(s) == null);
            var codes = Enumerable.Range(0, 200).Select(_ => Room.NewCode()).ToArray();
            Ok("new codes", codes.All(q => Room.Normalize(q) == q) && codes.Distinct().Count() == 200);
            var r = new Room(codes[0]); var r2 = new Room(codes[1]);
            byte[] plain = Encoding.UTF8.GetBytes("PLAY|x|Zoë|1|2"), sealedBox = r.Seal(plain);
            Ok("open", plain.SequenceEqual(r.Open(sealedBox)));
            Ok("same code, same key", plain.SequenceEqual(new Room(codes[0].ToLower()).Open(sealedBox)));
            Ok("other room can't", r2.Open(sealedBox) == null && r.Topic != r2.Topic);
            for (int i = 0; i < sealedBox.Length; i++) { var t = (byte[])sealedBox.Clone(); t[i] ^= 1; Ok("tampered " + i, r.Open(t) == null); }
            Ok("rubbish", r.Open(new byte[3]) == null && r.Open(new byte[64]) == null && r.Open(null) == null);
            Ok("topic hides code", !r.Topic.ToUpper().Contains(codes[0].Replace("-", "")));

            RecordChecks(); WindowChecks(); AgainChecks();
            // address lookup
            byte[] tx = Enumerable.Range(1, 12).Select(i => (byte)i).ToArray();
            byte[] resp = new byte[32]; resp[0] = 1; resp[1] = 1; resp[3] = 12; resp[4] = 0x21; resp[5] = 0x12; resp[6] = 0xA4; resp[7] = 0x42; Buffer.BlockCopy(tx, 0, resp, 8, 12);
            resp[21] = 0x20; resp[23] = 8; resp[25] = 1; int port = 51000 ^ 0x2112; resp[26] = (byte)(port >> 8); resp[27] = (byte)port; resp[28] = 203 ^ 0x21; resp[29] = 0 ^ 0x12; resp[30] = 113 ^ 0xA4; resp[31] = 7 ^ 0x42;
            Ok("stun", "203.0.113.7:51000" == "" + Stun.Parse(resp, tx));
            Ok("stun other request", Stun.Parse(resp, new byte[12]) == null);
            for (int n = 0; n < 32; n++) { var cut = resp.Take(n).ToArray(); try { Stun.Parse(cut, tx); } catch (Exception) { Ok("stun cut " + n, false); } }
            Ok("endpoints", "1.2.3.4:5" == "" + Net.ParseEp("1.2.3.4:5") && Net.ParseEp("-") == null && Net.ParseEp("1.2.3.4:99999") == null && Net.ParseEp("x:1") == null);
            Ok("names", Net.Clean(" a|b\n ") == "ab" && Net.Clean("") == "Friend" && Net.Clean(new string('x', 99)).Length == 24);
            Ok("fresh", Net.Fresh("1000", 1200) && !Net.Fresh("1000", 1400) && !Net.Fresh("x", 0));

            // the key
            var k = new Trigger(); var now = DateTime.UtcNow;
            Ok("tab", TabKey(k, 9, false, false, now));
            Ok("held", !TabKey(k, 9, false, false, now.AddSeconds(2)));
            TabKey(k, 9, true, false, now); Ok("too soon", !TabKey(k, 9, false, false, now.AddSeconds(0.3)));
            TabKey(k, 9, true, false, now); Ok("again", TabKey(k, 9, false, false, now.AddSeconds(3)));
            TabKey(k, 9, true, false, now); Ok("alt+tab", !TabKey(k, 9, false, true, now.AddSeconds(6)));
            TabKey(k, 9, true, false, now); Ok("other key", !TabKey(k, 65, false, false, now.AddSeconds(9)));
            foreach (int m in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C })
            {
                var j = new Trigger(); TabKey(j, m, false, false, now);
                Ok("late with " + m, !TabKey(j, 9, false, false, now.AddSeconds(0.1)));
                TabKey(j, 9, true, false, now); TabKey(j, m, true, false, now);
                Ok("normal after " + m, TabKey(j, 9, false, false, now.AddSeconds(0.5)));
                var l = new Trigger(); TabKey(l, m, false, false, now); // its "let go" never came
                Ok("not stuck on " + m, TabKey(l, 9, false, false, now.AddSeconds(5)));
                var h = new Trigger(); TabKey(h, m, false, false, now);
                Ok("held long " + m, !TabKey(h, 9, false, true, now.AddSeconds(60)));
            }
            byte[] raw = new byte[RawKeys.Header + 16]; raw[0] = 1; raw[RawKeys.Header + 6] = 9;
            int vk; bool up;
            Ok("raw down", RawKeys.Parse(raw, out vk, out up) && vk == 9 && !up);
            raw[RawKeys.Header + 2] = 1; Ok("raw up", RawKeys.Parse(raw, out vk, out up) && up);
            raw[0] = 0; Ok("raw mouse", !RawKeys.Parse(raw, out vk, out up));

            // updates
            Ok("has a version: " + Updater.Current, Updater.Number(Updater.Current) != null);
            Ok("numbers", Updater.Number("v1.2").Equals(Updater.Number("1.2.0")) && Updater.Number("v1.10") > Updater.Number("v1.9") && Updater.Number("v2") > Updater.Number("v1.99.9"));
            foreach (var t in new[] { null, "", "v", "v1.", "v1.2-beta", "latest", "1.2.3.4.5", "v-1", "v1.9999999" }) Ok("not a version: " + t, Updater.Number(t) == null);
            string hash = new string('a', 64), from = "https://github.com/LilWage/PartySoundboard/releases/download/v1.3/PartySoundboard.zip";
            Func<string, string, string, string, string> answer = (tag, name, url, dig) => "{\"tag_name\":\"" + tag + "\",\"assets\":[{\"name\":\"" + name + "\",\"browser_download_url\":\"" + url + "\",\"digest\":\"" + dig + "\",\"size\":5}]}";
            var rel = Updater.Parse(answer("v999.3", "PartySoundboard.zip", from, "sha256:" + hash));
            Ok("release", rel != null && rel.Ready && rel.Sha256 == hash && rel.Size == 5 && Updater.IsNewer(rel));
            Ok("older isn't newer", !Updater.IsNewer(Updater.Parse(answer("v0.1", "PartySoundboard.zip", from, "sha256:" + hash))) && !Updater.IsNewer(Updater.Parse(answer(Updater.Current, "PartySoundboard.zip", from, "sha256:" + hash))));
            Ok("no checksum, no update", !Updater.Parse(answer("v999", "PartySoundboard.zip", from, "")).Ready);
            foreach (var url in new[] { "https://github.com/Someone/PartySoundboard/releases/download/v1/PartySoundboard.zip", "http://github.com/LilWage/PartySoundboard/releases/download/v1/PartySoundboard.zip", "https://example.com/PartySoundboard.zip", "https://github.com/LilWage/PartySoundboard-x/releases/download/v1/PartySoundboard.zip", "https://github.com.example.com/LilWage/PartySoundboard/releases/download/v1/PartySoundboard.zip" })
                Ok("not from there: " + url, !Updater.Parse(answer("v999", "PartySoundboard.zip", url, "sha256:" + hash)).Ready);
            Ok("still being built", !Updater.Parse("{\"tag_name\":\"v999\",\"assets\":[]}").Ready);
            foreach (var t in new[] { "", "{}", "[]", "null", "<html>", "{\"tag_name\":5}", "{\"tag_name\":\"v1.3\",\"assets\":5}" }) Ok("rubbish answer " + t, Updater.Parse(t) == null);
            byte[] program = new byte[5000]; program[0] = (byte)'M'; program[1] = (byte)'Z';
            Func<string, byte[], byte[]> zipped = (name, body) => { var ms = new MemoryStream(); using (var z = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true)) using (var o = z.CreateEntry(name).Open()) o.Write(body, 0, body.Length); return ms.ToArray(); };
            Func<byte[], string> sum = v => { using (var h = System.Security.Cryptography.SHA256.Create()) return Room.Hex(h.ComputeHash(v)); };
            Func<Action, bool> refuses = act => { try { act(); return false; } catch (InvalidDataException) { return true; } };
            var good1 = zipped("PartySoundboard/PartySoundboard.exe", program);
            Ok("unpacks", program.SequenceEqual(Updater.Unpack(good1, good1.Length, sum(good1))));
            Ok("damaged", refuses(() => Updater.Unpack(good1, good1.Length, hash)) && refuses(() => Updater.Unpack(good1, good1.Length + 1, sum(good1))));
            foreach (var name in new[] { "PartySoundboard.exe", "PartySoundboard/other.exe", "x/PartySoundboard/PartySoundboard.exe" }) { var w = zipped(name, program); Ok("wrong file " + name, refuses(() => Updater.Unpack(w, w.Length, sum(w)))); }
            var text = zipped("PartySoundboard/PartySoundboard.exe", new byte[5000]); Ok("not a program", refuses(() => Updater.Unpack(text, text.Length, sum(text))));
            string dir = Path.Combine(Path.GetTempPath(), "partysoundboard update test " + System.Diagnostics.Process.GetCurrentProcess().Id); if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir);
            string exe = Path.Combine(dir, "PartySoundboard.exe"); File.WriteAllText(exe, "old");
            Updater.Install(program, exe); Ok("installed", File.ReadAllBytes(exe).Length == 5000 && Directory.GetFiles(dir).Length == 2);
            Updater.Install(program, exe); Updater.CleanUp(exe); Ok("cleaned up", Directory.GetFiles(dir).Length == 1);
            var named = new Release { Tag = "v9.9" }; Ok("only what the button says", Updater.Agreed("Update to v9.9", named) && !Updater.Agreed("Check for updates", named) && !Updater.Agreed("Update to v9.8", named));
            File.WriteAllText(exe, "old"); Directory.CreateDirectory(Path.Combine(dir, "PartySoundboard.old.exe")); // in the way
            bool threw = false; try { Updater.Install(program, exe); } catch (Exception) { threw = true; }
            Ok("a failed update changes nothing", threw && File.ReadAllText(exe) == "old" && Directory.GetFiles(dir).Length == 1);
            Directory.Delete(dir, true);

            // three friends and a stranger on this PC
            var a = new Box("Ann", "memory", true, false); var b = new Box("Ben", "memory", true, false); var c = new Box("Cy", "memory", true, false); var x = new Box("Stranger", "memory", true, false);
            var room = new Room(Room.NewCode());
            a.Net.Join(room); b.Net.Join(new Room(room.Code)); c.Net.Join(new Room(room.Code.ToLower())); x.Net.Join(new Room(Room.NewCode()));
            Ok("all connect directly", Wait(() => a.Sees(2, true) && b.Sees(2, true) && c.Sees(2, true), 6000));
            Ok("stranger alone", x.Net.Friends().Count == 0);
            a.Net.Play(); Wait(() => b.Count == 1 && c.Count == 1, 5000); Thread.Sleep(450);
            Ok("everyone hears it once", a.Count == 0 && b.Count == 1 && c.Count == 1 && x.Count == 0 && b.Heard[0] == "Ann");
            var flood = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 20; i++) b.Net.Play(); Wait(() => a.Count >= 1 && c.Count >= 2, 5000); Thread.Sleep(450); long most = flood.ElapsedMilliseconds / 400;
            Ok("a flood is held back: " + a.Count, a.Count >= 1 && a.Count <= most && c.Count >= 2 && c.Count <= 1 + most && b.Count == 1);
            Wait(() => a.Net.Friends().All(f => f.Rtt >= 0), 6000);
            Ok("delay", a.Net.Friends().All(f => f.Rtt >= 0 && f.Rtt < 100)); Console.WriteLine("  delay on this PC: " + string.Join(", ", a.Net.Friends().Select(f => f.Rtt + " ms")));
            c.Net.Leave(500); Ok("leaving", Wait(() => a.Sees(1, true) && b.Sees(1, true), 3000));
            c.Net.Join(new Room(room.Code)); Ok("coming back", Wait(() => a.Sees(2, true) && c.Sees(2, true), 6000));
            // one friend behind a router that blocks everything direct
            var d = new Box("Dee", "memory", true, true); d.Net.Join(new Room(room.Code));
            Ok("blocked friend is listed", Wait(() => a.Net.Friends().Count == 3 && d.Net.Friends().Count == 3, 4000));
            Thread.Sleep(1500); int a0 = a.Count, b0 = b.Count, d0 = d.Count;
            a.Net.Play(); Ok("blocked friend hears it through the relay", Wait(() => d.Count == d0 + 1 && b.Count == b0 + 1, 5000)); Thread.Sleep(450);
            d.Net.Play(); Ok("and is heard", Wait(() => a.Count == a0 + 1 && b.Count == b0 + 2, 5000)); Thread.Sleep(450);
            // messages made by hand, as a nasty member of the room could
            Func<string, string> box = t => Convert.ToBase64String(room.Seal(Encoding.UTF8.GetBytes(t)));
            int before = a.Count; string fid = "0123456789abcdef", play = box("PLAY|" + fid + "|Old|1|" + Net.NowS());
            a.Net.FromRelay(room.Topic, play); Thread.Sleep(700); a.Net.FromRelay(room.Topic, box("BYE|" + fid + "|" + Net.NowS())); a.Net.FromRelay(room.Topic, play); Ok("a copied message plays once: " + before + " then " + string.Join(",", a.Heard), a.Count == before + 1);
            a.Net.FromRelay(room.Topic, box("PLAY|" + fid + "|Old|2|" + (Net.NowS() - 900))); Ok("an old message doesn't", a.Count == before + 1);
            foreach (var t in new[] { "", "|", "PLAY", "PLAY|" + fid, "PLAY|" + fid + "|n|x|y", "HI|" + fid + "|n|1|1", "HERE|" + fid + "|n|a|b|c", "WHAT|" + fid + "|1|2|3", new string('|', 900) }) a.Net.FromRelay(room.Topic, box(t));
            a.Net.FromRelay(room.Topic, "not base64 !"); a.Net.FromRelay(room.Topic, new string('A', 100000)); a.Net.FromRelay("other", play);
            flood.Restart(); for (int i = 0; i < 100; i++) a.Net.FromRelay(room.Topic, box("PLAY|" + (i + 5000).ToString("x16") + "|Many|1|" + Net.NowS()));
            Ok("a flood under many names: " + (a.Count - before), a.Count - before <= 3 + flood.ElapsedMilliseconds / 150);
            lock (a.Heard) a.Heard.RemoveAll(h => h == "Many");
            Ok("rubbish does nothing", a.Count == before + 1);
            for (int i = 0; i < 200; i++) a.Net.FromRelay(room.Topic, box("HERE|" + i.ToString("x16") + "|Fake|8.8.8.8:53|224.0.0.1:5000|" + Net.NowS()));
            Ok("a room has a limit: " + a.Net.Friends().Count, a.Net.Friends().Count == 32);
            // how often everyone pressed: the same for all, also for people who join later
            var e1 = new Box("Eve", "memory", true, false); var f1 = new Box("Fay", "memory", true, false); var room2 = new Room(Room.NewCode());
            e1.Net.Join(room2); f1.Net.Join(new Room(room2.Code)); Ok("two more", Wait(() => e1.Sees(1, true) && f1.Sees(1, true), 6000));
            for (int i = 0; i < 3; i++) { e1.Net.Play(); Thread.Sleep(450); } f1.Net.Play();
            Func<Box, string, int> count = (who, name) => who.Net.Friends().Where(q => q.Name == name).Select(q => q.Presses).DefaultIfEmpty(-1).First();
            Ok("counts", Wait(() => count(f1, "Eve") == 3 && count(e1, "Fay") == 1 && e1.Net.Presses == 3 && f1.Count == 3, 5000));
            var g1 = new Box("Gus", "memory", true, false); var h1 = new Box("Hal", "memory", true, true); g1.Net.Join(new Room(room2.Code)); h1.Net.Join(new Room(room2.Code));
            Ok("late joiners see them", Wait(() => count(g1, "Eve") == 3 && count(g1, "Fay") == 1 && count(h1, "Eve") == 3 && count(h1, "Fay") == 1, 6000));
            Ok("and start at 0", count(e1, "Gus") == 0 && count(e1, "Hal") == 0);
            f1.Net.Join(new Room(room2.Code)); Ok("kept after joining again", Wait(() => count(e1, "Fay") == 1 && count(h1, "Fay") == 1, 6000));
            // matches: everyone's counter starts again at the same moment, the totals stay. Eve made the room; Hal is only on the relay
            Func<Box, string, int> match = (who, name) => who.Net.Friends().Where(q => q.Name == name).Select(q => q.Match).DefaultIfEmpty(-1).First(); var started = new List<string>();
            var all4 = new[] { e1, f1, g1, h1 }; foreach (var q in all4) { var q2 = q; q.Net.MatchStarted += (who, mine, total) => { lock (started) started.Add(q2.Net.Name + " " + who + " " + mine + (total ? " total" : "")); }; }
            Ok("before the first match it counts from coming in", match(h1, "Eve") == 3 && e1.Net.Match == 3 && match(e1, "Hal") == 0); Ok("without a creator everyone may", all4.All(q => q.Net.CanReset));
            e1.Net.Join(new Room(room2.Code), true); Ok("only the creator may", Wait(() => e1.Net.CanReset && !f1.Net.CanReset && !g1.Net.CanReset && !h1.Net.CanReset, 6000) && !f1.Net.ResetMatch() && !h1.Net.ResetMatch());
            Ok("everyone back", Wait(() => all4.All(q => q.Net.Friends().Count == 3), 6000)); Ok("a new match", e1.Net.ResetMatch());
            Ok("everyone at 0, totals stay", Wait(() => all4.All(q => q.Net.Match == 0 && q.Net.Friends().All(z => z.Match == 0)) && count(h1, "Eve") == 3 && count(e1, "Fay") == 1 && e1.Net.Presses == 3, 5000));
            Thread.Sleep(600); lock (started) Ok("told once: " + string.Join(", ", started), started.Count == 4 && started.Contains("Eve Eve True") && started.Contains("Fay Eve False") && started.Contains("Hal Eve False"));
            e1.Net.Play(); Thread.Sleep(450); h1.Net.Play(); Thread.Sleep(450); h1.Net.Play();
            Ok("both counters go on", Wait(() => new[] { f1, g1, h1 }.All(q => match(q, "Eve") == 1 && count(q, "Eve") == 4) && new[] { e1, f1, g1 }.All(q => match(q, "Hal") == 2 && count(q, "Hal") == 2) && h1.Net.Match == 2, 5000));
            var i1 = new Box("Ida", "memory", true, false); i1.Net.Join(new Room(Room.NewCode())); i1.Net.Play(); i1.Net.Join(new Room(room2.Code));
            Ok("a late joiner sees the match", Wait(() => match(i1, "Eve") == 1 && count(i1, "Eve") == 4 && match(i1, "Hal") == 2 && match(i1, "Fay") == 0 && count(i1, "Fay") == 1, 6000)); Ok("and starts at 0 in it", i1.Net.Match == 0 && i1.Net.Presses == 1 && Wait(() => match(e1, "Ida") == 0 && count(e1, "Ida") == 1 && match(h1, "Ida") == 0, 3000));
            h1.Net.Join(new Room(room2.Code)); Ok("back in the same match", h1.Net.Match == 2 && Wait(() => match(e1, "Hal") == 2 && match(h1, "Eve") == 1, 6000));
            g1.Net.Play(); Thread.Sleep(450); g1.Net.Leave(500); e1.Net.ResetMatch(); Thread.Sleep(300); g1.Net.Join(new Room(room2.Code)); Ok("a match missed while away", Wait(() => g1.Net.Match == 0 && match(g1, "Eve") == 0 && match(e1, "Gus") == 0 && count(e1, "Gus") == 1, 6000));
            Func<string, string> sealed2 = t => Convert.ToBase64String(room2.Seal(Encoding.UTF8.GetBytes(t))); e1.Net.Play(); int m1 = e1.Net.Match;
            foreach (var t in new[] { "RESET|00000000000000bb|Bad|" + Net.NowS() + "|1", "RESET|00000000000000bb|Bad|" + Net.NowS() + "|x", "RESET|00000000000000bb|Bad|" + Net.NowS() + "|" + (Net.NowS() + 99999), "RESET|00000000000000bb|Bad|" + (Net.NowS() - 900) + "|" + (Net.NowS() + 50), "RESET|00000000000000bb|Bad", "HERE|00000000000000bb|Bad|-|-|" + Net.NowS() + "|5|||9999999999999.-1.7", "HERE|00000000000000bb|Bad|-|-|" + Net.NowS() + "|5|||" + long.MaxValue + ".0.0" }) e1.Net.FromRelay(room2.Topic, sealed2(t));
            Ok("odd matches ignored", m1 == 1 && e1.Net.Match == 1); e1.Net.FromRelay(room2.Topic, sealed2("PLAY|00000000000000bb|Bad|6|" + Net.NowS())); Ok("an older version's presses count for the match too: " + match(e1, "Bad"), match(e1, "Bad") == 1 && count(e1, "Bad") == 6);
            e1.Net.Leave(500); Ok("everyone may again when the creator is gone", Wait(() => f1.Net.CanReset && h1.Net.CanReset, 5000)); Ok("not outside a room", !e1.Net.CanReset && !e1.Net.ResetMatch()); e1.Net.Join(new Room(room2.Code), true); i1.Net.Dispose(); Wait(() => e1.Net.Friends().Count == 3, 6000);
            // right after coming in: the creator may be here, only not heard of yet
            Net.SettleMs = 3000; g1.Net.Join(new Room(room2.Code)); Ok("not in the first seconds", g1.Net.Looking && !g1.Net.CanReset && !g1.Net.ResetMatch()); Ok("nor when the creator was found", Wait(() => !g1.Net.Looking, 5000) && !g1.Net.CanReset && g1.Net.Friends().Any(q => q.Owner));
            e1.Net.Leave(500); Ok("but when there is none", Wait(() => g1.Net.CanReset, 5000)); Net.SettleMs = 0; e1.Net.Join(new Room(room2.Code), true); Ok("the creator is back", Wait(() => all4.All(q => q.Net.Friends().Count == 3) && !g1.Net.CanReset, 8000));
            // a press that is overtaken by a new match, and news of a match by way of someone else
            Func<string, string> from2 = t => Convert.ToBase64String(room2.Seal(Encoding.UTF8.GetBytes(t))); string cc = "00000000000000cc"; Action<string> toEve = t => e1.Net.FromRelay(room2.Topic, from2(t)); long m2 = Net.NowS() - 100;
            toEve("HERE|" + cc + "|Kim|-|-|" + Net.NowS() + "|4|||" + m2 + ".1.0"); e1.Net.ResetMatch(); toEve("PLAY|" + cc + "|Kim|5|" + Net.NowS() + "||" + m2 + ".1.0"); Ok("pressed before it: not in this match", match(e1, "Kim") == 0 && count(e1, "Kim") == 5);
            lock (started) started.Clear(); e1.Net.Play(); int mine2 = e1.Net.Match; toEve("PLAY|" + cc + "|Kim|7|" + Net.NowS() + "||" + (Net.NowS() + 500) + ".6.0"); Ok("a match we didn't hear of: says so", mine2 == 1 && e1.Net.Match == 0 && match(e1, "Kim") == 1 && started.Contains("Eve  False"));
            Ok("everyone hears of it that way", Wait(() => f1.Net.Match == 0 && match(f1, "Eve") == 0, 8000)); toEve("BYE|" + cc + "|" + Net.NowS());
            // hiding the address in the middle of it: nobody disappears, no extra lines, few messages
            var relay = new FakeRelay(); var room3 = new Room(Room.NewCode());
            var me = new Box("Me", FakeRelay.Url, true, false); var pal = new Box("Pal", FakeRelay.Url, true, false); var third = new Box("Tia", FakeRelay.Url, true, false);
            foreach (var q in new[] { me, pal, third }) { q.Net.StunServers = new string[0]; q.Loud = false; }
            pal.Net.Join(new Room(room3.Code)); third.Net.Join(new Room(room3.Code)); me.Net.Join(room3);
            Ok("three through a relay of our own", Wait(() => me.Sees(2, true) && pal.Sees(2, true) && third.Sees(2, true), 15000) && relay.Settled(me, pal, third));
            me.Net.Play(); Thread.Sleep(450); pal.Net.Play(); Wait(() => me.Count == 1 && pal.Count == 1 && third.Count == 2, 5000); Thread.Sleep(450);
            foreach (var q in new[] { me, pal, third }) q.Said.Clear();
            bool always = true; int lines0 = relay.Lines;
            Func<Box, string, bool, bool> sees = (who, name, direct) => who.Net.Friends().Any(q => q.Name == name && q.Direct == direct);
            for (int i = 0; i < 6; i++)
            {
                bool hide = i % 2 == 0; int m0 = relay.Messages, meC = me.Count, palC = pal.Count, tiaC = third.Count;
                me.Net.SetHidden(hide);
                pal.Net.Play(); // at the very moment of the switch
                var until = DateTime.UtcNow.AddSeconds(10); bool done = false;
                while (DateTime.UtcNow < until && !done)
                {
                    always &= me.Net.Friends().Count == 2 && pal.Net.Friends().Count == 2 && third.Net.Friends().Count == 2;
                    done = sees(me, "Pal", !hide) && sees(me, "Tia", !hide) && sees(pal, "Me", !hide) && sees(third, "Me", !hide) && sees(pal, "Tia", true);
                    Thread.Sleep(10);
                }
                Ok("switch " + i + (hide ? " hidden" : " visible"), done);
                Ok("heard during the switch " + i, Wait(() => me.Count == meC + 1 && third.Count == tiaC + 1, 5000)); Thread.Sleep(450);
                me.Net.Play(); Ok("and after it " + i, Wait(() => pal.Count == palC + 1 && third.Count == tiaC + 2, 5000)); Thread.Sleep(450);
                Ok("messages for it " + i + ": " + (relay.Messages - m0), relay.Messages - m0 <= (hide ? 3 : 5));
            }
            Ok("nobody ever disappeared", always);
            Ok("counts kept", count(pal, "Me") == 7 && count(me, "Pal") == 7);
            Ok("no extra lines: " + relay.Lines, relay.Lines == lines0 && lines0 == 3);
            Ok("no error messages: " + string.Join(" / ", me.Said), me.Said.Count == 0 && pal.Said.Count == 0);
            for (int i = 0; i < 5; i++) { me.Net.Join(room3); Thread.Sleep(300); }
            Ok("joining again leaves none behind", Wait(() => me.Net.Friends().Count == 2 && relay.Lines == 3, 10000));
            Ok("hidden and left", true); me.Net.SetHidden(true); me.Net.Leave(500); me.Net.SetHidden(false); Ok("switch outside a room", me.Net.Room == null && me.Net.Friends().Count == 0);
            foreach (var q in new[] { me, pal, third }) q.Net.Dispose(); relay.Stop();

            // today's relay messages are used up
            relay = new FakeRelay(); var room4 = new Room(Room.NewCode());
            me = new Box("Me", FakeRelay.Url, true, false); pal = new Box("Pal", FakeRelay.Url, true, true); third = new Box("Tia", FakeRelay.Url, true, false); var lou = new Box("Lou", FakeRelay.Url, true, false);
            foreach (var q in new[] { me, pal, third, lou }) { q.Net.StunServers = new string[0]; q.Loud = false; }
            pal.Net.Join(new Room(room4.Code)); third.Net.Join(new Room(room4.Code)); me.Net.Join(room4);
            Ok("limit: ready", Wait(() => sees(me, "Pal", false) && sees(me, "Tia", true) && sees(third, "Me", true) && sees(pal, "Me", false), 15000) && relay.Settled(me, pal, third));
            me.Net.Play(); Ok("limit: before", Wait(() => pal.Count == 1 && third.Count == 1, 3000)); Thread.Sleep(500); foreach (var q in new[] { me, pal, third }) q.Said.Clear();
            relay.Reset = DateTime.UtcNow.AddSeconds(15); relay.Left = 0;
            me.Net.Play(); Ok("limit: noticed", Wait(() => me.Net.RelayBack != null, 4000));
            Ok("limit: back when it says", me.Net.RelayBack != null && Math.Abs((me.Net.RelayBack.Value.ToUniversalTime() - relay.Reset).TotalSeconds - 2) < 2.5);
            for (int i = 0; i < 5; i++) { Thread.Sleep(450); me.Net.Play(); }
            Thread.Sleep(400); Ok("limit: asks only once: " + relay.Refused, relay.Refused == 1);
            Ok("limit: direct friends hear all, others none", Wait(() => third.Count == 7, 5000) && pal.Count == 1);
            Ok("limit: says so once: " + string.Join(" / ", me.Said), me.Said.Count == 1 && me.Said[0].Contains("Back at"));
            lou.Net.Join(new Room(room4.Code)); Ok("limit: newcomer can't be seen yet", Wait(() => lou.Net.RelayBack != null, 5000) && !me.Net.Friends().Any(q => q.Name == "Lou"));
            while (DateTime.UtcNow < relay.Reset) Thread.Sleep(50); relay.Left = 1000;
            Ok("limit: over by itself", Wait(() => me.Net.RelayBack == null && lou.Net.RelayBack == null, 8000));
            Ok("limit: newcomer shows up by itself", Wait(() => me.Net.Friends().Any(q => q.Name == "Lou") && lou.Net.Friends().Count == 3, 6000));
            me.Net.Play(); Ok("limit: relay friends hear again", Wait(() => pal.Count == 2, 3000)); Thread.Sleep(500);
            me.Said.Clear(); int refused = relay.RefusedIn(room4).Length; me.Net.BreakMs = 4000; relay.Short = true;
            me.Net.Play(); Ok("too fast: says so", Wait(() => me.Said.Count == 1 && me.Said[0].StartsWith("Too fast"), 4000) && me.Net.RelayBack == null);
            Thread.Sleep(450); me.Net.Play(); Thread.Sleep(300); var no4 = relay.RefusedIn(room4).Skip(refused).ToArray(); int mine4 = no4.Count(z => z.Split('|')[1] == me.Net.Id); // (an answer of somebody else may still be on its way)
            if (no4.Length > mine4) Console.WriteLine("  also refused: " + string.Join(" / ", no4.Where(z => z.Split('|')[1] != me.Net.Id))); Ok("too fast: waits " + mine4, mine4 == 1);
            me.Net.ResetMatch(); Ok("too fast: some friends have to wait for the new match", me.Net.SomeWait && pal.Net.Friends().First(q => q.Name == "Me").Match > 0); relay.Short = false; Ok("and hear of it later", Wait(() => pal.Net.Friends().First(q => q.Name == "Me").Match == 0 && pal.Net.Match == 0, 20000));
            relay.Short = false; int palN = pal.Count; bool goesOn = false;
            for (int i = 0; i < 24 && !goesOn; i++) { me.Net.Play(); goesOn = Wait(() => pal.Count > palN, 500); }
            Ok("too fast: goes on", goesOn);
            foreach (var q in new[] { me, pal, third, lou }) q.Net.Dispose(); relay.Stop();
            // what the window says fits into it
            // the line at the top is narrowest on the Room page in a room: 470 pixels, with room to spare
            using (var small = Look.Body(9.75f)) foreach (var t in new[] { "Today's relay messages are used up. Back at 18:26.", "Too fast for the relay. It is back in a few seconds.", "Only direct friends heard it. The relay is back at 18:26.", "No update: you have the latest version, v10.10.10.", "Connecting to your friends directly again.", "Hidden. Your presses go through the relay now.", "Couldn't ask GitHub for updates. Try again later.",
                "Couldn't find this PC's address. The relay still works.", "The relay isn't answering. Trying again.", "The relay can't be reached. Trying again.", "The relay takes no more files for now. Try again later.", "The Tab sound is gone. Choose it again in Sounds.", "Your settings couldn't be read. Restart the app.", "Settings couldn't be saved: the file is in use.", "Only you heard that: nobody else is here.", "Only whoever made the room can start a new match.", "Press the key for a new match. Esc stops, Del removes it.", "Ctrl+Shift+Alt+Num 5 starts a new match, also in a game.", "New match. Some friends hear of it when the relay is back.", "Reset. Some friends hear of it when the relay is back.", "Set everyone's match and total to 0? Click once more.", "Only whoever made the room can reset the total.", "All counters started again at 0.", "Still looking for whoever made the room. Try again in a moment.", "Get a new code? Friends have to join again. Click once more.", "New code. Click Copy and send it to your friends.", "The recording was thrown away, because you left the page.", "v10.10.10 is out. Click the button to install it." })
                Ok("fits: " + t, System.Windows.Forms.TextRenderer.MeasureText(t, small).Width <= 440);

            // from an older version, without counts
            Func<string, string> box2 = t => Convert.ToBase64String(room2.Seal(Encoding.UTF8.GetBytes(t)));
            e1.Net.FromRelay(room2.Topic, box2("HERE|00000000000000aa|Old|-|-|" + Net.NowS())); e1.Net.FromRelay(room2.Topic, box2("PLAY|00000000000000aa|Old|7|" + Net.NowS()));
            Ok("older versions count too", count(e1, "Old") == 7);
            foreach (var t in new[] { "-5", "x", "99999999999", "" }) e1.Net.FromRelay(room2.Topic, box2("HERE|00000000000000aa|Old|-|-|" + Net.NowS() + "|" + t));
            Ok("odd counts ignored", count(e1, "Old") == 7);
            foreach (var q in new[] { e1, f1, g1, h1 }) q.Net.Dispose();
            foreach (var q in new[] { a, b, c, d, x }) q.Net.Dispose();

            // sound, silent
            string wav = Path.Combine(Path.GetTempPath(), "partysoundboard test " + System.Diagnostics.Process.GetCurrentProcess().Id + ".wav"); Sound.WriteDefault(wav);
            Ok("comes with a sound", new FileInfo(wav).Length > 40000 && !Sound.IsOldChime(wav));
            if (!args.Contains("nosound"))
            {
            string err = Sound.Play(wav, 0); Ok("plays: " + err, err == null && Sound.Mode() == "playing");
            Sound.SetVolume(2); Ok("louder while playing", Sound.Mode() == "playing" && Sound.Ask("volume") == "20");
            Sound.SetVolume(1); Ok("quieter while playing", Sound.Mode() == "playing" && Sound.Ask("volume") == "10");
            }
            Ok("missing file", Sound.Play("Z:\\nothing.mp3", 0) != null);
            Sound.Close(); File.Delete(wav);

            // the slider: press anywhere, then drag, also past its ends
            using (var sl = new Slider { Width = 220, Height = 32, Value = 50 })
            {
                int changes = 0, released = 0;
                sl.Changed += () => changes++; sl.Released += () => released++;
                Mouse(sl, 0x200, false, 30, 16); Ok("hover changes nothing", sl.Value == 50);
                Mouse(sl, 0x201, true, 60, 4); Ok("press on the line: " + sl.Value, sl.Value == 25);
                bool follows = true;
                for (int i = 60; i <= 210; i++) { Mouse(sl, 0x200, true, i, 16); follows &= sl.Value == (int)Math.Round((i - 10) / 2.0); }
                Ok("follows every pixel", follows && sl.Value == 100);
                Mouse(sl, 0x200, true, 900, -50); Ok("past the right end", sl.Value == 100);
                Mouse(sl, 0x200, true, -300, 90); Ok("past the left end", sl.Value == 0);
                Mouse(sl, 0x200, true, 110, 16); Mouse(sl, 0x202, false, 110, 16); Ok("let go: " + released, sl.Value == 50 && released == 1);
                Mouse(sl, 0x200, false, 20, 16); Ok("doesn't follow any more", sl.Value == 50 && changes > 70);
            }

            // nothing in the window covers anything else
            string data = Path.Combine(Path.GetTempPath(), "partysoundboard test " + System.Diagnostics.Process.GetCurrentProcess().Id); Directory.CreateDirectory(data);
            Environment.SetEnvironmentVariable("PARTYSOUNDBOARD_DATA", data);
            using (var form = new MainForm(new[] { "--screenshot", "none" }))
            {
                form.PerformLayout();
                if (args.Contains("slider")) using (var sl = new Slider { Size = new System.Drawing.Size(274, 32), BackColor = System.Drawing.Color.FromArgb(19, 21, 26), Accent = System.Drawing.Color.FromArgb(53, 208, 186), Line = System.Drawing.Color.FromArgb(62, 69, 82), Value = 45 })
                using (var pic = new System.Drawing.Bitmap(274, 32)) { sl.DrawToBitmap(pic, sl.ClientRectangle); pic.Save("slider.png"); }
                var all = form.Controls.Cast<System.Windows.Forms.Control>().Where(q => !(q is System.Windows.Forms.Panel) && !(q is Bubble)).ToArray();
                foreach (var q in all)
                {
                    Ok("inside: " + q.GetType().Name + " " + q.Text + " " + q.Bounds, form.ClientRectangle.Contains(q.Bounds));
                    foreach (var w in all) if (Array.IndexOf(all, q) < Array.IndexOf(all, w))
                        Ok("overlap: " + q.GetType().Name + " " + q.Text + " " + q.Bounds + " / " + w.GetType().Name + " " + w.Text + " " + w.Bounds, !System.Drawing.Rectangle.Inflate(q.Bounds, 0, -1).IntersectsWith(System.Drawing.Rectangle.Inflate(w.Bounds, 0, -1))); // labels have an empty edge
                }
                // the same inside every page and card, page by page, for what the page shows
                for (int page = 0; page < 3; page++)
                {
                    form.ShowPage(page); form.PerformLayout();
                    int boxes = 0;
                    foreach (var holder in All(form).Where(h => h.Controls.Count > 1 && WillShow(h)))
                    {
                        boxes++;
                        string where = "page " + page + ", " + holder.GetType().Name + " " + (holder is Card ? ((Card)holder).Title : holder.Text);
                        var kids = holder.Controls.Cast<System.Windows.Forms.Control>().Where(kid => SetToShow(kid) && kid.GetType() != typeof(System.Windows.Forms.Panel) && !(kid is System.Windows.Forms.Label && kid.Text == "")).ToArray();
                        foreach (var q in kids)
                        {
                            Ok(where + ", inside: " + q.GetType().Name + " " + q.Text + " " + q.Bounds, holder.ClientRectangle.Contains(q.Bounds));
                            foreach (var w in kids) if (Array.IndexOf(kids, q) < Array.IndexOf(kids, w))
                                Ok(where + ", overlap: " + q.GetType().Name + " " + q.Text + " " + q.Bounds + " / " + w.GetType().Name + " " + w.Text + " " + w.Bounds, !System.Drawing.Rectangle.Inflate(q.Bounds, 0, -1).IntersectsWith(System.Drawing.Rectangle.Inflate(w.Bounds, 0, -1)));
                        }
                    }
                    Ok("page " + page + " has cards to check: " + boxes, boxes >= 2);
                }
                // a recording, without a microphone
                var sw1 = form.SoundsForm; var made = Enumerable.Range(0, Recorder.Rate).Select(i => (short)(9000 * Math.Sin(i / 20.0))).ToArray();
                Ok("silence isn't kept: " + sw1.StatusText, !sw1.Recorded(new short[Recorder.Rate]) && form.Bindings[0].Sound == null && sw1.StatusText.StartsWith("Nothing was heard."));
                Ok("a recording goes into the first free row: " + sw1.StatusText, sw1.Recorded(made) && form.Bindings[0].Sound != null && form.Bindings[0].Sound.Ref.Title == "recording 1" && form.Bindings[1].Sound == null && !sw1.IsCapturing);
            }
            Sound.Close(); Directory.Delete(data, true);

            if (args.Contains("online"))
            {
                var live = Updater.Check(); Console.WriteLine("  on GitHub: " + live.Tag);
                Ok("a real download", live.Ready && Updater.Download(live).Length > 30000);
                var p = new Box("One", "https://ntfy.sh", true, false); var s2 = new Box("Two", "https://ntfy.sh", true, false); var s3 = new Box("Three", "https://ntfy.sh", true, true);
                bool found = false;
                try
                {
                    using (var q = new System.Net.Sockets.UdpClient())
                    {
                        q.Client.ReceiveTimeout = 3000; q.Connect("stun.l.google.com", 19302);
                        var t = Net.RandomBytes(12); q.Send(Stun.Request(t), 20); var any = new IPEndPoint(IPAddress.Any, 0);
                        found = Stun.Parse(q.Receive(ref any), t) != null;
                    }
                }
                catch (Exception ex) { Console.WriteLine("  " + ex.Message); }
                Ok("internet address found", found);
                var rr = new Room(Room.NewCode()); p.Net.Join(rr); Thread.Sleep(500); s2.Net.Join(new Room(rr.Code)); s3.Net.Join(new Room(rr.Code));
                Ok("meet through the real relay", Wait(() => p.Net.Friends().Count == 2 && s2.Net.Friends().Count == 2 && s3.Net.Friends().Count == 2, 20000));
                Ok("then talk directly", Wait(() => p.Net.Friends().Any(f => f.Name == "Two" && f.Direct) && s2.Net.Friends().Any(f => f.Name == "One" && f.Direct), 8000));
                p.Net.Play(); Ok("direct play", Wait(() => s2.Count == 1, 2000));
                var sw = System.Diagnostics.Stopwatch.StartNew(); Ok("relay play", Wait(() => s3.Count == 1, 6000)); Console.WriteLine("  relay took about " + sw.ElapsedMilliseconds + " ms");
                Thread.Sleep(1500); Ok("no doubles", s2.Count == 1 && s3.Count == 1);
                // a sound file, to a direct friend and to one behind the relay
                byte[] tone = Tone(440, 20000); var snd = new SoundRef { Hash = SoundFormat.Hash(tone), Ext = "wav", Size = tone.Length, Title = "tone" };
                p.Net.ReadMine = h => h == snd.Hash ? tone : null; p.Net.SetMine(new[] { snd });
                Ok("a sound is offered", Wait(() => s2.Net.Shared().Count == 1 && s3.Net.Shared().Count == 1, 15000));
                foreach (var q in new[] { s2, s3 })
                {
                    byte[] got = null; q.Net.Arrived += (what, bytes) => got = bytes; var took = System.Diagnostics.Stopwatch.StartNew();
                    q.Net.Want(snd, p.Net.Id); Ok("a file through the real relay", Wait(() => got != null, 40000) && got.SequenceEqual(tone)); Console.WriteLine("  " + tone.Length / 1024 + " KB took " + took.ElapsedMilliseconds + " ms");
                }
                foreach (var q in new[] { p, s2, s3 }) q.Net.Dispose();
            }
            Console.WriteLine(good + " ok, " + bad + " failed");
            return bad;
        }
    }
}
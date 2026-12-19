// TabSound: press Tab and the same sound plays on every friend's PC at once, peer to peer.
// Friends meet in a room through a short code. The PCs then talk to each other directly over UDP;
// a public relay (ntfy.sh) only introduces them, and carries the sound for anyone a router blocks.
// Everything on the relay is encrypted with a key made from the room code.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// Windows' own libraries come from the Windows folder only, never from the folder this program is in.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace TabSound
{
    /// The room: its code, the relay topic its members meet on, and the keys for everything sent.
    public class Room
    {
        const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"; // no 0/O, 1/I/L: easy to read out
        public readonly string Code;
        public readonly string Topic;
        readonly byte[] encKey;
        readonly byte[] macKey;

        public Room(string code)
        {
            Code = Normalize(code);
            if (Code == null) throw new ArgumentException("not a room code");
            using (var kdf = new Rfc2898DeriveBytes(Code.Replace("-", ""), Encoding.UTF8.GetBytes("tabsound room v1"), 100000))
            {
                // the topic is as slow to compute as the keys, so the relay can't guess codes from it
                byte[] k = kdf.GetBytes(80);
                encKey = k.Take(32).ToArray();
                macKey = k.Skip(32).Take(32).ToArray();
                Topic = "tabsound_" + Hex(k.Skip(64).ToArray());
            }
        }

        public static string NewCode()
        {
            var sb = new StringBuilder();
            while (sb.Length < 12)
            {
                byte b = Net.RandomBytes(1)[0];
                if (b < 248) sb.Append(Alphabet[b % Alphabet.Length]); // 248 = 8 x 31: every letter equally likely
            }
            return Normalize(sb.ToString());
        }

        /// "k7q2 m9xd 4ptw" becomes "K7Q2-M9XD-4PTW"; null if it can't be a code.
        public static string Normalize(string s)
        {
            if (s == null) return null;
            var sb = new StringBuilder();
            foreach (char c in s.ToUpperInvariant())
            {
                if (Alphabet.IndexOf(c) >= 0) sb.Append(c);
                else if (char.IsLetterOrDigit(c)) return null;
            }
            if (sb.Length != 12) return null;
            string t = sb.ToString();
            return t.Substring(0, 4) + "-" + t.Substring(4, 4) + "-" + t.Substring(8, 4);
        }

        public byte[] Seal(byte[] plain)
        {
            using (var aes = Aes.Create())
            {
                aes.Key = encKey;
                aes.GenerateIV();
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                byte[] ct;
                using (var e = aes.CreateEncryptor()) ct = e.TransformFinalBlock(plain, 0, plain.Length);
                byte[] body = Concat(aes.IV, ct);
                return Concat(body, Mac(body));
            }
        }

        /// The message, or null if it wasn't sealed with this room's key or was changed on the way.
        public byte[] Open(byte[] box)
        {
            if (box == null || box.Length < 48) return null;
            int n = box.Length - 16;
            byte[] body = new byte[n];
            Buffer.BlockCopy(box, 0, body, 0, n);
            byte[] mac = Mac(body);
            int diff = 0;
            for (int i = 0; i < 16; i++) diff |= mac[i] ^ box[n + i];
            if (diff != 0) return null;
            using (var aes = Aes.Create())
            {
                aes.Key = encKey;
                byte[] iv = new byte[16];
                Buffer.BlockCopy(body, 0, iv, 0, 16);
                aes.IV = iv;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                try { using (var d = aes.CreateDecryptor()) return d.TransformFinalBlock(body, 16, n - 16); }
                catch (CryptographicException) { return null; }
            }
        }

        byte[] Mac(byte[] data)
        {
            using (var h = new HMACSHA256(macKey)) return h.ComputeHash(data).Take(16).ToArray();
        }

        static byte[] Concat(byte[] a, byte[] b)
        {
            var r = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, r, 0, a.Length);
            Buffer.BlockCopy(b, 0, r, a.Length, b.Length);
            return r;
        }

        public static string Hex(byte[] b)
        {
            var sb = new StringBuilder();
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }
    }

    /// Asks a public STUN server which internet address and port this PC's router shows to the world.
    public static class Stun
    {
        static readonly byte[] Cookie = { 0x21, 0x12, 0xA4, 0x42 };

        public static byte[] Request(byte[] tx)
        {
            byte[] r = new byte[20];
            r[1] = 1; // binding request
            Buffer.BlockCopy(Cookie, 0, r, 4, 4);
            Buffer.BlockCopy(tx, 0, r, 8, 12);
            return r;
        }

        public static bool IsResponse(byte[] d)
        {
            return d.Length >= 20 && d[0] == 0x01 && d[1] == 0x01 && d[4] == Cookie[0] && d[5] == Cookie[1] && d[6] == Cookie[2] && d[7] == Cookie[3];
        }

        public static IPEndPoint Parse(byte[] d, byte[] tx)
        {
            if (!IsResponse(d)) return null;
            if (tx != null) for (int i = 0; i < 12; i++) if (d[8 + i] != tx[i]) return null;
            int len = (d[2] << 8) | d[3];
            int at = 20, end = Math.Min(d.Length, 20 + len);
            IPEndPoint plain = null;
            while (at + 4 <= end)
            {
                int type = (d[at] << 8) | d[at + 1], alen = (d[at + 2] << 8) | d[at + 3];
                int v = at + 4;
                if (v + alen > end) break;
                if ((type == 0x0020 || type == 0x0001) && alen >= 8 && d[v + 1] == 0x01)
                {
                    int port = (d[v + 2] << 8) | d[v + 3];
                    byte[] ip = { d[v + 4], d[v + 5], d[v + 6], d[v + 7] };
                    if (type == 0x0020)
                    {
                        port ^= 0x2112;
                        for (int i = 0; i < 4; i++) ip[i] ^= Cookie[i];
                        return new IPEndPoint(new IPAddress(ip), port);
                    }
                    plain = new IPEndPoint(new IPAddress(ip), port);
                }
                at = v + ((alen + 3) & ~3);
            }
            return plain;
        }
    }

    /// In-memory stand-in for the relay, for tests.
    public static class MemoryRelay
    {
        static readonly object gate = new object();
        static readonly List<Net> subs = new List<Net>();
        public static void Subscribe(Net n) { lock (gate) subs.Add(n); }
        public static void Unsubscribe(Net n) { lock (gate) subs.Remove(n); }
        public static void Publish(string topic, string payload)
        {
            Net[] all;
            lock (gate) all = subs.ToArray();
            foreach (var n in all)
            {
                var nn = n;
                ThreadPool.QueueUserWorkItem(_ => nn.FromRelay(topic, payload));
            }
        }
    }

    public class Peer
    {
        public string Id, Name = "Friend";
        public IPEndPoint Pub, Lan, Direct;
        public DateTime LastUdp = DateTime.MinValue, LastRelay = DateTime.MinValue;
        public long LastHiMs = -100000, TheirMs, TheirMsAt;
        public int Rtt = -1, Presses;
        public DateTime LastPlay = DateTime.MinValue, TryingSince = DateTime.UtcNow;
    }

    public class FriendInfo
    {
        public string Name;
        public bool Direct;
        public int Rtt, Presses;
    }

    /// The network side: one UDP socket for direct traffic, the relay for introductions.
    public class Net : IDisposable
    {
        const int MaxFriends = 32, MaxMessage = 1024;
        public string Id { get { return id0; } }
        volatile string id0 = Room.Hex(RandomBytes(8));
        readonly HashSet<string> myIds = new HashSet<string>(); // also from earlier joins
        public string Name = "Friend";
        public bool NoDirect;                         // "hide my address": everything goes through the relay
        public IPAddress Bind = IPAddress.Any;        // tests: this PC only
        public string RelayBase = "https://ntfy.sh";  // "memory" in tests
        public string[] StunServers = { "stun.l.google.com:19302", "stun.cloudflare.com:3478", "stun1.l.google.com:19302" };
        public event Action Changed;
        public event Action<string, bool> Played;      // who, and whether it was this PC
        public event Action<string> Info;

        int session; // goes up with every join and leave, so whatever belongs to an earlier one ends
        bool Now(int mine) { return running && Interlocked.CompareExchange(ref session, 0, 0) == mine; }

        // the relay said "too many messages": nothing is sent to it until then
        DateTime pausedUntil = DateTime.MinValue;
        bool pausedForDay, missedPresence;
        public int BreakMs = 10000;

        /// When the relay takes messages again, if today's are used up; otherwise null.
        public DateTime? RelayBack
        {
            get { lock (gate) return pausedForDay && DateTime.UtcNow < pausedUntil ? (DateTime?)pausedUntil.ToLocalTime() : null; }
        }

        volatile Room room;
        public Room Room { get { return room; } }
        public IPEndPoint Public { get; private set; }
        public IPEndPoint Lan { get; private set; }
        /// How often this PC pressed it since TabSound was opened. Sent along, so everyone sees the same number.
        public int Presses { get { return seq; } }
        public int Port { get { return Lan == null ? 0 : Lan.Port; } }

        readonly object gate = new object();
        readonly Dictionary<string, Peer> peers = new Dictionary<string, Peer>();
        // what was played already, kept even after a friend has left: a copied message never plays again
        readonly HashSet<string> seen = new HashSet<string>();
        readonly Queue<string> seenOrder = new Queue<string>();
        DateTime lastHeard = DateTime.MinValue;
        UdpClient udp;
        volatile bool running;
        System.Threading.Timer timer;
        int seq;
        byte[] stunTx;
        readonly ManualResetEvent stunDone = new ManualResetEvent(false);
        readonly ManualResetEvent subReady = new ManualResetEvent(false);
        volatile HttpWebRequest subReq;
        DateTime lastPresence = DateTime.MinValue, lastStun = DateTime.MinValue;
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        // .NET allows two connections per server by default: listening takes one for good
        static Net() { ServicePointManager.DefaultConnectionLimit = 20; }

        public static long NowS() { return (long)(DateTime.UtcNow - Epoch).TotalSeconds; }
        static long NowMs() { return Clock.ElapsedMilliseconds + 1; }

        public static byte[] RandomBytes(int n)
        {
            var b = new byte[n];
            using (var r = new RNGCryptoServiceProvider()) r.GetBytes(b);
            return b;
        }

        public void Start()
        {
            if (running) return;
            udp = new UdpClient(new IPEndPoint(Bind, 0));
            // a "port unreachable" from a friend who just left must not break the socket
            try { udp.Client.IOControl(-1744830452, new byte[] { 0, 0, 0, 0 }, null); } catch { }
            Lan = new IPEndPoint(Bind.Equals(IPAddress.Any) ? LocalAddress() : Bind, ((IPEndPoint)udp.Client.LocalEndPoint).Port);
            running = true;
            var rx = new Thread(ReceiveLoop);
            rx.IsBackground = true;
            rx.Name = "udp";
            rx.Start();
            timer = new System.Threading.Timer(_ => Tick(), null, 500, 500);
        }

        public bool DiscoverPublic(int waitMs)
        {
            stunDone.Reset();
            stunTx = RandomBytes(12);
            byte[] req = Stun.Request(stunTx);
            foreach (string s in StunServers)
            {
                try
                {
                    var ep = Resolve(s);
                    if (ep != null) udp.Send(req, req.Length, ep);
                }
                catch { }
            }
            bool ok = stunDone.WaitOne(waitMs);
            lastStun = DateTime.UtcNow;
            return ok;
        }

        public void Join(Room r)
        {
            Leave(0);
            id0 = Room.Hex(RandomBytes(8)); // a late goodbye from before can't remove us now
            lock (gate) myIds.Add(id0);
            room = r;
            int mine = Interlocked.Increment(ref session);
            subReady.Reset();
            if (RelayBase == "memory") { MemoryRelay.Subscribe(this); subReady.Set(); }
            else
            {
                var t = new Thread(() => SubscribeLoop(r, mine));
                t.IsBackground = true;
                t.Name = "relay";
                t.Start();
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (!NoDirect && RelayBase != "memory" && (Public == null || (DateTime.UtcNow - lastStun).TotalMinutes > 10))
                {
                    if (!DiscoverPublic(2500)) Say("Couldn't find this PC's internet address: friends elsewhere may only hear you through the relay.");
                }
                if (!subReady.WaitOne(8000) && Now(mine)) Say("The relay isn't answering. Friends on this network can still connect.");
                if (Now(mine)) Announce("HERE");
            });
            Fire(Changed);
        }

        /// "Hide my address", also while in a room: we stay in it, only the way we are connected changes.
        public void SetHidden(bool hide)
        {
            if (NoDirect == hide) return;
            NoDirect = hide;
            if (room == null) return;
            int mine = Interlocked.CompareExchange(ref session, 0, 0);
            lock (gate) foreach (var p in peers.Values) { p.Direct = null; p.Rtt = -1; p.TryingSince = DateTime.UtcNow; }
            Fire(Changed);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (!hide && RelayBase != "memory" && (Public == null || (DateTime.UtcNow - lastStun).TotalMinutes > 10)) DiscoverPublic(2500);
                // hidden: one message, without our address. Visible again: ask for theirs, too.
                if (Now(mine) && NoDirect == hide) Announce(hide ? "ALSO" : "HERE");
            });
        }

        /// Leaves the room. `waitMs` > 0 waits that long for the goodbye to be sent.
        public void Leave(int waitMs)
        {
            var r = room;
            if (r == null) return;
            room = null;
            Interlocked.Increment(ref session);
            Publish("BYE|" + Id + "|" + NowS(), r, waitMs);
            if (RelayBase == "memory") MemoryRelay.Unsubscribe(this);
            var q = subReq;
            if (q != null) { try { q.Abort(); } catch { } }
            lock (gate) peers.Clear();
            Fire(Changed);
        }

        public void Dispose()
        {
            Leave(1500);
            running = false;
            if (timer != null) timer.Dispose();
            if (udp != null) udp.Close();
        }

        /// Plays here at once, and on every friend's PC.
        public void Play()
        {
            var h = Played;
            if (h != null) h(Name, true);
            var r = room;
            if (r == null) return;
            int s = Interlocked.Increment(ref seq);
            string msg = "PLAY|" + Id + "|" + Clean(Name) + "|" + s + "|" + NowS();
            bool relay = false;
            foreach (var peer in Snapshot())
            {
                IPEndPoint ep = null;
                bool alive;
                lock (gate) { ep = peer.Direct; alive = ep != null && Alive(peer); }
                if (alive && !NoDirect) { Send(msg, ep, r); Send(msg, ep, r); } // twice: a lost packet costs nothing
                else relay = true;
            }
            if (relay) Publish(msg, r, 0);
        }

        public List<FriendInfo> Friends()
        {
            var list = new List<FriendInfo>();
            lock (gate)
            {
                foreach (var p in peers.Values)
                    list.Add(new FriendInfo { Name = p.Name, Direct = p.Direct != null && Alive(p) && !NoDirect, Rtt = p.Rtt, Presses = p.Presses });
            }
            return list.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        Peer[] Snapshot() { lock (gate) return peers.Values.ToArray(); }

        static bool Alive(Peer p) { return (DateTime.UtcNow - p.LastUdp).TotalSeconds < 20; }

        void Tick()
        {
            try
            {
                var r = room;
                bool over = false, again = false;
                lock (gate)
                {
                    if (pausedUntil != DateTime.MinValue && DateTime.UtcNow >= pausedUntil)
                    {
                        over = true;
                        again = missedPresence;
                        pausedUntil = DateTime.MinValue;
                        pausedForDay = missedPresence = false;
                    }
                }
                if (over) Fire(Changed);
                if (r == null || !running) return;
                if (again) Announce("HERE"); // nobody heard that we came in
                bool anyRelay = false, changed = false;
                foreach (var peer in Snapshot())
                {
                    bool alive;
                    lock (gate)
                    {
                        alive = peer.Direct != null && Alive(peer);
                        if (peer.Direct != null && !alive) { peer.Direct = null; peer.TryingSince = DateTime.UtcNow; changed = true; }
                    }
                    if (alive && !NoDirect)
                    {
                        if (NowMs() - peer.LastHiMs > 4000) SendHi(peer, peer.Direct, r); // keeps the router's door open
                        continue;
                    }
                    anyRelay = true;
                    // (after a minute only now and then)
                    if (!NoDirect && NowMs() - peer.LastHiMs > ((DateTime.UtcNow - peer.TryingSince).TotalSeconds < 60 ? 450 : 20000))
                    {
                        // both sides knock at the same time: that opens the way through most routers
                        if (peer.Pub != null) SendHi(peer, peer.Pub, r);
                        if (peer.Lan != null && !peer.Lan.Equals(peer.Pub)) SendHi(peer, peer.Lan, r);
                    }
                    if ((DateTime.UtcNow - peer.LastUdp).TotalSeconds > 60 && (DateTime.UtcNow - peer.LastRelay).TotalMinutes > 11)
                    {
                        lock (gate) peers.Remove(peer.Id);
                        changed = true;
                    }
                }
                // friends who only hear us through the relay must know we're still here
                if (anyRelay && (DateTime.UtcNow - lastPresence).TotalMinutes > 9) Announce("ALSO");
                if (changed) Fire(Changed);
            }
            catch (Exception ex) { Say("Error: " + ex.Message); }
        }

        void ReceiveLoop()
        {
            while (running)
            {
                byte[] d;
                var from = new IPEndPoint(IPAddress.Any, 0);
                try { d = udp.Receive(ref from); }
                catch (ObjectDisposedException) { return; }
                catch (Exception) { if (!running) return; continue; }
                try { OnDatagram(d, from); }
                catch (Exception ex) { Say("Error: " + ex.Message); }
            }
        }

        void OnDatagram(byte[] d, IPEndPoint from)
        {
            if (Stun.IsResponse(d))
            {
                var ep = Stun.Parse(d, stunTx);
                if (ep != null) { Public = ep; stunDone.Set(); }
                return;
            }
            var r = room;
            if (r == null || d.Length < 4 || d.Length > MaxMessage || d[0] != 'T' || d[1] != 'S' || d[2] != '1') return;
            byte[] box = new byte[d.Length - 3];
            Buffer.BlockCopy(d, 3, box, 0, box.Length);
            byte[] plain = r.Open(box);
            if (plain != null) Handle(Encoding.UTF8.GetString(plain), from);
        }

        public void FromRelay(string topic, string payload)
        {
            var r = room;
            if (r == null || topic != r.Topic || payload == null || payload.Length > 2 * MaxMessage) return;
            byte[] box;
            try { box = Convert.FromBase64String(payload.Trim()); }
            catch { return; }
            byte[] plain = r.Open(box);
            if (plain != null) Handle(Encoding.UTF8.GetString(plain), null);
        }

        void Handle(string text, IPEndPoint from)
        {
            string[] p = text.Split('|');
            if (p.Length < 3 || p[1].Length != 16) return;
            string kind = p[0], id = p[1];
            lock (gate) if (myIds.Contains(id)) return;
            long now = NowS();
            var r = room;
            if (r == null) return;
            // hidden: a friend who doesn't know yet may still play directly for a moment, but gets no answer
            if (from != null && NoDirect && kind != "PLAY") return;
            if (kind == "HERE" || kind == "ALSO")
            {
                if (p.Length < 6 || !Fresh(p[5], now)) return;
                var peer = Get(id);
                if (peer == null) return;
                lock (gate)
                {
                    peer.Name = Clean(p[2]);
                    var pub = Allowed(ParseEp(p[3]));
                    var lan = Allowed(ParseEp(p[4]));
                    if (pub == null && lan == null) { peer.Direct = null; peer.Rtt = -1; } // hides its address
                    else if (!Equals(pub, peer.Pub) || !Equals(lan, peer.Lan)) peer.TryingSince = DateTime.UtcNow;
                    peer.Pub = pub;
                    peer.Lan = lan;
                    if (p.Length > 6) Count(peer, p[6]); // (older versions don't send it)
                    peer.LastRelay = DateTime.UtcNow;
                }
                if (kind == "HERE") Announce("ALSO"); // a newcomer: tell them about us
                Fire(Changed);
            }
            else if (kind == "BYE")
            {
                if (!Fresh(p[2], now)) return;
                lock (gate) peers.Remove(id);
                Fire(Changed);
            }
            else if (kind == "HI")
            {
                if (p.Length < 5 || from == null) return;
                var peer = Get(id);
                if (peer == null) return;
                long theirs, echo;
                long.TryParse(p[3], out theirs);
                long.TryParse(p[4], out echo);
                bool was, reply;
                lock (gate)
                {
                    if (theirs < peer.TheirMs) return; // an old one, sent again by someone
                    was = peer.Direct != null && Alive(peer);
                    peer.Name = Clean(p[2]);
                    peer.Direct = from;
                    peer.LastUdp = DateTime.UtcNow;
                    peer.TheirMs = theirs;
                    peer.TheirMsAt = NowMs();
                    if (p.Length > 5) Count(peer, p[5]);
                    if (echo > 0 && NowMs() >= echo) peer.Rtt = (int)(NowMs() - echo);
                    if (peer.Pub == null) peer.Pub = from;
                    reply = NowMs() - peer.LastHiMs > 900;
                }
                if (reply) SendHi(peer, from, r);
                if (!was) Fire(Changed);
            }
            else if (kind == "PLAY")
            {
                if (p.Length < 5 || !Fresh(p[4], now)) return;
                int s;
                if (!int.TryParse(p[3], out s)) return;
                var peer = Get(id);
                if (peer == null) return;
                bool isNew;
                lock (gate)
                {
                    peer.Name = Clean(p[2]);
                    Count(peer, p[3]);
                    if (from == null) peer.LastRelay = DateTime.UtcNow;
                    string key = id + "|" + s;
                    isNew = seen.Add(key);
                    if (isNew)
                    {
                        seenOrder.Enqueue(key);
                        if (seenOrder.Count > 5000) seen.Remove(seenOrder.Dequeue());
                        // nobody can flood us, not even under many names
                        var t = DateTime.UtcNow;
                        if ((t - peer.LastPlay).TotalMilliseconds < 400 || (t - lastHeard).TotalMilliseconds < 150) isNew = false;
                        else peer.LastPlay = lastHeard = t;
                    }
                }
                if (isNew)
                {
                    var h = Played;
                    if (h != null) h(peer.Name, false);
                }
            }
        }

        static void Count(Peer peer, string presses)
        {
            int n;
            if (int.TryParse(presses, out n) && n > peer.Presses) peer.Presses = Math.Min(n, 999999);
        }

        Peer Get(string id)
        {
            lock (gate)
            {
                Peer p;
                if (!peers.TryGetValue(id, out p)) { if (peers.Count >= MaxFriends) return null; p = new Peer { Id = id }; peers[id] = p; }
                return p;
            }
        }

        void Announce(string kind)
        {
            lastPresence = DateTime.UtcNow;
            Publish(kind + "|" + Id + "|" + Clean(Name) + "|" + (NoDirect ? "-|-" : Ep(Public) + "|" + Ep(Lan)) + "|" + NowS() + "|" + seq, room, 0);
        }

        void SendHi(Peer peer, IPEndPoint ep, Room r)
        {
            long echo;
            // their clock when they sent, plus how long it has been waiting here
            lock (gate) { echo = peer.TheirMs == 0 ? 0 : peer.TheirMs + NowMs() - peer.TheirMsAt; peer.LastHiMs = NowMs(); }
            Send("HI|" + Id + "|" + Clean(Name) + "|" + NowMs() + "|" + echo + "|" + seq, ep, r);
        }

        void Send(string text, IPEndPoint ep, Room r)
        {
            if (ep == null || r == null || !running) return;
            byte[] box = r.Seal(Encoding.UTF8.GetBytes(text));
            byte[] pkt = new byte[box.Length + 3];
            pkt[0] = (byte)'T'; pkt[1] = (byte)'S'; pkt[2] = (byte)'1';
            Buffer.BlockCopy(box, 0, pkt, 3, box.Length);
            try { udp.Send(pkt, pkt.Length, ep); } catch { }
        }

        void Publish(string text, Room r, int waitMs)
        {
            if (r == null) return;
            string payload = Convert.ToBase64String(r.Seal(Encoding.UTF8.GetBytes(text)));
            if (RelayBase == "memory") { MemoryRelay.Publish(r.Topic, payload); return; }
            bool presence = text.StartsWith("HERE|") || text.StartsWith("ALSO|");
            lock (gate)
            {
                if (DateTime.UtcNow < pausedUntil) { missedPresence |= presence; return; }
            }
            string url = RelayBase + "/" + r.Topic;
            var done = new ManualResetEvent(false);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "POST";
                    req.AllowAutoRedirect = false;
                    req.UserAgent = "TabSound";
                    req.Timeout = 8000;
                    byte[] body = Encoding.UTF8.GetBytes(payload);
                    req.ContentLength = body.Length;
                    using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                    using (req.GetResponse()) { }
                }
                catch (WebException ex)
                {
                    var a = ex.Response as HttpWebResponse;
                    bool tooMany = a != null && (int)a.StatusCode == 429;
                    if (a != null) a.Close();
                    if (tooMany) Pause(presence); else Say("Relay: " + ex.Message);
                }
                catch (Exception ex) { Say("Relay: " + ex.Message); }
                finally { done.Set(); }
            });
            if (waitMs > 0) done.WaitOne(waitMs);
        }

        /// Too many messages. Asks the relay whether that was it for today, or just too fast, and waits that long.
        void Pause(bool presence)
        {
            lock (gate)
            {
                missedPresence |= presence;
                if (DateTime.UtcNow < pausedUntil) return;
                pausedUntil = DateTime.UtcNow.AddMilliseconds(BreakMs);
                pausedForDay = false;
            }
            long left = -1, wait = 0;
            try
            {
                var q = (HttpWebRequest)WebRequest.Create(RelayBase + "/v1/account");
                q.UserAgent = "TabSound";
                q.AllowAutoRedirect = false;
                q.Timeout = 8000;
                using (var a = q.GetResponse())
                using (var rd = new StreamReader(a.GetResponseStream(), Encoding.UTF8))
                {
                    var stats = (Dictionary<string, object>)Json.Deserialize<Dictionary<string, object>>(rd.ReadToEnd())["stats"];
                    left = Convert.ToInt64(stats["messages_remaining"]);
                    DateTime theirs; // by the relay's own clock: this PC's may be wrong
                    if (!DateTime.TryParse(a.Headers["Date"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out theirs)) theirs = DateTime.UtcNow;
                    wait = Convert.ToInt64(stats["reset_at"]) - (long)(theirs - Epoch).TotalSeconds;
                }
            }
            catch { }
            if (left == 0 && wait > 0)
            {
                lock (gate)
                {
                    pausedUntil = DateTime.UtcNow.AddSeconds(Math.Min(wait, 25 * 3600) + 2);
                    pausedForDay = true;
                }
                var back = RelayBack;
                if (back != null) Say("Today's relay messages are used up. Back at " + back.Value.ToString("HH:mm") + ".");
            }
            else Say("Too fast for the relay. It is back in a few seconds.");
            Fire(Changed);
        }

        void SubscribeLoop(Room r, int mine)
        {
            string since = null;
            int fails = 0;
            while (Now(mine))
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(RelayBase + "/" + r.Topic + "/json" + (since != null ? "?since=" + since : ""));
                    req.UserAgent = "TabSound";
                    req.AllowAutoRedirect = false;
                    req.Timeout = 15000;
                    req.ReadWriteTimeout = 120000; // the relay sends a keepalive about every 45 s
                    subReq = req;
                    using (var resp = req.GetResponse())
                    using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        fails = 0;
                        subReady.Set();
                        if (since == null) since = NowS().ToString();
                        string line;
                        while (Now(mine) && (line = rd.ReadLine()) != null && Now(mine))
                        {
                            Dictionary<string, object> m;
                            try { m = Json.Deserialize<Dictionary<string, object>>(line); }
                            catch { continue; }
                            object ev, msg, id;
                            if (m == null || !m.TryGetValue("event", out ev) || (ev as string) != "message") continue;
                            if (m.TryGetValue("id", out id) && id is string) since = (string)id; // after a reconnect, nothing is missed
                            if (m.TryGetValue("message", out msg)) FromRelay(r.Topic, msg as string);
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!Now(mine)) return;
                    fails++;
                    if (fails == 1 || fails % 10 == 0) Say("Relay: " + ex.Message);
                    Thread.Sleep(Math.Min(30000, 2000 * fails));
                }
            }
        }

        void Say(string s) { var h = Info; if (h != null) h(s); }
        static void Fire(Action a) { if (a != null) a(); }

        public static bool Fresh(string t, long now)
        {
            long v;
            return long.TryParse(t, out v) && Math.Abs(now - v) <= 300; // PCs' clocks may differ a little
        }

        public static string Clean(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name ?? "") if (!char.IsControl(c) && c != '|') sb.Append(c);
            string s = sb.ToString().Trim();
            if (s.Length > 24) s = s.Substring(0, 24);
            return s.Length == 0 ? "Friend" : s;
        }

        /// Only addresses a friend's PC can really have: the app must not send anything elsewhere.
        IPEndPoint Allowed(IPEndPoint e)
        {
            if (e == null || e.AddressFamily != AddressFamily.InterNetwork || e.Port < 1024) return null;
            byte[] b = e.Address.GetAddressBytes();
            if (b[0] == 0 || b[0] >= 224 || (b[0] == 169 && b[1] == 254)) return null;
            if (b[0] == 127 && Bind.Equals(IPAddress.Any)) return null;
            return e;
        }

        static string Ep(IPEndPoint e) { return e == null ? "-" : e.Address + ":" + e.Port; }

        public static IPEndPoint ParseEp(string s)
        {
            if (string.IsNullOrEmpty(s) || s == "-") return null;
            int c = s.LastIndexOf(':');
            IPAddress a;
            int port;
            if (c <= 0 || !IPAddress.TryParse(s.Substring(0, c), out a) || !int.TryParse(s.Substring(c + 1), out port) || port <= 0 || port > 65535) return null;
            return new IPEndPoint(a, port);
        }

        static IPEndPoint Resolve(string hostPort)
        {
            int c = hostPort.LastIndexOf(':');
            var a = Dns.GetHostAddresses(hostPort.Substring(0, c)).FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork);
            return a == null ? null : new IPEndPoint(a, int.Parse(hostPort.Substring(c + 1)));
        }

        static IPAddress LocalAddress()
        {
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect("8.8.8.8", 65530); // picks the network card that reaches the internet; nothing is sent
                    return ((IPEndPoint)s.LocalEndPoint).Address;
                }
            }
            catch { return IPAddress.Loopback; }
        }
    }

    /// Decides when a key press plays the sound.
    public class Trigger
    {
        bool down;
        DateTime last = DateTime.MinValue;
        public double Cooldown = 0.8;
        readonly Dictionary<int, DateTime> held = new Dictionary<int, DateTime>();
        public static readonly int[] Modifiers = { 0x10, 0x11, 0x12, 0x5B, 0x5C }; // Shift, Ctrl, Alt, Windows keys

        /// True when this press should play. `modifier`: Shift, Ctrl, Alt or Windows key is down now.
        public bool Key(int vk, bool up, bool modifier, DateTime now)
        {
            if (Array.IndexOf(Modifiers, vk) >= 0)
            {
                if (up) held.Remove(vk); else held[vk] = now;
                return false;
            }
            if (vk != 0x09) return false; // Tab
            if (up) { down = false; return false; }
            if (down) return false;       // held down: Windows repeats it
            down = true;
            // Alt+Tab, Shift+Tab (Steam overlay), Ctrl+Tab. Key presses arrive in order, so this is right even
            // if we are late and the key was let go since. (After 3 s a missed "let go" is forgotten.)
            if (modifier || held.Values.Any(t => (now - t).TotalSeconds < 3)) return false;
            if ((now - last).TotalSeconds < Cooldown) return false;
            last = now;
            return true;
        }
    }

    /// Keyboard through Raw Input: sees Tab while a game has the focus, without taking it from the game.
    public static class RawKeys
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RAWINPUTDEVICE { public ushort UsagePage; public ushort Usage; public uint Flags; public IntPtr Target; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
        [DllImport("user32.dll")]
        static extern uint GetRawInputData(IntPtr h, uint command, byte[] data, ref uint size, uint headerSize);
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vk);

        public static readonly int Header = IntPtr.Size == 8 ? 24 : 16;

        public static bool Register(IntPtr hwnd)
        {
            var d = new[] { new RAWINPUTDEVICE { UsagePage = 1, Usage = 6, Flags = 0x00000100 /* even in the background */, Target = hwnd } };
            return RegisterRawInputDevices(d, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
        }

        public static bool Read(IntPtr lParam, out int vk, out bool up)
        {
            vk = 0; up = false;
            uint size = 0, hs = (uint)Header;
            GetRawInputData(lParam, 0x10000003, null, ref size, hs);
            if (size == 0 || size > 4096) return false;
            var buf = new byte[size];
            if (GetRawInputData(lParam, 0x10000003, buf, ref size, hs) != size) return false;
            return Parse(buf, out vk, out up);
        }

        public static bool Parse(byte[] buf, out int vk, out bool up)
        {
            vk = 0; up = false;
            if (buf.Length < Header + 16 || BitConverter.ToUInt32(buf, 0) != 1) return false; // 1 = keyboard
            ushort flags = BitConverter.ToUInt16(buf, Header + 2);
            vk = BitConverter.ToUInt16(buf, Header + 6);
            up = (flags & 1) != 0;
            return true;
        }

        public static bool ModifierHeld()
        {
            foreach (int k in Trigger.Modifiers)
                if ((GetAsyncKeyState(k) & 0x8000) != 0) return true;
            return false;
        }
    }

    /// Plays mp3, wav and the like through Windows' own player (MCI). Call it from the window's thread.
    public static class Sound
    {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern int mciSendStringW(string command, StringBuilder ret, int retLen, IntPtr callback);
        static string openPath;

        static int Mci(string cmd) { return mciSendStringW(cmd, null, 0, IntPtr.Zero); }

        /// Null if it plays, otherwise why not.
        public static string Play(string path, int volume)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "The sound file is missing. Pick one under Sound.";
            if (openPath != path)
            {
                Mci("close tabsound");
                openPath = null;
                int e = Mci("open \"" + path + "\" type mpegvideo alias tabsound");
                if (e != 0) return "Windows can't play this file (error " + e + "). Try an mp3 or wav.";
                openPath = path;
            }
            SetVolume(volume);
            int r = Mci("play tabsound from 0");
            return r == 0 ? null : "Windows can't play this file (error " + r + ").";
        }

        /// 0 to 100; also changes a sound that is playing right now.
        public static void SetVolume(int volume)
        {
            if (openPath != null) Mci("setaudio tabsound volume to " + Math.Max(0, Math.Min(100, volume)) * 10);
        }

        public static string Mode() { return Ask("mode"); }

        public static string Ask(string what)
        {
            var sb = new StringBuilder(64);
            mciSendStringW("status tabsound " + what, sb, 64, IntPtr.Zero);
            return sb.ToString();
        }

        public static void Close() { Mci("close tabsound"); openPath = null; }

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

        /// The sound that comes with TabSound, so it works before anyone picks one.
        public static void WriteDefault(string path)
        {
            using (var s = typeof(Sound).Assembly.GetManifestResourceStream("sound.wav"))
            using (var f = File.Create(path)) s.CopyTo(f);
        }
    }

    public class Settings
    {
        public string Name = "", Sound = "", LastCode = "";
        public int Volume = 70;
        public bool TabOn = true, Hide, Tray, TrayTold;
        string path;

        public static string Folder()
        {
            string env = Environment.GetEnvironmentVariable("TABSOUND_DATA");
            return string.IsNullOrEmpty(env) ? AppDomain.CurrentDomain.BaseDirectory : env;
        }

        public static Settings Load()
        {
            var s = new Settings();
            s.path = Path.Combine(Folder(), "TabSound.ini");
            if (!File.Exists(s.path))
            {
                string other = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TabSound", "TabSound.ini");
                if (File.Exists(other)) s.path = other;
            }
            try
            {
                foreach (string line in File.ReadAllLines(s.path))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    if (k == "name") s.Name = v;
                    else if (k == "sound") s.Sound = v;
                    else if (k == "room") s.LastCode = Unprotect(v);
                    else if (k == "hide") s.Hide = v == "on";
                    else if (k == "volume") int.TryParse(v, out s.Volume);
                    else if (k == "tray") { s.Tray = v != "off"; s.TrayTold = v == "told"; }
                    else if (k == "tab") s.TabOn = v != "off";
                }
            }
            catch { }
            return s;
        }

        // the room code is readable only for this Windows account, so a shared folder doesn't give it away
        static string Protect(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }

        static string Unprotect(string s)
        {
            try { return s == "" ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }

        public void Save()
        {
            string text = "name=" + Name + "\r\nsound=" + Sound + "\r\nroom=" + Protect(LastCode) + "\r\nhide=" + (Hide ? "on" : "off") + "\r\nvolume=" + Volume + "\r\ntray=" + (!Tray ? "off" : TrayTold ? "told" : "on") + "\r\ntab=" + (TabOn ? "on" : "off") + "\r\n";
            try { File.WriteAllText(path, text); }
            catch
            {
                // the folder can't be written to (e.g. Program Files): keep settings with the user instead
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TabSound");
                    Directory.CreateDirectory(dir);
                    path = Path.Combine(dir, "TabSound.ini");
                    File.WriteAllText(path, text);
                }
                catch { }
            }
        }
    }

    /// A slider from 0 to 100 that jumps to wherever it is pressed and follows the mouse from there.
    public class Slider : Control
    {
        const int Pad = 10; // room for the knob at both ends
        int value;
        bool drag, over;
        public Color Accent = Color.White, Line = Color.Gray;
        public event Action Changed;   // while it moves
        public event Action Released;  // when it is let go

        public Slider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
        }

        public int Value
        {
            get { return value; }
            set
            {
                int v = Math.Max(0, Math.Min(100, value));
                if (v == this.value) return;
                this.value = v;
                Invalidate();
                if (Changed != null) Changed();
            }
        }

        void MoveTo(int x) { Value = (int)Math.Round((x - Pad) * 100.0 / Math.Max(1, Width - 2 * Pad)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            drag = true; // Windows keeps sending us the mouse until the button is up, also outside the line
            MoveTo(e.X);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag) MoveTo(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) LetGo();
        }

        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) LetGo(); }

        void LetGo()
        {
            if (!drag) return;
            drag = false;
            Invalidate();
            if (Released != null) Released();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Value += Math.Sign(e.Delta) * 5; }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) Value -= 2;
            if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) Value += 2;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float y = Height / 2f, x = Pad + (Width - 2 * Pad) * value / 100f, r = drag ? 9 : over ? 8 : 7;
            using (var a = new Pen(Line, 6))
            using (var b = new Pen(Accent, 6))
            using (var k = new SolidBrush(Color.White))
            {
                a.StartCap = a.EndCap = b.StartCap = b.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                g.DrawLine(a, Pad, y, Width - Pad, y);
                if (value > 0) g.DrawLine(b, Pad, y, x, y);
                g.FillEllipse(k, x - r, y - r, 2 * r, 2 * r);
            }
        }
    }

    public class MainForm : Form
    {
        readonly Net net = new Net();
        readonly Settings cfg;
        readonly Trigger trigger = new Trigger();
        readonly string screenshot;
        TextBox txtName, txtCode;
        Label lblCode, lblSound, lblStatus, lblVol;
        ListBox lstFriends;
        Slider trkVol;
        CheckBox chkTab, chkHide, chkTray;
        NotifyIcon tray;
        MenuItem trayTab;
        bool quitting, updating;
        Button btnUpdate;
        Release latest;
        DateTime lastCheck = DateTime.MinValue, answerUntil = DateTime.MinValue;
        readonly bool local;
        readonly Font txtSmall = new Font("Segoe UI", 9f);
        Panel pnlOut, pnlIn;
        System.Windows.Forms.Timer uiTimer;
        DateTime statusAt = DateTime.MinValue;

        static readonly Color Bg = Color.FromArgb(19, 21, 26), Box = Color.FromArgb(31, 35, 43), Fg = Color.FromArgb(232, 235, 240),
            Dim = Color.FromArgb(138, 147, 160), Acc = Color.FromArgb(53, 208, 186), Bad = Color.FromArgb(255, 120, 110);

        public MainForm(string[] args)
        {
            cfg = Settings.Load();
            local = args.Contains("--local");
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--screenshot") screenshot = args[i + 1];
            Text = "TabSound";
            ClientSize = new Size(420, 654);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Bg;
            ForeColor = Fg;
            Font = new Font("Segoe UI", 10f);
            Icon = AppIcon(SystemInformation.IconSize);

            if (string.IsNullOrEmpty(cfg.Sound) || !File.Exists(cfg.Sound))
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                string found = new[] { "sound.mp3", "sound.wav", "sound.m4a" }.Select(n => Path.Combine(dir, n)).FirstOrDefault(File.Exists);
                if (found == null)
                {
                    found = Path.Combine(Settings.Folder(), "sound.wav");
                    try { Sound.WriteDefault(found); } catch { found = ""; }
                }
                cfg.Sound = found;
            }
            else if (Sound.IsOldChime(cfg.Sound)) { try { Sound.WriteDefault(cfg.Sound); } catch { } }
            Build();

            net.Name = Net.Clean(cfg.Name);
            net.Changed += () => Ui(RefreshFriends);
            net.Played += (who, me) => Ui(() => OnPlayed(who, me));
            net.Info += s => Ui(() => Status(s, true));
            net.NoDirect = cfg.Hide;
            if (screenshot != null || local) { net.Bind = IPAddress.Loopback; net.RelayBase = "memory"; } // stays on this PC
            net.Start();
            string code = Room.Normalize(cfg.LastCode);
            if (code != null) JoinRoom(new Room(code)); else ShowRoom();
            uiTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            uiTimer.Tick += (s, e) => { RefreshFriends(); if ((DateTime.Now - statusAt).TotalSeconds > 6) lblStatus.Text = ""; };
            uiTimer.Tick += (s, e) => { if (answerUntil != DateTime.MinValue && DateTime.UtcNow > answerUntil && !updating) ShowUpdate(); };
            uiTimer.Tick += (s, e) => { if (!local && screenshot == null && (DateTime.UtcNow - lastCheck).TotalHours > 12) CheckUpdate(false); };
            uiTimer.Start();
            if (args.Contains("--after")) Status("Updated to " + Updater.Current + ".", false);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageW(IntPtr h, int msg, IntPtr w, string l);

        Label Text1(string t, int x, int y, float size, Color c, bool bold)
        {
            var l = new Label { Text = t, Location = new Point(x, y), AutoSize = true, ForeColor = c, BackColor = Color.Transparent,
                Font = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size) };
            return l;
        }

        Button Btn(string t, int x, int y, int w, bool strong)
        {
            var b = new Button { Text = t, Location = new Point(x, y), Size = new Size(w, 34), FlatStyle = FlatStyle.Flat,
                BackColor = strong ? Acc : Box, ForeColor = strong ? Color.FromArgb(5, 20, 17) : Fg, Cursor = Cursors.Hand,
                Font = new Font(strong ? "Segoe UI Semibold" : "Segoe UI", 10f) };
            b.FlatAppearance.BorderColor = strong ? Acc : Color.FromArgb(55, 61, 72);
            return b;
        }

        TextBox Input(int x, int y, int w)
        {
            return new TextBox { Location = new Point(x, y), Width = w, BackColor = Box, ForeColor = Fg, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 11f) };
        }

        void Build()
        {
            Controls.Add(Text1("TabSound", 18, 12, 18f, Fg, true));
            btnUpdate = Btn("Check for updates", 270, 16, 130, false);
            btnUpdate.Height = 28;
            btnUpdate.Font = txtSmall;
            btnUpdate.Click += (s, e) => CheckUpdate(true);
            Controls.Add(btnUpdate);
            Controls.Add(Text1("Press Tab and your friends hear it too.", 20, 48, 9.5f, Dim, false));

            Controls.Add(Text1("Your name", 20, 82, 9f, Dim, false));
            txtName = Input(20, 102, 380);
            txtName.Text = cfg.Name;
            txtName.MaxLength = 24;
            txtName.TextChanged += (s, e) => { cfg.Name = txtName.Text; net.Name = Net.Clean(txtName.Text); };
            txtName.Leave += (s, e) => cfg.Save();
            Controls.Add(txtName);

            Controls.Add(Text1("Room", 20, 146, 9f, Dim, false));
            pnlOut = new Panel { Location = new Point(20, 166), Size = new Size(380, 88), BackColor = Bg };
            var create = Btn("Create a room", 0, 0, 380, true);
            create.Click += (s, e) => JoinRoom(new Room(Room.NewCode()));
            pnlOut.Controls.Add(create);
            txtCode = Input(0, 50, 262);
            txtCode.CharacterCasing = CharacterCasing.Upper;
            txtCode.HandleCreated += (s, e) => SendMessageW(txtCode.Handle, 0x1501, (IntPtr)1, "or paste a friend's code"); // grey hint
            txtCode.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; JoinTyped(); } };
            pnlOut.Controls.Add(txtCode);
            var join = Btn("Join", 270, 47, 110, false);
            join.Click += (s, e) => JoinTyped();
            pnlOut.Controls.Add(join);
            Controls.Add(pnlOut);

            pnlIn = new Panel { Location = new Point(20, 166), Size = new Size(380, 88), BackColor = Bg, Visible = false };
            lblCode = new Label { Location = new Point(0, 0), AutoSize = true, Font = new Font("Consolas", 20f, FontStyle.Bold), ForeColor = Acc };
            pnlIn.Controls.Add(lblCode);
            pnlIn.Controls.Add(Text1("Send this code to your friends.", 2, 36, 9f, Dim, false));
            var copy = Btn("Copy code", 0, 56, 185, false);
            copy.Location = new Point(0, 54);
            copy.Click += (s, e) => { try { Clipboard.SetText(lblCode.Text); Status("Code copied.", false); } catch { } };
            pnlIn.Controls.Add(copy);
            var leave = Btn("Leave room", 195, 54, 185, false);
            leave.Click += (s, e) => LeaveRoom();
            pnlIn.Controls.Add(leave);
            Controls.Add(pnlIn);

            Controls.Add(Text1("In the room", 20, 266, 9f, Dim, false));
            Controls.Add(Text1("Pressed", 348, 266, 9f, Dim, false));
            lstFriends = new ListBox { Location = new Point(20, 286), Size = new Size(380, 120), BackColor = Box, ForeColor = Fg, BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 10.5f), SelectionMode = SelectionMode.None, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 24 };
            lstFriends.DrawItem += DrawFriend;
            Controls.Add(lstFriends);

            Controls.Add(Text1("Sound", 20, 418, 9f, Dim, false));
            lblSound = Text1("", 20, 438, 10f, Fg, false);
            lblSound.AutoSize = false;
            lblSound.Size = new Size(380, 22);
            lblSound.AutoEllipsis = true;
            Controls.Add(lblSound);
            var choose = Btn("Choose…", 20, 464, 120, false);
            choose.Click += (s, e) => ChooseSound();
            Controls.Add(choose);
            var test = Btn("Test (just me)", 148, 464, 130, false);
            test.Click += (s, e) => { string err = Sound.Play(cfg.Sound, cfg.Volume); Status(err ?? "Only you heard that.", err != null); };
            Controls.Add(test);
            var play = Btn("Play for all", 286, 464, 114, true);
            play.Click += (s, e) => net.Play();
            Controls.Add(play);

            Controls.Add(Text1("Volume", 20, 510, 9f, Dim, false));
            trkVol = new Slider { Location = new Point(78, 504), Size = new Size(274, 32), Value = cfg.Volume, BackColor = Bg, Accent = Acc, Line = Color.FromArgb(62, 69, 82) };
            lblVol = Text1(cfg.Volume + "%", 356, 509, 9.5f, Fg, false);
            trkVol.Changed += () => { cfg.Volume = trkVol.Value; Sound.SetVolume(cfg.Volume); lblVol.Text = trkVol.Value + "%"; };
            trkVol.Released += () => cfg.Save();
            Controls.Add(trkVol);
            Controls.Add(lblVol);

            chkTab = new CheckBox { Text = "Pressing Tab plays it for everyone", Location = new Point(20, 542), AutoSize = true, Checked = cfg.TabOn, ForeColor = Fg };
            chkTab.CheckedChanged += (s, e) => { cfg.TabOn = trayTab.Checked = chkTab.Checked; cfg.Save(); };
            Controls.Add(chkTab);

            chkTray = new CheckBox { Text = "Closing hides it in the tray", Location = new Point(20, 568), AutoSize = true, Checked = cfg.Tray, ForeColor = Fg };
            chkTray.CheckedChanged += (s, e) => { cfg.Tray = chkTray.Checked; cfg.Save(); };
            Controls.Add(chkTray);

            chkHide = new CheckBox { Text = "Hide my internet address from friends (a bit slower)", Location = new Point(20, 594), AutoSize = true, Checked = cfg.Hide, ForeColor = Fg };
            chkHide.CheckedChanged += (s, e) =>
            {
                cfg.Hide = chkHide.Checked;
                cfg.Save();
                net.SetHidden(cfg.Hide);
                if (net.Room != null) Status(cfg.Hide ? "Hidden. Your presses go through the relay now." : "Connecting to your friends directly again.", false);
            };
            Controls.Add(chkHide);

            lblStatus = Text1("", 20, 624, 9.5f, Acc, false);
            lblStatus.AutoSize = false;
            lblStatus.Size = new Size(380, 22);
            lblStatus.AutoEllipsis = true;
            Controls.Add(lblStatus);
            ShowSound();

            // seen only while the window is hidden
            trayTab = new MenuItem("Tab plays the sound", (s, e) => chkTab.Checked = !chkTab.Checked) { Checked = cfg.TabOn };
            var open = new MenuItem("Open TabSound", (s, e) => ShowUp()) { DefaultItem = true };
            tray = new NotifyIcon { Text = "TabSound", Icon = AppIcon(SystemInformation.SmallIconSize), ContextMenu = new ContextMenu(new[] {
                open, new MenuItem("Play for all", (s, e) => net.Play()), trayTab, new MenuItem("-"), new MenuItem("Quit", (s, e) => Quit()) }) };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowUp(); };
            tray.BalloonTipClicked += (s, e) => ShowUp();
        }

        static Icon AppIcon(Size size)
        {
            using (var f = typeof(MainForm).Assembly.GetManifestResourceStream("TabSound.ico"))
                return f == null ? SystemIcons.Application : new Icon(f, size);
        }

        /// Back from the tray (or from behind other windows).
        public void ShowUp()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            tray.Visible = false;
            Activate();
        }

        void Quit() { quitting = true; Close(); }

        /// Asks GitHub for the latest version. Only a click goes on to install it.
        void CheckUpdate(bool clicked)
        {
            if (updating) return;
            updating = true;
            lastCheck = DateTime.UtcNow;
            if (clicked) btnUpdate.Text = "Checking…";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Release r = null;
                try { r = Updater.Check(); } catch { }
                Ui(() =>
                {
                    updating = false;
                    if (r != null) latest = r;
                    ShowUpdate();
                    if (!clicked) return;
                    if (r == null) { Answer("Can't check now", Bad); Status("Couldn't ask GitHub for updates. Try again later.", true); }
                    else if (!Updater.IsNewer(r)) { Answer("Latest version ✓", Acc); Status("No update: you have the latest version, " + Updater.Current + ".", false); }
                    else if (!r.Ready) Status(r.Tag + " is still being prepared. Try again in a few minutes.", false);
                    else Update(r);
                });
            });
        }

        /// Says it on the button itself, for a few seconds.
        void Answer(string text, Color c)
        {
            btnUpdate.Text = text;
            btnUpdate.ForeColor = c;
            answerUntil = DateTime.UtcNow.AddSeconds(5);
        }

        void ShowUpdate()
        {
            answerUntil = DateTime.MinValue;
            bool newer = Updater.IsNewer(latest) && latest.Ready;
            btnUpdate.Text = newer ? "Update to " + latest.Tag : "Check for updates";
            btnUpdate.BackColor = newer ? Acc : Box;
            btnUpdate.ForeColor = newer ? Color.FromArgb(5, 20, 17) : Fg;
        }

        void Update(Release r)
        {
            updating = true;
            btnUpdate.Text = "Updating…";
            cfg.Save();
            string exe = Application.ExecutablePath;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string error = null;
                try { Updater.Install(Updater.Download(r), exe); }
                catch (UnauthorizedAccessException) { error = "TabSound may not change its own folder. Download " + r.Tag + " from GitHub instead."; }
                catch (Exception ex) { error = "Not updated: " + ex.Message; }
                Ui(() =>
                {
                    updating = false;
                    if (error != null) { ShowUpdate(); Status(error, true); return; }
                    try { Updater.Restart(exe, local ? "--local" : ""); Quit(); }
                    catch { Status("Updated. Close TabSound and open it again.", false); }
                });
            });
        }

        /// Opening TabSound again while it runs brings this window up.
        public void ListenForSecondStart(EventWaitHandle again)
        {
            var t = new Thread(() => { while (true) { again.WaitOne(); Ui(ShowUp); } });
            t.IsBackground = true;
            t.Start();
        }

        void JoinTyped()
        {
            string code = Room.Normalize(txtCode.Text);
            if (code == null) { Status("That isn't a room code. It looks like K7Q2-M9XD-4PTW.", true); return; }
            JoinRoom(new Room(code));
            txtCode.Text = "";
        }

        void JoinRoom(Room r)
        {
            net.Name = Net.Clean(txtName.Text);
            net.Join(r);
            cfg.LastCode = r.Code;
            cfg.Save();
            ShowRoom();
        }

        void LeaveRoom()
        {
            cfg.LastCode = "";
            cfg.Save();
            ThreadPool.QueueUserWorkItem(_ => net.Leave(3000));
            pnlIn.Visible = false;
            pnlOut.Visible = true;
            lstFriends.Items.Clear();
            Status("You left the room.", false);
        }

        void ShowRoom()
        {
            var r = net.Room;
            pnlIn.Visible = r != null;
            pnlOut.Visible = r == null;
            if (r != null) lblCode.Text = r.Code;
            RefreshFriends();
        }

        void RefreshFriends()
        {
            var items = new List<string>();
            if (net.Room == null) items.Add("Create a room or join one.");
            else
            {
                var list = net.Friends();
                var back = net.RelayBack;
                items.Add("●  " + Net.Clean(net.Name) + "\tyou\t" + net.Presses);
                foreach (var f in list)
                    items.Add((f.Direct ? "●  " : "○  ") + f.Name + "\t" + (f.Direct ? "direct" + (f.Rtt >= 0 ? ", " + f.Rtt + " ms" : "") : back != null ? "relay back " + back.Value.ToString("HH:mm") : "through the relay") + "\t" + f.Presses);
                if (list.Count == 0) items.Add(back != null ? "Friends show up when the relay is back, at " + back.Value.ToString("HH:mm") + "." : "Waiting for friends to join…");
            }
            if (items.Count == lstFriends.Items.Count)
            {
                for (int i = 0; i < items.Count; i++) if (items[i] != (string)lstFriends.Items[i]) lstFriends.Items[i] = items[i];
            }
            else
            {
                lstFriends.BeginUpdate();
                lstFriends.Items.Clear();
                foreach (var s in items) lstFriends.Items.Add(s);
                lstFriends.EndUpdate();
            }
        }

        /// One line of the list: name, how they are connected, how often they pressed it.
        void DrawFriend(object sender, DrawItemEventArgs e)
        {
            using (var b = new SolidBrush(Box)) e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Index < 0 || e.Index >= lstFriends.Items.Count) return;
            string[] t = ((string)lstFriends.Items[e.Index]).Split('\t');
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            var r = e.Bounds;
            if (t.Length < 3) { TextRenderer.DrawText(e.Graphics, t[0], lstFriends.Font, new Rectangle(r.X + 6, r.Y, r.Width - 12, r.Height), Dim, flags); return; }
            TextRenderer.DrawText(e.Graphics, t[0], lstFriends.Font, new Rectangle(r.X + 6, r.Y, 186, r.Height), Fg, flags);
            TextRenderer.DrawText(e.Graphics, t[1], txtSmall, new Rectangle(r.X + 194, r.Y, 116, r.Height), Dim, flags);
            TextRenderer.DrawText(e.Graphics, t[2], lstFriends.Font, new Rectangle(r.X + 310, r.Y, r.Width - 318, r.Height), Acc, flags | TextFormatFlags.Right);
        }

        void ChooseSound()
        {
            using (var d = new OpenFileDialog { Title = "Pick the sound everyone plays", Filter = "Sounds|*.mp3;*.wav;*.wma;*.m4a;*.aac|All files|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                cfg.Sound = d.FileName;
                cfg.Save();
                Sound.Close();
                ShowSound();
                Status("Everyone should pick the same file.", false);
            }
        }

        void ShowSound()
        {
            lblSound.Text = string.IsNullOrEmpty(cfg.Sound) ? "No sound picked" : Path.GetFileName(cfg.Sound);
        }

        void OnPlayed(string who, bool me)
        {
            string err = Sound.Play(cfg.Sound, cfg.Volume);
            if (err != null) Status(err, true);
            RefreshFriends();
            var back = net.RelayBack;
            if (err == null && me && back != null && net.Room != null && net.Friends().Any(f => !f.Direct))
                Status((net.Friends().Any(f => f.Direct) ? "Only direct friends heard it." : "No friend heard it.") + " The relay is back at " + back.Value.ToString("HH:mm") + ".", true);
            else if (err == null) Status(me ? (net.Room == null ? "Only you heard that: you're not in a room." : "You played it.") : who + " played it.", false);
        }

        void Status(string s, bool bad)
        {
            lblStatus.ForeColor = bad ? Bad : Acc;
            lblStatus.Text = s;
            statusAt = DateTime.Now;
        }

        void Ui(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!RawKeys.Register(Handle)) Status("Couldn't watch the Tab key.", true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (screenshot == null) return;
            var t = new System.Windows.Forms.Timer { Interval = 2500 };
            t.Tick += (s, ev) =>
            {
                t.Stop();
                using (var b = new Bitmap(Width, Height)) { DrawToBitmap(b, new Rectangle(0, 0, Width, Height)); b.Save(screenshot); }
                Close();
            };
            t.Start();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x00FF) // WM_INPUT
            {
                int vk;
                bool up;
                if (RawKeys.Read(m.LParam, out vk, out up))
                {
                    // typing in this window (Tab moves between its fields) doesn't count
                    bool mine = Form.ActiveForm == this;
                    if (trigger.Key(vk, up, RawKeys.ModifierHeld() || mine, DateTime.UtcNow) && chkTab.Checked) net.Play();
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // only when the person closes the window: never in the way of Windows shutting down
            if (cfg.Tray && !quitting && screenshot == null && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                tray.Visible = true;
                Hide();
                if (!cfg.TrayTold)
                {
                    cfg.TrayTold = true;
                    tray.ShowBalloonTip(4000, "TabSound is still running", "Tab keeps working. Click the icon to open it, or right-click it to quit.", ToolTipIcon.None);
                }
                cfg.Save();
                return;
            }
            tray.Visible = false;
            tray.Dispose();
            cfg.Save();
            uiTimer.Stop();
            net.Dispose();
            Sound.Close();
            base.OnFormClosing(e);
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(int process);

        [STAThread]
        static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
            // started by an update: the old version has to be gone first
            int after = Array.IndexOf(args, "--after"), pid;
            if (after >= 0 && after + 1 < args.Length && int.TryParse(args[after + 1], out pid))
            {
                try { using (var p = Process.GetProcessById(pid)) p.WaitForExit(15000); } catch { }
            }
            bool first;
            string name = "TabSound.One." + (Environment.UserName + Environment.GetEnvironmentVariable("TABSOUND_DATA")).GetHashCode();
            using (new Mutex(true, name, out first))
            {
                if (!first && !args.Contains("--allow-second"))
                {
                    // show the one that runs, also if it sits in the tray
                    try { AllowSetForegroundWindow(-1); using (var other = EventWaitHandle.OpenExisting(name + ".show")) other.Set(); }
                    catch { MessageBox.Show("TabSound is already running. Look for its icon in the tray, next to the clock.", "TabSound"); }
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (first) Updater.CleanUp(Application.ExecutablePath);
                var form = new MainForm(args);
                if (first) form.ListenForSecondStart(new EventWaitHandle(false, EventResetMode.AutoReset, name + ".show"));
                Application.Run(form);
            }
        }
    }
}

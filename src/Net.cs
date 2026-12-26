// PartySoundboard (called TabSound before v2): press a key and the same sound plays on every friend's PC, peer to peer.
// Friends meet in a room through a short code. The PCs then talk to each other directly over UDP; a public relay
// (ntfy.sh) only introduces them, and carries presses and sound files for anyone a router blocks.
// Everything on the relay is encrypted with a key made from the room code.
// Names like "tabsound" and "TS1" inside messages stay as they were, so older versions can join the same room.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

// Windows' own libraries come from the Windows folder only, never from the folder this program is in.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace PartySoundboard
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
        static readonly Dictionary<string, byte[]> files = new Dictionary<string, byte[]>();
        static int next;
        public static string Upload(byte[] box) { lock (gate) { string u = "memory/file/f" + ++next + ".bin"; files[u] = box; return u; } }
        public static byte[] Download(string url) { lock (gate) return files[url]; }

        public static void Publish(string topic, string payload, string file = null)
        {
            Net[] all;
            lock (gate) all = subs.ToArray();
            foreach (var n in all)
            {
                var nn = n;
                ThreadPool.QueueUserWorkItem(_ => nn.FromRelay(topic, payload, file));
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
        // the same through the relay: their clock when they last sent something there, and when that came in
        public int RelayRtt = -1;
        public long RelayMs, RelayMsAt, OwedSince;
        public bool Echoed;                         // we told them how long it took, at least once
        public readonly Begun InMatch = new Begun(), InTotal = new Begun();
        public bool Owner;                          // made the room
        public SoundRef[] Sounds = new SoundRef[0]; // what they have on their keys
        public string Picture = "";                 // the hash of their picture, if they have one
        public SoundRef Large;                      // the same one larger, and perhaps moving; null from older versions
        public DateTime LastPlay = DateTime.MinValue, TryingSince = DateTime.UtcNow;
        // how many pieces of our picture they got, of which one, and since when
        public int Given;
        public string GivenHash = "";
        public long GivenSince;
    }

    /// Where a counter began, for one person: their presses at that moment (-1: not known yet), the number of the newest
    /// beginning they told us about, and whether that is what they said themselves or only what we saw of them.
    public class Begun { public int Base = -1; public long No; public bool Said; }

    /// One of the two counters everyone sees, this match and the total.
    class Counter
    {
        public long No;     // the time it was set to 0, which is its number: the newest one counts. 0: never yet
        public int Base;    // our own presses then
        public bool Synced; // somebody here told us which one it is, since we came in
        public string Text { get { return No + "." + Base; } }
    }

    public class FriendInfo
    {
        public string Id, Name, Picture;
        public SoundRef Large;
        public bool Direct, Owner;
        public int Rtt, Presses, Match;
        public RelayReason Reason;
    }

    /// Why a friend isn't connected directly, as far as this PC can tell.
    public enum RelayReason { None, WeHide, TheyHide, Trying, WeFindNothing, TheyFindNothing, StrictRouter, Blocked }

    /// The network side: one UDP socket for direct traffic, the relay for introductions.
    public partial class Net : IDisposable
    {
        const string Agent = "PartySoundboard";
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
        /// Who, whether it was this PC, which sound (null: everyone's own Tab sound), whether from an extra key, and the hash of their picture.
        public event Action<string, bool, SoundRef, bool, string> Played;
        public event Action<string> Info;
        /// Who started a new match (null: not known), whether it was this PC, and whether the totals began again too.
        public event Action<string, bool, bool> MatchStarted;
        /// What everyone had when a counter went back to 0; not for one that nobody told us about until we came in.
        public event Action<Result> Ended;
        readonly List<Result> ended = new List<Result>(); // to be told, outside of `gate`

        int session; // goes up with every join and leave, so whatever belongs to an earlier one ends
        bool Now(int mine) { return running && Interlocked.CompareExchange(ref session, 0, 0) == mine; }

        // the relay said "too many messages": nothing is sent to it until then
        DateTime pausedUntil = DateTime.MinValue;
        bool pausedForDay, missedPresence;
        public int BreakMs = 10000, AwayMs = 60000, AgainMs = 5000;
        // "I'm here" didn't get through for another reason: said again after AgainMs, then after twice as long, and so on
        DateTime againAt = DateTime.MinValue;
        int misses;

        /// When the relay takes messages again, if today's are used up; otherwise null.
        public DateTime? RelayBack
        {
            get { lock (gate) return pausedForDay && DateTime.UtcNow < pausedUntil ? (DateTime?)pausedUntil.ToLocalTime() : null; }
        }

        volatile Room room;
        public Room Room { get { return room; } }
        public IPEndPoint Public { get; private set; }
        public IPEndPoint Lan { get; private set; }
        /// How often this PC pressed it since PartySoundboard was opened, or since the totals were set to 0.
        public int Presses { get { lock (gate) return Math.Max(0, seq - total.Base); } }

        // The counters: `seq` is how often this PC pressed it since PartySoundboard was opened. It is sent along and never
        // goes back. Everyone also remembers what theirs was when a counter began and tells the others, so all see the
        // same after a subtraction. All of it belongs to `gate`. Until somebody starts one, a match counts from coming
        // in and the total from the start.
        readonly Counter match = new Counter(), total = new Counter();
        long joinedMs, joinedAt; // the second one as in the messages: the time, in seconds
        public int NewHereMs = 30000; // so long after coming in, whatever we hear of was going on already
        int seqAtJoin;
        string matchRoom = "";
        bool owner;
        /// How often this PC pressed it in this match.
        public int Match { get { lock (gate) return Math.Max(0, seq - match.Base); } }
        /// Whoever made the room may start a new match. While they aren't here, everyone may.
        public bool CanReset { get { lock (gate) return room != null && (owner || (!Looking && !peers.Values.Any(OwnerHere))); } }
        /// Just came in: whoever made the room may be here without us knowing yet.
        public bool Looking { get { lock (gate) return room != null && !owner && NowMs() - joinedMs < SettleMs; } }
        public static int SettleMs = 10000;

        /// Not after a crash: someone who was connected directly says something every few seconds. Through the relay it
        /// can take eleven minutes until we notice.
        static bool OwnerHere(Peer p) { return p.Owner && (p.LastUdp == DateTime.MinValue || p.LastRelay > p.LastUdp || (DateTime.UtcNow - p.LastUdp).TotalSeconds < 60); }

        /// The relay takes nothing right now, and at least one friend can't be reached without it.
        public bool SomeWait { get { lock (gate) return DateTime.UtcNow < pausedUntil && peers.Values.Any(p => NoDirect || p.Direct == null || !Alive(p)); } }
        public int Port { get { return Lan == null ? 0 : Lan.Port; } }

        readonly object gate = new object();
        readonly Dictionary<string, Peer> peers = new Dictionary<string, Peer>();
        // what was played already, kept even after a friend has left: a copied message never plays again
        readonly HashSet<string> seen = new HashSet<string>();
        readonly Queue<string> seenOrder = new Queue<string>();
        DateTime lastHeard = DateTime.MinValue, answersAt = DateTime.UtcNow;
        double answers = 10;
        bool asked;
        readonly Dictionary<string, DateTime> gone = new Dictionary<string, DateTime>(); // who said goodbye a moment ago
        UdpClient udp;
        volatile bool running;
        System.Threading.Timer timer;
        int seq;
        byte[] stunTx;
        readonly ManualResetEvent stunDone = new ManualResetEvent(false);
        readonly ManualResetEvent subReady = new ManualResetEvent(false);
        volatile HttpWebRequest subReq;
        DateTime lastPresence = DateTime.MinValue, lastStun = DateTime.MinValue;
        // Routers close the door to a program that sends nothing for half a minute, and open another one the next time.
        // Whoever was alone in the room so long would tell a newcomer about the old one, and they would never reach each
        // other directly. So it is kept open, and friends hear of it if it is another one anyway.
        public int DoorMs = 20000;
        volatile bool asking;    // the first answer counts
        IPEndPoint stunFrom;     // who answered: to another server, some routers show another door
        volatile bool strict;    // our router has another door for everyone we talk to: friends can't know theirs
        int unanswered, moves;   // questions in a row; how often we told friends about another door
        bool moved;              // friends don't know our newest address yet. Belongs to `gate`
        DateTime movedAt = DateTime.MinValue;
        /// For the checks: a pretended router, in place of the network.
        public Action<byte[], IPEndPoint> Router;
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        // .NET allows two connections per server by default: listening takes one for good
        static Net() { ServicePointManager.DefaultConnectionLimit = 20; }

        public static long NowS() { return (long)(DateTime.UtcNow - Epoch).TotalSeconds; }
        internal static long NowMs() { return Clock.ElapsedMilliseconds + 1; }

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
            AskAddress(true);
            return stunDone.WaitOne(waitMs);
        }

        /// The answer comes in later. `all`: every server, otherwise only the one that answered before.
        void AskAddress(bool all)
        {
            lastStun = DateTime.UtcNow;
            byte[] tx = RandomBytes(12), req = Stun.Request(tx);
            stunTx = tx;
            asking = true;
            var before = stunFrom;
            if (NoDirect) return; // hidden meanwhile
            if (!all && before != null && unanswered++ < 2) { SendOut(req, before); return; }
            foreach (string s in StunServers)
            {
                try
                {
                    var ep = Resolve(s);
                    if (ep != null && !NoDirect) SendOut(req, ep);
                }
                catch { }
            }
        }

        bool DoorMayBeClosed { get { return Public == null || (DateTime.UtcNow - lastStun).TotalMilliseconds > 1.5 * DoorMs; } }

        void SendOut(byte[] d, IPEndPoint to)
        {
            var other = Router;
            if (other != null) { other(d, to); return; }
            try { udp.Send(d, d.Length, to); } catch { }
        }

        public void Join(Room r, bool made = false)
        {
            Leave(0);
            id0 = Room.Hex(RandomBytes(8)); // a late goodbye from before can't remove us now
            lock (gate)
            {
                myIds.Add(id0);
                missedPresence = false;
                againAt = DateTime.MinValue;
                misses = moves = 0;
                owner = made;
                joinedMs = NowMs();
                joinedAt = NowS();
                match.Synced = total.Synced = false;
                seqAtJoin = seq;
                // back in the same room: the match goes on. In another one, our total does, until we hear of theirs.
                if (matchRoom != r.Code) { matchRoom = r.Code; match.No = total.No = 0; match.Base = seq; }
            }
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
                FindLan();
                if (!NoDirect && RelayBase != "memory" && DoorMayBeClosed)
                {
                    if (!DiscoverPublic(2500)) Say("Couldn't find this PC's address. The relay still works.");
                }
                if (!subReady.WaitOne(8000) && Now(mine)) Say("The relay isn't answering. Trying again.");
                if (Now(mine)) Announce("HERE");
            });
            Fire(Changed);
        }

        /// The address in this network: another one after moving to another Wi-Fi.
        void FindLan()
        {
            if (!Bind.Equals(IPAddress.Any)) return;
            var a = LocalAddress();
            if (!a.Equals(IPAddress.Loopback)) Lan = new IPEndPoint(a, Port);
        }

        /// The relay was away for a while (standby, no internet): friends may have dropped us, and we them.
        void Reappear(int mine)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                FindLan();
                if (!NoDirect) DiscoverPublic(2500);
                if (Now(mine)) Announce("HERE");
            });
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
                if (!hide && RelayBase != "memory" && DoorMayBeClosed) DiscoverPublic(2500);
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
            ForgetFiles();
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
        public void Play(SoundRef sound = null, bool extra = false)
        {
            var h = Played;
            if (h != null) h(Name, true, sound, extra, "");
            var r = room;
            if (r == null) return;
            int s = Interlocked.Increment(ref seq);
            // older versions play their own sound for PLAY, and don't know SND
            string msg = (extra ? "SND|" : "PLAY|") + Id + "|" + Clean(Name) + "|" + s + "|" + NowS() + "|" + (sound == null ? "" : sound.Pack()) + "|" + MatchText() + "|" + TotalText();
            Tell(msg, r, true);
        }

        /// To everyone in the room: directly where that works, and once through the relay for all others.
        void Tell(string msg, Room r, bool echo)
        {
            bool relay = false;
            foreach (var peer in Snapshot())
            {
                IPEndPoint ep = null;
                bool alive;
                lock (gate) { ep = peer.Direct; alive = ep != null && Alive(peer); }
                if (alive && !NoDirect) { Send(msg, ep, r); Send(msg, ep, r); } // twice: a lost packet costs nothing
                else relay = true;
            }
            if (relay) Publish(echo ? msg + "|" + Echoes(msg) : msg, r, 0);
        }

        /// Everyone's match counter goes back to 0, and the total too if `all`. False if this PC may not do that now.
        public bool ResetMatch(bool all = false)
        {
            var r = room;
            if (r == null || !CanReset) return false;
            long m;
            lock (gate)
            {
                m = Math.Max(NowS(), Math.Max(match.No, total.No) + 1);
                End(match);
                Begin(match, m, seq);
                match.Synced = true;
                if (all) { End(total); Begin(total, m, seq); total.Synced = true; }
            }
            // (older versions only start a new match then)
            Tell("RESET|" + Id + "|" + Clean(Name) + "|" + NowS() + "|" + m + (all ? "|all" : ""), r, false);
            Started(Name, true, all);
            Fire(Changed);
            return true;
        }

        void Started(string who, bool me, bool all)
        {
            Result[] over;
            lock (gate) { over = ended.ToArray(); ended.Clear(); }
            var h = MatchStarted;
            if (h != null) h(who, me, all);
            var e = Ended;
            foreach (var r in over) { r.By = who == null ? "" : Clean(who); if (e != null) e(r); }
        }

        /// Call it inside `gate`, before Begin: what this counter shows for everyone now. Whoever we hear of a new one from
        /// may have pressed since: `last` had `then` when it began.
        void End(Counter c, Peer last = null, int then = 0)
        {
            var all = peers.Values.Select(p => new Score { Name = p.Name, Presses = p != last ? Since(p, Of(p, c)) : Of(p, c).Base < 0 ? 0 : Math.Max(0, Math.Min(then, p.Presses) - Of(p, c).Base) }).ToList();
            all.Add(new Score { Name = Clean(Name), Presses = Math.Max(0, seq - c.Base) });
            ended.Add(new Result { Total = c == total, Scores = Result.Sorted(all) });
        }

        Begun Of(Peer p, Counter c) { return c == match ? p.InMatch : p.InTotal; }

        /// Call it inside `gate`. Until friends say where they stand, they begin with what they have now. If it was going on
        /// before we came in, then with what they said last: they may not have heard of it either. Older versions say
        /// nothing about the total: then with what we have counted, unless we only just came in.
        void Begin(Counter c, long no, int mine, bool before = false)
        {
            c.No = no;
            c.Base = mine;
            foreach (var p in peers.Values)
            {
                var at = Of(p, c);
                if (before && at.Base >= 0 && (at.Said || !JustIn)) continue;
                at.Base = p.Presses;
                at.Said = false;
            }
        }

        /// Whatever we hear of now was most likely going on already.
        bool JustIn { get { return NowMs() - joinedMs < NewHereMs; } }

        static bool Possible(long m) { return m > 0 && m <= NowS() + 900; } // (clocks differ, and two can follow at once)

        /// What goes along with other messages: which match, our presses when it began, and whether we made the room.
        string MatchText() { lock (gate) return match.Text + "." + (owner ? 1 : 0); }
        /// And the same for the total. Not together: older versions wouldn't understand the first one then.
        string TotalText() { lock (gate) return total.Text; }

        /// What was new in a message: a match, or totals from 0, that we hadn't heard of.
        class News { public bool Match, Total; }

        /// Call it inside `gate`, after Count. The texts are a friend's MatchText and TotalText, null from older versions.
        /// Those count from `before`, their presses when we first heard of them.
        News Follow(Peer peer, string matchText, string totalText, int before)
        {
            string[] q = (matchText ?? "").Split('.');
            if (q.Length == 3) { peer.Owner = q[2] == "1"; matchText = q[0] + "." + q[1]; } else matchText = null;
            return new News { Match = Follow(peer, match, matchText, before), Total = Follow(peer, total, totalText, total.No == 0 ? 0 : before) };
        }

        /// True if this counter began again without us having heard of it.
        bool Follow(Peer peer, Counter c, string text, int before)
        {
            var at = Of(peer, c);
            string[] q = (text ?? "").Split('.');
            long no;
            int b;
            if (q.Length == 2 && long.TryParse(q[0], out no) && int.TryParse(q[1], out b) && no >= 0 && b >= 0)
            {
                bool news = false;
                if (no > c.No && Possible(no))
                {
                    // It began before we came in: then we have been in it all along, even if whoever knew of it was away
                    // until now. The first one we hear of right after coming in is like that too, whatever the clocks
                    // say. Otherwise we missed the start.
                    bool older = no <= joinedAt - Apart || (!c.Synced && JustIn);
                    if (!older) End(c, peer, b);
                    Begin(c, no, older ? seqAtJoin : seq, older);
                    news = !older;
                }
                if (no == c.No)
                {
                    if (no > 0) c.Synced = true;
                    at.No = no;
                    at.Base = b;
                    at.Said = true;
                    return news;
                }
                // sent before they heard of this one: what they pressed until then belongs to the one before
                if (no < c.No && no >= at.No) { at.Base = peer.Presses; at.Said = false; return false; }
            }
            if (at.Base < 0) at.Base = before;
            return false;
        }

        void Tell(News n) { if (n.Match || n.Total) Started(null, false, n.Total); }

        /// Call it inside `gate`.
        RelayReason ReasonOf(Peer p)
        {
            if (Directly(p)) return RelayReason.None;
            if (NoDirect) return RelayReason.WeHide;
            double tried = (DateTime.UtcNow - p.TryingSince).TotalSeconds;
            if (p.Pub == null && p.Lan == null) return tried < 5 ? RelayReason.Trying : RelayReason.TheyHide; // (at first we may not have heard of an address yet)
            if (tried < TryingFor) return RelayReason.Trying;
            if (Public == null || unanswered > 5) return RelayReason.WeFindNothing;
            if (p.Pub == null) return RelayReason.TheyFindNothing;
            return strict ? RelayReason.StrictRouter : RelayReason.Blocked;
        }

        public int TryingFor = 20; // seconds; it usually takes one or two

        /// Knocks at this friend's door again, as when they came in. Costs nothing on the relay, unless our address is another one by
        /// now. False if that makes no sense: hidden, connected, or tried a moment ago.
        public bool TryAgain(string id)
        {
            lock (gate)
            {
                Peer p;
                if (NoDirect || !peers.TryGetValue(id, out p) || Directly(p) || (DateTime.UtcNow - p.TryingSince).TotalSeconds < TryingFor / 2.0) return false;
                p.TryingSince = DateTime.UtcNow;
                p.LastHiMs = -100000;
            }
            if (RelayBase != "memory") ThreadPool.QueueUserWorkItem(_ => Renew(true));
            return true;
        }

        /// Looks at both our addresses again, the one in this network and the one on the internet.
        void Renew(bool all)
        {
            try
            {
                // another Wi-Fi: friends in the same network need the new address there, too
                var was = Lan;
                FindLan();
                if (!Equals(was, Lan)) lock (gate) moved = true;
                AskAddress(all); // looking up a server can take a while
            }
            catch (Exception ex) { Say("Error: " + ex.Message); }
        }

        public List<FriendInfo> Friends()
        {
            var list = new List<FriendInfo>();
            lock (gate)
            {
                foreach (var p in peers.Values)
                    list.Add(new FriendInfo { Id = p.Id, Name = p.Name, Picture = p.Picture, Large = p.Large, Direct = Directly(p), Rtt = Directly(p) ? p.Rtt : p.RelayRtt, Presses = Since(p, p.InTotal), Match = Since(p, p.InMatch), Owner = p.Owner, Reason = ReasonOf(p) });
            }
            return list.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static int Since(Peer p, Begun b) { return b.Base < 0 ? 0 : Math.Max(0, p.Presses - b.Base); }

        /// Call it inside `gate`.
        bool Directly(Peer p) { return p.Direct != null && Alive(p) && !NoDirect; }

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
                        againAt = DateTime.MinValue;
                    }
                    else if (againAt != DateTime.MinValue && pausedUntil == DateTime.MinValue && DateTime.UtcNow >= againAt)
                    {
                        again = true;
                        againAt = DateTime.MinValue;
                    }
                }
                if (over) Fire(Changed);
                if (r == null || !running) return;
                if (again) Announce("HERE"); // nobody heard that we came in
                bool tell;
                lock (gate)
                {
                    tell = mineChanged != DateTime.MinValue && (DateTime.UtcNow - mineChanged).TotalMilliseconds > 1500;
                    if (tell) mineChanged = DateTime.MinValue;
                    tell &= peers.Count > 0; // whoever comes later hears it then
                }
                // a newcomer wants to know who is here: one answer for all who came just now. Each costs a relay
                // message, so there are ten at once and then one every 20 s, however many ask.
                lock (gate)
                {
                    answers = Math.Min(10, answers + (DateTime.UtcNow - answersAt).TotalSeconds / 20);
                    answersAt = DateTime.UtcNow;
                    if (asked && (tell || answers >= 1))
                    {
                        if (!tell) answers--;
                        asked = false;
                        tell = true;
                    }
                }
                if (tell) Announce("ALSO");
                TellDelays(r);
                AskForFiles();
                KeepDoor();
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

        void KeepDoor()
        {
            if (NoDirect || RelayBase == "memory") return;
            if ((DateTime.UtcNow - lastStun).TotalMilliseconds > DoorMs)
            {
                lastStun = DateTime.UtcNow;
                ThreadPool.QueueUserWorkItem(_ => Renew(false));
            }
            lock (gate)
            {
                // Only friends we don't reach directly have to know, and each time costs a relay message: with a router that
                // always takes another door it is told less and less often.
                if (!moved || !peers.Values.Any(p => !Directly(p) && (p.Pub != null || p.Lan != null))) return;
                if ((DateTime.UtcNow - movedAt).TotalSeconds < (moves == 0 ? 0 : Math.Min(3600, 5 * Math.Pow(2, Math.Min(moves, 10))))) return;
                moves++;
                movedAt = DateTime.UtcNow;
                foreach (var p in peers.Values) if (!Directly(p)) p.TryingSince = DateTime.UtcNow; // both sides try again at the same time
            }
            Announce("ALSO");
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

        /// Public for the checks, where a pretended router brings it.
        public void OnDatagram(byte[] d, IPEndPoint from)
        {
            if (Stun.IsResponse(d))
            {
                var ep = Stun.Parse(d, stunTx);
                if (ep == null) return;
                if (!asking)
                {
                    // the other servers answer the same question a little later
                    if (!from.Equals(stunFrom)) strict = !ep.Equals(Public);
                    return;
                }
                asking = false;
                unanswered = 0;
                stunFrom = from;
                if (!ep.Equals(Public)) { Public = ep; lock (gate) moved = true; }
                stunDone.Set();
                return;
            }
            var r = room;
            if (r == null || d.Length < 4 || d.Length > MaxMessage || d[0] != 'T' || d[1] != 'S' || d[2] != '1') return;
            byte[] box = new byte[d.Length - 3];
            Buffer.BlockCopy(d, 3, box, 0, box.Length);
            byte[] plain = r.Open(box);
            if (plain != null) Handle(Encoding.UTF8.GetString(plain), from, null);
        }

        /// `file`: where the relay keeps the file that came with the message, if any.
        public void FromRelay(string topic, string payload, string file = null)
        {
            var r = room;
            if (r == null || topic != r.Topic || payload == null || payload.Length > 4 * MaxMessage) return;
            byte[] box;
            try { box = Convert.FromBase64String(payload.Trim()); }
            catch { return; }
            byte[] plain = r.Open(box);
            if (plain != null) Handle(Encoding.UTF8.GetString(plain), null, file);
        }

        void Handle(string text, IPEndPoint from, string file)
        {
            string[] p = text.Split('|');
            if (p.Length < 3 || p[1].Length != 16) return;
            string kind = p[0], id = p[1];
            lock (gate)
            {
                if (myIds.Contains(id)) return;
                // sent before the goodbye, but overtaken by it
                DateTime left;
                if (gone.TryGetValue(id, out left) && (DateTime.UtcNow - left).TotalSeconds < 30) return;
            }
            long now = NowS();
            var r = room;
            if (r == null) return;
            // hidden: a friend who doesn't know yet may still play directly for a moment, but gets no answer
            if (from != null && NoDirect && kind != "PLAY" && kind != "SND" && kind != "RESET") return;
            if (kind == "HERE" || kind == "ALSO")
            {
                if (p.Length < 6 || from != null || !Fresh(p[5], now)) return; // these only come through the relay
                var peer = Get(id);
                if (peer == null) return;
                News news;
                lock (gate)
                {
                    peer.Name = Clean(p[2]);
                    var pub = Allowed(ParseEp(p[3]));
                    var lan = Allowed(ParseEp(p[4]));
                    if (pub == null && lan == null) { peer.Direct = null; peer.Rtt = -1; } // hides its address
                    else if (!Equals(pub, peer.Pub) || !Equals(lan, peer.Lan)) peer.TryingSince = DateTime.UtcNow;
                    peer.Pub = pub;
                    peer.Lan = lan;
                    if (p.Length > 6) Count(peer, p[6]); // (older versions don't send these)
                    if (p.Length > 7) peer.Sounds = SoundRef.ParseAll(p[7]);
                    peer.Picture = p.Length > 8 && SoundRef.IsHash(p[8]) ? p[8] : "";
                    news = Follow(peer, p.Length > 9 ? p[9] : null, p.Length > 10 ? p[10] : null, peer.Presses);
                    peer.Large = peer.Picture == "" || p.Length <= 11 ? null : Picture.ParseLarge(p[11]);
                    if (p.Length > 12) Echo(peer, p[12]);
                    peer.LastRelay = DateTime.UtcNow;
                }
                if (kind == "HERE") lock (gate) asked = true; // a newcomer: Tick tells them about us
                Tell(news);
                Fire(Changed);
            }
            else if (kind == "ECHO")
            {
                if (p.Length < 5 || from != null || !Fresh(p[3], now)) return;
                lock (gate)
                {
                    Peer peer;
                    if (!peers.TryGetValue(id, out peer)) return; // it doesn't say enough about somebody new
                    Echo(peer, p[4]);
                    peer.LastRelay = DateTime.UtcNow;
                }
                Fire(Changed);
            }
            else if (kind == "BYE")
            {
                // always sent through the relay: directly, someone could put others out of the room for free
                if (from != null || !Fresh(p[2], now)) return;
                lock (gate)
                {
                    peers.Remove(id);
                    if (gone.Count > 200) gone.Clear();
                    gone[id] = DateTime.UtcNow;
                }
                Fire(Changed);
            }
            else if (kind == "HI")
            {
                if (p.Length < 5 || from == null) return;
                if (p.Length > 7 && !Fresh(p[7], now)) return; // recorded earlier (older versions don't say when)
                var peer = Get(id);
                if (peer == null) return;
                long theirs, echo;
                long.TryParse(p[3], out theirs);
                long.TryParse(p[4], out echo);
                bool was, reply;
                News news;
                lock (gate)
                {
                    if (theirs < peer.TheirMs || theirs > 1L << 50) return; // an old one, sent again by someone
                    // their clock can't run ahead of ours: with such a number, all their real ones would seem old from now on
                    long since = NowMs() - peer.TheirMsAt;
                    if (peer.TheirMs != 0 && (theirs - peer.TheirMs > since + since / 1000 + 5000 || (theirs == peer.TheirMs && since > 5000))) return;
                    was = peer.Direct != null && Alive(peer);
                    peer.Name = Clean(p[2]);
                    peer.Direct = from;
                    peer.LastUdp = DateTime.UtcNow;
                    peer.TheirMs = theirs;
                    peer.TheirMsAt = NowMs();
                    if (p.Length > 5) Count(peer, p[5]);
                    news = Follow(peer, p.Length > 6 ? p[6] : null, p.Length > 8 ? p[8] : null, peer.Presses);
                    if (echo > 0 && NowMs() >= echo) peer.Rtt = (int)(NowMs() - echo);
                    if (peer.Pub == null) peer.Pub = from;
                    reply = NowMs() - peer.LastHiMs > 900;
                }
                if (reply) SendHi(peer, from, r);
                Tell(news);
                if (!was || news.Match || news.Total) Fire(Changed);
            }
            else if (kind == "RESET")
            {
                long m;
                if (p.Length < 5 || !Fresh(p[3], now) || !long.TryParse(p[4], out m) || !Possible(m)) return;
                string who = Clean(p[2]);
                bool all = p.Length > 5 && p[5] == "all";
                lock (gate)
                {
                    // It comes twice, and someone could send an old one again. The match may be known already, from an
                    // older version that doesn't pass on the total, or be older than one somebody else started meanwhile.
                    bool newMatch = m > match.No;
                    all &= m > total.No;
                    if (!newMatch && !all) return;
                    if (newMatch) { End(match); Begin(match, m, seq); match.Synced = true; }
                    if (all) { End(total); Begin(total, m, seq); total.Synced = true; }
                }
                Started(who, false, all);
                Fire(Changed);
            }
            else if (kind == "GET") OnGet(p, from, r);
            else if (kind == "BIT") OnBit(p, from, r);
            else if (kind == "WANT") OnWant(p, r);
            else if (kind == "FILE") OnFile(p, file);
            else if (kind == "PLAY" || kind == "SND")
            {
                var sound = p.Length > 5 ? SoundRef.Parse(p[5]) : null;
                if (kind == "SND" && sound == null) return;
                if (p.Length < 5 || !Fresh(p[4], now)) return;
                int s;
                if (!int.TryParse(p[3], out s)) return;
                var peer = Get(id);
                if (peer == null) return;
                bool isNew;
                News news;
                lock (gate)
                {
                    peer.Name = Clean(p[2]);
                    Count(peer, p[3]);
                    news = Follow(peer, p.Length > 6 ? p[6] : null, p.Length > 7 ? p[7] : null, Math.Max(0, peer.Presses - 1));
                    if (from == null && p.Length > 8) Echo(peer, p[8]);
                    // a sound they haven't told us about yet
                    if (sound != null && sound.Hash != Sound.DefaultHash && peer.Sounds.Length < 16 && !peer.Sounds.Any(x => x.Hash == sound.Hash)) peer.Sounds = peer.Sounds.Concat(new[] { sound }).ToArray();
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
                Tell(news);
                if (isNew)
                {
                    var h = Played;
                    if (h != null) h(peer.Name, false, sound, kind == "SND", Face(peer));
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
                if (peers.TryGetValue(id, out p)) return p;
                if (peers.Count >= MaxFriends)
                {
                    // full: whoever was never connected directly and was quiet the longest makes room
                    var quiet = peers.Values.Where(x => x.LastUdp == DateTime.MinValue).OrderBy(x => x.LastRelay).FirstOrDefault();
                    if (quiet == null) return null;
                    peers.Remove(quiet.Id);
                }
                p = new Peer { Id = id };
                peers[id] = p;
                return p;
            }
        }

        void Announce(string kind)
        {
            lastPresence = DateTime.UtcNow;
            string sounds, big;
            lock (gate) { sounds = SoundRef.PackAll(mine) + "|" + picture; big = Picture.PackLarge(large); mineChanged = DateTime.MinValue; moved = false; }
            string msg = kind + "|" + Id + "|" + Clean(Name) + "|" + (NoDirect ? "-|-" : Ep(Public) + "|" + Ep(Lan)) + "|" + NowS() + "|" + seq + "|" + sounds + "|" + MatchText() + "|" + TotalText() + "|";
            if (Encoding.UTF8.GetByteCount(msg) + big.Length < MaxRelay) msg += big; // (with ten very long names of sounds, friends see the small picture)
            Publish(msg + "|" + Echoes(msg), room, 0);
        }

        // ---- the delay through the relay. Everyone writes their own clock into what they send there anyway, and for each
        // friend who isn't connected directly also that friend's clock, plus how long it has been waiting here. Who gets
        // their own clock back knows how long both ways took. Only someone who just came in has to send a message for it.

        const int MaxRelay = 1500; // bytes in one message, so that its 2048 letters are enough, as older versions expect
        public int EchoMs = 6000;  // so long a direct connection may take before it is worth that message

        /// Our clock, and for friends on the relay theirs, as much as still fits behind `msg`.
        string Echoes(string msg)
        {
            int left = MaxRelay - Encoding.UTF8.GetByteCount(msg) - 1;
            var sb = new StringBuilder(NowMs().ToString());
            lock (gate)
            {
                if (sb.Length > left || DateTime.UtcNow < pausedUntil) return "";
                foreach (var p in peers.Values.Where(x => x.RelayMs != 0 && !Directly(x)).OrderBy(x => x.Echoed).ThenByDescending(x => x.RelayMsAt))
                {
                    string one = ";" + p.Id + ":" + (p.RelayMs + NowMs() - p.RelayMsAt);
                    if (sb.Length + Encoding.UTF8.GetByteCount(one) > left) break;
                    sb.Append(one);
                    p.Echoed = true;
                }
            }
            return sb.ToString();
        }

        /// Call it inside `gate`, only for what came through the relay.
        void Echo(Peer peer, string text)
        {
            string[] all = (text ?? "").Split(';');
            long theirs, back, now = NowMs();
            if (!long.TryParse(all[0], out theirs) || theirs <= peer.RelayMs || theirs > 1L << 50) return; // or an old one, sent again
            // as with HI: their clock can't run ahead of ours, but the relay may have kept the last one for some minutes
            if (peer.RelayMs != 0 && theirs - peer.RelayMs > (now - peer.RelayMsAt) + (now - peer.RelayMsAt) / 1000 + 600000) return;
            peer.RelayMs = theirs;
            peer.RelayMsAt = now;
            if (peer.OwedSince == 0) peer.OwedSince = now;
            foreach (string one in all.Skip(1).Take(MaxFriends))
            {
                if (!one.StartsWith(Id + ":", StringComparison.Ordinal) || !long.TryParse(one.Substring(Id.Length + 1), out back)) continue;
                // longer than ten seconds: it had to wait until somebody was back online, which isn't a delay
                if (back > 0 && back <= now && now - back <= 10000) peer.RelayRtt = (int)(now - back);
            }
        }

        /// Friends on the relay who haven't had their clock back yet: one message for all of them together.
        void TellDelays(Room r)
        {
            lock (gate)
            {
                if (DateTime.UtcNow < pausedUntil || answers < 1) return;
                long now = NowMs();
                if (!peers.Values.Any(p => p.RelayMs != 0 && !p.Echoed && !Directly(p) && now - p.OwedSince >= EchoMs && now - p.RelayMsAt < 60000)) return; // (who was silent for longer may be gone)
                answers--; // from the same allowance as answers to newcomers
            }
            string msg = "ECHO|" + Id + "|" + Clean(Name) + "|" + NowS();
            msg += "|" + Echoes(msg);
            lock (gate) foreach (var p in peers.Values) if (p.RelayMs != 0) p.Echoed = true; // even if one didn't fit: never again and again
            Publish(msg, r, 0);
        }

        void SendHi(Peer peer, IPEndPoint ep, Room r)
        {
            long echo;
            // their clock when they sent, plus how long it has been waiting here
            lock (gate) { echo = peer.TheirMs == 0 ? 0 : peer.TheirMs + NowMs() - peer.TheirMsAt; peer.LastHiMs = NowMs(); }
            Send("HI|" + Id + "|" + Clean(Name) + "|" + NowMs() + "|" + echo + "|" + seq + "|" + MatchText() + "|" + NowS() + "|" + TotalText(), ep, r);
        }

        void Send(string text, IPEndPoint ep, Room r)
        {
            if (ep == null || r == null || !running) return;
            byte[] box = r.Seal(Encoding.UTF8.GetBytes(text));
            byte[] pkt = new byte[box.Length + 3];
            pkt[0] = (byte)'T'; pkt[1] = (byte)'S'; pkt[2] = (byte)'1';
            Buffer.BlockCopy(box, 0, pkt, 3, box.Length);
            SendOut(pkt, ep);
        }

        void Publish(string text, Room r, int waitMs)
        {
            if (r == null) return;
            string payload = Convert.ToBase64String(r.Seal(Encoding.UTF8.GetBytes(text)));
            if (RelayBase == "memory") { MemoryRelay.Publish(r.Topic, payload); return; }
            // a new match that couldn't be sent goes along with "I'm here" as soon as that works
            bool presence = text.StartsWith("HERE|") || text.StartsWith("ALSO|") || text.StartsWith("RESET|");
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
                    req.UserAgent = Agent;
                    req.Timeout = 8000;
                    byte[] body = Encoding.UTF8.GetBytes(payload);
                    req.ContentLength = body.Length;
                    using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                    using (req.GetResponse()) { }
                    if (presence) lock (gate) { misses = 0; againAt = DateTime.MinValue; }
                }
                catch (WebException ex)
                {
                    var a = ex.Response as HttpWebResponse;
                    bool tooMany = a != null && (int)a.StatusCode == 429;
                    if (a != null) a.Close();
                    if (tooMany) Pause(presence); else NotSent(presence, r);
                }
                catch (Exception) { NotSent(presence, r); }
                finally { done.Set(); }
            });
            if (waitMs > 0) done.WaitOne(waitMs);
        }

        /// Without "I'm here" nobody would know about us, so that one is said again later.
        void NotSent(bool presence, Room r)
        {
            if (presence)
                lock (gate) if (room == r) againAt = DateTime.UtcNow.AddMilliseconds(Math.Min(300000.0, AgainMs * Math.Pow(2, Math.Min(misses++, 10))));
            Say("The relay can't be reached right now.");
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
                q.UserAgent = Agent;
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
            var heard = DateTime.MinValue;
            while (Now(mine))
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(RelayBase + "/" + r.Topic + "/json" + (since != null ? "?since=" + since : ""));
                    req.UserAgent = Agent;
                    req.AllowAutoRedirect = false;
                    req.Timeout = 15000;
                    req.ReadWriteTimeout = 120000; // the relay sends a keepalive about every 45 s
                    subReq = req;
                    using (var resp = req.GetResponse())
                    using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        if (fails > 0 && (DateTime.UtcNow - heard).TotalMilliseconds > AwayMs) Reappear(mine);
                        fails = 0;
                        heard = DateTime.UtcNow;
                        subReady.Set();
                        if (since == null) since = NowS().ToString();
                        string line;
                        while (Now(mine) && (line = rd.ReadLine()) != null && Now(mine))
                        {
                            heard = DateTime.UtcNow;
                            Dictionary<string, object> m;
                            try { m = Json.Deserialize<Dictionary<string, object>>(line); }
                            catch { continue; }
                            object ev, msg, id, att;
                            string file = null;
                            if (m == null || !m.TryGetValue("event", out ev) || (ev as string) != "message") continue;
                            if (m.TryGetValue("id", out id) && id is string) since = (string)id; // after a reconnect, nothing is missed
                            if (m.TryGetValue("message", out msg)) {
                                if (m.TryGetValue("attachment", out att) && att is Dictionary<string, object> && ((Dictionary<string, object>)att).ContainsKey("url")) file = ((Dictionary<string, object>)att)["url"] as string;
                                FromRelay(r.Topic, msg as string, file);
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    if (!Now(mine)) return;
                    fails++;
                    if (fails == 1 || fails % 10 == 0) Say("The relay can't be reached. Trying again.");
                    Thread.Sleep(Math.Min(30000, 2000 * fails));
                }
            }
        }

        void Say(string s) { var h = Info; if (h != null) h(s); }
        static void Fire(Action a) { if (a != null) a(); }

        const int Apart = 300; // so many seconds PCs' clocks may differ

        public static bool Fresh(string t, long now)
        {
            long v;
            return long.TryParse(t, out v) && Math.Abs(now - v) <= Apart;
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
}

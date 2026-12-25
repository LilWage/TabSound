// Pictures that move go from PC to PC only, never over the relay: they are too large for that. Whoever wants one asks
// its owner for pieces, some at a time, and again for those that got lost. The owner only answers. Both keep it slow
// enough that a game goes on undisturbed: when pieces get lost or begin to take longer, fewer are asked for. Friends
// without a direct connection see the small picture, which stands still.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

namespace PartySoundboard
{
    public partial class Net
    {
        /// A file that is coming in, in pieces.
        class Pull
        {
            public SoundRef Sound;
            public string Owner;
            public byte[] Data;
            public long[] Asked;      // for each piece when we asked for it, Here once it came, 0 before
            public bool[] Again;      // asked for more than once: then nobody can say how long it took
            public int First, Left;   // the first one that isn't here; how many aren't
            public long Began, Heard; // when it began, and when the last one came
            public double Speed = 100, Due; // pieces a second; and how many may be asked for now
            // since `Since`: how many we asked for, had to ask for again and got at once, and how long those took
            public long Since, Took;
            public int Sent, Lost, Came;
            public long Best = long.MaxValue; // the least one ever took
        }

        const int Piece = 660;       // bytes: with everything around it one message stays below MaxMessage
        const int Here = -1, Pulls = 2, Together = 16; // files at a time; pieces in one request
        const int SilentMs = 20000, LongestMs = 600000; // no piece for so long, or not done by then: something is wrong
        public int PiecesASecond = 500; // the most we send, to all friends together: 330 KB
        public int PullsAnHour = 60; // friends could change theirs all the time
        public Func<bool> Lose;      // for the checks: true if this piece gets lost on the way
        readonly Dictionary<string, Pull> pulls = new Dictionary<string, Pull>();
        readonly Queue<DateTime> pulled = new Queue<DateTime>();
        bool pulling;
        double pieces = Together;
        long piecesAt;
        byte[] giving; // our own one that moves, once it is certain that it is the one we announced
        string givingHash = "";

        /// Call it inside `gate`: begins to fetch it if its owner is connected directly and there is room for it. If not,
        /// that is tried again later.
        void Begin(Wish w)
        {
            var t = DateTime.UtcNow;
            if (pulls.ContainsKey(w.Sound.Hash) || pulls.Count >= Pulls) return;
            var o = peers.Values.Where(p => Has(p, w.Sound) && Directly(p)).OrderByDescending(p => p.Id == w.Owner).FirstOrDefault();
            if (o == null) return;
            while (pulled.Count > 0 && (t - pulled.Peek()).TotalHours >= 1) pulled.Dequeue();
            if (pulled.Count >= PullsAnHour) return;
            pulled.Enqueue(t);
            int n = (w.Sound.Size + Piece - 1) / Piece;
            long now = NowMs();
            w.Owner = o.Id;
            w.Tries++;
            w.Next = t.AddMilliseconds(RetryMs);
            pulls[w.Sound.Hash] = new Pull { Sound = w.Sound, Owner = o.Id, Data = new byte[w.Sound.Size], Asked = new long[n], Again = new bool[n], Left = n, Began = now, Heard = now, Since = now };
            if (pulling) return;
            pulling = true;
            var thread = new Thread(PullLoop) { IsBackground = true, Name = "pictures" };
            thread.Start();
        }

        void PullLoop()
        {
            long before = NowMs();
            while (true)
            {
                Thread.Sleep(30);
                var asks = new List<KeyValuePair<IPEndPoint, string>>();
                Room r;
                lock (gate)
                {
                    r = room;
                    long now = NowMs();
                    foreach (var x in pulls.Values.ToArray())
                    {
                        Peer o;
                        string hash = x.Sound.Hash;
                        // no longer wanted; or its owner is gone or silent, or has another picture: AskForFiles sees to that
                        if (!wishes.ContainsKey(hash) || !peers.TryGetValue(x.Owner, out o) || !Has(o, x.Sound) || now - x.Heard > SilentMs || now - x.Began > LongestMs) { pulls.Remove(hash); continue; }
                        if (!Directly(o)) continue; // perhaps it is back in a moment
                        var list = Next(x, now, now - before, Math.Max(400, 4 * o.Rtt));
                        for (int i = 0; i < list.Count; i += Together)
                            asks.Add(new KeyValuePair<IPEndPoint, string>(o.Direct, hash + "|" + string.Join(",", list.Skip(i).Take(Together))));
                    }
                    before = now;
                    if (pulls.Count == 0 || !running) { pulling = false; return; }
                }
                foreach (var a in asks) Send("GET|" + Id + "|" + Clean(Name) + "|" + NowS() + "|" + a.Value, a.Key, r);
            }
        }

        /// Call it inside `gate`: which pieces to ask for now. One that didn't come within `wait` got lost.
        static List<int> Next(Pull x, long now, long since, int wait)
        {
            if (now - x.Since >= 500)
            {
                // more and more, until many get lost or the way is so full that they have to wait
                bool full = x.Lost * 5 > x.Sent || (x.Came > 0 && x.Took / x.Came - x.Best > 80);
                if (x.Sent > 0) x.Speed = full ? Math.Max(50, x.Speed * .6) : Math.Min(500, x.Speed + 60);
                x.Since = now;
                x.Took = x.Sent = x.Lost = x.Came = 0;
            }
            x.Due = Math.Min(x.Due + x.Speed * Math.Min(since, 200) / 1000, 100);
            var list = new List<int>();
            while (x.First < x.Asked.Length && x.Asked[x.First] == Here) x.First++;
            for (int i = x.First; i < x.Asked.Length && x.Due >= 1; i++)
            {
                if (x.Asked[i] == Here || (x.Asked[i] != 0 && now - x.Asked[i] <= wait)) continue;
                if (x.Asked[i] != 0) { x.Lost++; x.Again[i] = true; }
                x.Asked[i] = now;
                x.Sent++;
                x.Due--;
                list.Add(i);
            }
            return list;
        }

        /// A friend wants pieces of our picture. Only that one can be had like this, and only over the direct connection.
        void OnGet(string[] p, IPEndPoint from, Room r)
        {
            if (from == null || p.Length < 6 || !Fresh(p[3], NowS())) return;
            string hash = p[4];
            Peer o;
            lock (gate)
            {
                if (large == null || large.Hash != hash || !Picture.Moves(large) || !peers.TryGetValue(p[1], out o) || !Directly(o) || !from.Equals(o.Direct)) return;
            }
            byte[] data = giving;
            if (givingHash != hash)
            {
                data = ReadMine == null ? null : ReadMine(hash);
                if (data == null || SoundFormat.Hash(data) != hash) return;
                giving = data;
                givingHash = hash;
            }
            foreach (string one in p[5].Split(',').Take(Together))
            {
                int i;
                if (!int.TryParse(one, out i) || i < 0 || i > (data.Length - 1) / Piece) continue;
                lock (gate)
                {
                    long now = NowMs();
                    pieces = Math.Min(PiecesASecond / 5.0, pieces + (now - piecesAt) * PiecesASecond / 1000.0);
                    piecesAt = now;
                    if (pieces < 1) return; // they ask again
                    // all of it, also if they have to begin anew, but not again and again
                    if (o.GivenHash != hash || now - o.GivenSince > 3600000) { o.GivenHash = hash; o.GivenSince = now; o.Given = 0; }
                    if (o.Given > 4 * (data.Length / Piece + 1)) return;
                    o.Given++;
                    pieces--;
                }
                if (Lose != null && Lose()) continue;
                Send("BIT|" + Id + "|" + hash + "|" + i + "|" + Convert.ToBase64String(data, i * Piece, Math.Min(Piece, data.Length - i * Piece)), from, r);
            }
        }

        /// A piece we asked for.
        void OnBit(string[] p, IPEndPoint from, Room r)
        {
            int i;
            if (from == null || p.Length != 5 || !int.TryParse(p[3], out i)) return;
            Pull x;
            lock (gate)
            {
                Peer o;
                if (!pulls.TryGetValue(p[2], out x) || x.Owner != p[1] || !peers.TryGetValue(p[1], out o) || !from.Equals(o.Direct)) return;
                if (i < 0 || i >= x.Asked.Length || x.Asked[i] <= 0) return; // not asked for, or here already
                byte[] b;
                try { b = Convert.FromBase64String(p[4]); }
                catch (FormatException) { return; }
                if (b.Length != Math.Min(Piece, x.Data.Length - i * Piece)) return;
                Buffer.BlockCopy(b, 0, x.Data, i * Piece, b.Length);
                long took = NowMs() - x.Asked[i];
                x.Asked[i] = Here;
                x.Heard = NowMs();
                if (!x.Again[i]) { x.Best = Math.Min(x.Best, took); x.Took += took; x.Came++; }
                if (--x.Left > 0) return;
                pulls.Remove(p[2]);
                Wish w;
                if (wishes.TryGetValue(p[2], out w)) w.Loading = true; // not again while it is looked at
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Complete(x, r); }
                catch (Exception ex) { Say("Error: " + ex.Message); }
                Wish w;
                lock (gate) if (room == r && wishes.TryGetValue(x.Sound.Hash, out w)) w.Loading = false; // it wasn't the right one
            });
        }

        void Complete(Pull x, Room r)
        {
            // someone else in the room could have sent a piece: then it isn't what was announced, and is fetched again
            if (SoundFormat.Hash(x.Data) != x.Sound.Hash || !Picture.Good(x.Sound, x.Data)) return;
            lock (gate) if (room != r || !wishes.ContainsKey(x.Sound.Hash)) return; // left the room meanwhile
            var h = Arrived;
            if (h != null) h(x.Sound, x.Data);
            lock (gate) if (room == r) wishes.Remove(x.Sound.Hash); // only now, or the window could want it again before it has it
            Fire(Changed);
        }
    }
}

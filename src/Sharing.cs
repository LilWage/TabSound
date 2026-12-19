// Getting sounds from friends. Everyone tells the room which sounds they have on their keys. If someone accepts
// one, its owner puts the file on the relay, encrypted with the room's key, and whoever accepted it fetches it.
// Nothing is fetched that wasn't accepted, and nothing is kept that isn't exactly the sound that was announced.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

namespace PartySoundboard
{
    /// The sounds one friend has.
    public class Offer
    {
        public string Id, Name;
        public SoundRef[] Sounds;
    }

    public partial class Net
    {
        class Wish
        {
            public SoundRef Sound;
            public string Owner;
            public int Tries;
            public DateTime Next;
            public bool Loading, Lost;
        }

        class Link { public string Url; public DateTime Until, Since = DateTime.UtcNow; }

        readonly Dictionary<string, Wish> wishes = new Dictionary<string, Wish>();
        readonly Dictionary<string, Link> links = new Dictionary<string, Link>();    // where friends' files are
        readonly Dictionary<string, Link> uploads = new Dictionary<string, Link>();  // where ours are
        readonly Dictionary<string, DateTime> served = new Dictionary<string, DateTime>();
        readonly HashSet<string> uploading = new HashSet<string>();
        SoundRef[] mine = new SoundRef[0];
        DateTime mineChanged = DateTime.MinValue;
        public int RetryMs = 25000, ForgetAge = 60; // seconds before a file is sent anew because someone couldn't get it

        /// A file that was accepted is here; null if it couldn't be had.
        public event Action<SoundRef, byte[]> Arrived;
        /// The bytes of one of our own sounds.
        public Func<string, byte[]> ReadMine;

        /// The sounds on this PC's keys, for friends to accept.
        public void SetMine(IEnumerable<SoundRef> sounds)
        {
            var a = sounds.Where(x => x != null).GroupBy(x => x.Hash).Select(x => x.First()).Take(12).ToArray();
            lock (gate)
            {
                if (SoundRef.PackAll(a) == SoundRef.PackAll(mine)) return;
                mine = a;
                mineChanged = DateTime.UtcNow; // told in one go when the changes have settled
            }
        }

        public List<Offer> Shared()
        {
            lock (gate)
                return peers.Values.Where(p => p.Sounds.Length > 0).Select(p => new Offer { Id = p.Id, Name = p.Name, Sounds = p.Sounds }).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id).ToList();
        }

        public int Waiting { get { lock (gate) return wishes.Count; } }
        public bool IsWaiting(string hash) { lock (gate) return wishes.ContainsKey(hash); }

        /// "Accept".
        public void Want(SoundRef s, string owner)
        {
            lock (gate)
            {
                if (wishes.ContainsKey(s.Hash) || wishes.Count >= 64) return;
                wishes[s.Hash] = new Wish { Sound = s, Owner = owner, Next = DateTime.UtcNow };
            }
            ThreadPool.QueueUserWorkItem(_ => { try { AskForFiles(); } catch (Exception ex) { Say("Error: " + ex.Message); } });
        }

        void ForgetFiles()
        {
            lock (gate) { wishes.Clear(); links.Clear(); uploads.Clear(); served.Clear(); }
        }

        /// Asks for what was accepted and isn't here yet. Called often.
        void AskForFiles()
        {
            var r = room;
            if (r == null) return;
            var ask = new Dictionary<string, List<string>>(); // owner, or owner + "!" for files that were lost
            var failed = new List<SoundRef>();
            var fetch = new List<KeyValuePair<Wish, string>>();
            var t = DateTime.UtcNow;
            lock (gate)
            {
                foreach (var w in wishes.Values.ToArray())
                {
                    if (w.Loading || t < w.Next) continue;
                    Link l;
                    if (links.TryGetValue(w.Sound.Hash, out l) && l.Until > t)
                    {
                        w.Loading = true;
                        fetch.Add(new KeyValuePair<Wish, string>(w, l.Url));
                        continue;
                    }
                    if (w.Tries >= 5) // longer than a slow upload may take
                    {
                        wishes.Remove(w.Sound.Hash);
                        failed.Add(w.Sound);
                        continue;
                    }
                    if (!peers.ContainsKey(w.Owner) || !peers[w.Owner].Sounds.Any(x => x.Hash == w.Sound.Hash))
                    {
                        var other = peers.Values.FirstOrDefault(p => p.Sounds.Any(x => x.Hash == w.Sound.Hash));
                        if (other != null) w.Owner = other.Id;
                    }
                    w.Tries++;
                    w.Next = t.AddMilliseconds(RetryMs);
                    string to = w.Owner + (w.Lost ? "!" : "");
                    if (!ask.ContainsKey(to)) ask[to] = new List<string>();
                    ask[to].Add(w.Sound.Hash);
                }
            }
            foreach (var f in fetch) Fetch(f.Key, f.Value, r);
            foreach (var a in ask)
                for (int i = 0; i < a.Value.Count; i += 16)
                    SendTo(a.Key.TrimEnd('!'), "WANT|" + Id + "|" + Clean(Name) + "|" + NowS() + "|" + a.Key.TrimEnd('!') + "|" + string.Join(",", a.Value.Skip(i).Take(16)) + (a.Key.EndsWith("!") ? "|lost" : ""), r);
            foreach (var s in failed) { var h = Arrived; if (h != null) h(s, null); }
            if (failed.Count > 0) Fire(Changed);
        }

        void SendTo(string id, string msg, Room r)
        {
            IPEndPoint ep = null;
            lock (gate)
            {
                Peer p;
                if (peers.TryGetValue(id, out p) && p.Direct != null && Alive(p) && !NoDirect) ep = p.Direct;
            }
            if (ep != null) { Send(msg, ep, r); Send(msg, ep, r); }
            else Publish(msg, r, 0);
        }

        /// A friend accepted some of our sounds.
        void OnWant(string[] p, Room r)
        {
            if (p.Length < 6 || !Fresh(p[3], NowS()) || p[4] != Id) return;
            foreach (string hash in p[5].Split(',').Take(16).Distinct())
            {
                string h = hash, again = null;
                lock (gate)
                {
                    if (!SoundRef.IsHash(h) || !mine.Any(x => x.Hash == h)) continue;
                    DateTime last;
                    if (served.TryGetValue(h, out last) && (DateTime.UtcNow - last).TotalMilliseconds < RetryMs / 5) continue; // the same request, or several at once
                    served[h] = DateTime.UtcNow;
                    Link l;
                    if (p.Length > 6 && p[6] == "lost" && uploads.TryGetValue(h, out l) && (DateTime.UtcNow - l.Since).TotalSeconds >= ForgetAge) uploads.Remove(h);
                    if (uploads.TryGetValue(h, out l) && l.Until > DateTime.UtcNow.AddMinutes(10)) again = l.Url;
                    else if (!uploading.Add(h)) continue;
                }
                if (again != null) Publish("FILE|" + Id + "|" + Clean(Name) + "|" + NowS() + "|" + h + "|" + again.Substring(again.LastIndexOf('/') + 1), r, 0);
                else ThreadPool.QueueUserWorkItem(_ => Upload(h, r));
            }
        }

        void Upload(string hash, Room r)
        {
            try
            {
                byte[] data = ReadMine == null ? null : ReadMine(hash);
                if (data == null || SoundFormat.Hash(data) != hash)
                {
                    string title;
                    lock (gate) title = mine.Where(x => x.Hash == hash).Select(x => x.Title).FirstOrDefault() ?? "A sound";
                    Say(title + " was changed or deleted. Choose it again.");
                    return;
                }
                byte[] box = r.Seal(data);
                string note = Convert.ToBase64String(r.Seal(Encoding.UTF8.GetBytes("FILE|" + Id + "|" + Clean(Name) + "|" + NowS() + "|" + hash)));
                string url;
                var until = DateTime.UtcNow.AddMinutes(170); // the relay deletes files after three hours
                if (RelayBase == "memory")
                {
                    url = MemoryRelay.Upload(box);
                    MemoryRelay.Publish(r.Topic, note, url);
                }
                else
                {
                    lock (gate) if (DateTime.UtcNow < pausedUntil) return;
                    var q = (HttpWebRequest)WebRequest.Create(RelayBase + "/" + r.Topic);
                    q.Method = "PUT";
                    q.AllowAutoRedirect = false;
                    q.UserAgent = Agent;
                    q.Timeout = q.ReadWriteTimeout = 90000;
                    q.Headers["X-Filename"] = "s.bin";
                    q.Headers["X-Message"] = note;
                    q.ContentType = "application/octet-stream";
                    q.ContentLength = box.Length;
                    using (var s = q.GetRequestStream()) s.Write(box, 0, box.Length);
                    using (var a = q.GetResponse())
                    using (var rd = new StreamReader(a.GetResponseStream(), Encoding.UTF8))
                    {
                        var m = Json.Deserialize<Dictionary<string, object>>(rd.ReadToEnd());
                        url = ((Dictionary<string, object>)m["attachment"])["url"] as string;
                    }
                    if (!IsFile(url)) return;
                }
                lock (gate) if (room == r) uploads[hash] = new Link { Url = url, Until = until };
            }
            catch (WebException ex)
            {
                var a = ex.Response as HttpWebResponse;
                int code = a == null ? 0 : (int)a.StatusCode;
                if (a != null) a.Close();
                if (code == 429) Pause(false);
                else if (code == 413) Say("The relay takes no more files for now. Try again later.");
                else Say("A sound couldn't be sent: " + ex.Message);
            }
            catch (Exception ex) { Say("A sound couldn't be sent: " + ex.Message); }
            finally { lock (gate) uploading.Remove(hash); }
        }

        /// Only files on the relay itself, never any other address someone might send.
        public bool IsFile(string url)
        {
            string start = RelayBase + "/file/";
            if (url == null || !url.StartsWith(start, StringComparison.Ordinal)) return false;
            string name = url.Substring(start.Length);
            return name.Length >= 4 && name.Length <= 60 && name.IndexOf("..", StringComparison.Ordinal) < 0 && name.All(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-');
        }

        void OnFile(string[] p, string attachment)
        {
            if (p.Length < 5 || !Fresh(p[3], NowS()) || !SoundRef.IsHash(p[4])) return;
            string url = attachment ?? (p.Length > 5 ? RelayBase + "/file/" + p[5] : null);
            if (!IsFile(url)) return;
            lock (gate)
            {
                if (links.Count > 200) links.Clear();
                links[p[4]] = new Link { Url = url, Until = DateTime.UtcNow.AddMinutes(attachment != null ? 165 : 8) };
                Wish w;
                if (!wishes.TryGetValue(p[4], out w)) return;
                w.Next = DateTime.UtcNow;
            }
            AskForFiles();
        }

        void Fetch(Wish w, string url, Room r)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                byte[] data = null;
                try
                {
                    byte[] box = RelayBase == "memory" ? MemoryRelay.Download(url) : Download(url);
                    data = r.Open(box);
                }
                catch { }
                bool good = data != null && data.Length == w.Sound.Size && SoundFormat.Hash(data) == w.Sound.Hash && SoundFormat.Of(data) == w.Sound.Ext;
                lock (gate)
                {
                    Wish now;
                    if (room != r || !wishes.TryGetValue(w.Sound.Hash, out now) || now != w) return; // left the room meanwhile
                    if (good) wishes.Remove(w.Sound.Hash);
                    else
                    {
                        links.Remove(w.Sound.Hash); // not what was promised: ask the owner again
                        w.Loading = false;
                        w.Lost = true;
                        w.Next = DateTime.UtcNow;
                    }
                }
                if (!good) return;
                var h = Arrived;
                if (h != null) h(w.Sound, data);
                Fire(Changed);
            });
        }

        static byte[] Download(string url)
        {
            const int max = SoundFormat.MaxSize + 1024;
            var q = (HttpWebRequest)WebRequest.Create(url);
            q.AllowAutoRedirect = false;
            q.UserAgent = Agent;
            q.Timeout = q.ReadWriteTimeout = 60000;
            using (var a = (HttpWebResponse)q.GetResponse())
            using (var s = a.GetResponseStream())
            {
                if (a.StatusCode != HttpStatusCode.OK) return null;
                var m = new MemoryStream();
                var b = new byte[65536];
                int n;
                while ((n = s.Read(b, 0, b.Length)) > 0)
                {
                    m.Write(b, 0, n);
                    if (m.Length > max) return null;
                }
                return m.ToArray();
            }
        }
    }
}

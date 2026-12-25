// How often everyone had pressed when a match ended or the totals were set to 0. Each PC notes that down for itself, in
// a text file next to the settings, and the Room page shows it as "Past matches".
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace PartySoundboard
{
    public class Score { public string Name; public int Presses; }

    /// What one counter showed for everyone in the room, just before it went back to 0.
    public class Result
    {
        public DateTime When = DateTime.UtcNow;
        public bool Total;      // the totals; otherwise a match
        public string By = "";  // who set it to 0, if that is known
        public Score[] Scores = new Score[0];

        public int Sum { get { return Scores.Sum(s => s.Presses); } }

        /// The most first.
        public static Score[] Sorted(IEnumerable<Score> all) { return all.OrderByDescending(s => s.Presses).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToArray(); }

        const string Form = "yyyy-MM-dd HH:mm:ss";

        /// One line: when, what, by whom, and then names and numbers. (No name can have a | in it.)
        public string Save()
        {
            return When.ToString(Form, CultureInfo.InvariantCulture) + "|" + (Total ? "total" : "match") + "|" + By + string.Concat(Scores.Select(s => "|" + s.Name + "|" + s.Presses));
        }

        /// Null if it isn't such a line.
        public static Result Load(string line)
        {
            string[] p = (line ?? "").Split('|');
            DateTime when;
            if (p.Length < 5 || p.Length % 2 == 0 || p.Length > 3 + 2 * 64 || (p[1] != "match" && p[1] != "total")
                || !DateTime.TryParseExact(p[0], Form, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out when)) return null;
            var scores = new List<Score>();
            for (int i = 3; i < p.Length; i += 2)
            {
                int n;
                if (!int.TryParse(p[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out n) || n > 999999) return null;
                scores.Add(new Score { Name = Net.Clean(p[i]), Presses = n });
            }
            return new Result { When = when, Total = p[1] == "total", By = p[2] == "" ? "" : Net.Clean(p[2]), Scores = Sorted(scores) };
        }
    }

    /// The last results, the newest first.
    public class History
    {
        public const int Most = 200;
        readonly string file;
        readonly List<Result> all = new List<Result>();
        readonly bool unread; // it is there but couldn't be read: then it isn't written over either

        public History(string folder)
        {
            file = Path.Combine(folder, "history.txt");
            try { if (File.Exists(file)) all.AddRange(File.ReadAllLines(file).Select(Result.Load).Where(r => r != null).Reverse().Take(Most)); }
            catch (Exception) { unread = true; }
        }

        public int Count { get { return all.Count; } }
        public Result this[int i] { get { return all[i]; } }

        /// False if it couldn't be saved; it still shows until PartySoundboard is closed. A counter nobody had pressed for
        /// isn't worth a line, nor one that ran for less than five seconds: somebody could push all others out with those.
        public bool Add(Result r)
        {
            if (r.Sum == 0) return true;
            var last = all.FirstOrDefault(x => x.Total == r.Total);
            if (last != null && Math.Abs((r.When - last.When).TotalSeconds) < 5) return true;
            all.Insert(0, r);
            if (all.Count > Most) all.RemoveAt(all.Count - 1);
            if (unread) return false;
            try
            {
                Album.Write(file, Encoding.UTF8.GetBytes(string.Concat(Enumerable.Reverse(all).Select(x => x.Save() + "\r\n"))));
                return true;
            }
            catch (Exception) { return false; }
        }
    }

    /// The results as a list: when, what, who had how many, and all of them together.
    public class PastMatches : Control
    {
        public const int Row = 32;
        static readonly Font body = Look.Body(9.75f), bold = Look.Bold(9.75f), small = Look.Body(9f);
        readonly History history;
        readonly ToolTip tip = new ToolTip();
        int top, told = -1;

        public PastMatches(History history, int x, int y, int w, int h)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.history = history;
            Location = new Point(x, y);
            Size = new Size(w, h);
            TabStop = false;
            AccessibleName = "Past matches";
            AccessibleRole = AccessibleRole.List;
        }

        int Rows { get { return Math.Max(1, Look.Units(Height) / Row); } }
        int MaxTop { get { return Math.Max(0, history.Count - Rows); } }
        public int TopRow { get { return top; } }

        /// Another one came in: the list begins with it.
        public void Renew() { top = 0; Tell(-1); Invalidate(); }

        public void ScrollBy(int n)
        {
            int t = Math.Max(0, Math.Min(MaxTop, top + n));
            if (t == top) return;
            top = t;
            Tell(-1);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ScrollBy(-Math.Sign(e.Delta)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Look.Units(Width - e.X) <= 12) ScrollBy(Look.Units(e.Y) < Look.Units(Height) / 2 ? -1 : 1); // on the bar
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = Look.Units(e.Y) / Row;
            Tell(e.Y >= 0 && i < Rows && top + i < history.Count ? top + i : -1);
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Tell(-1); }

        /// Everyone in that row, for when they don't all fit into it.
        void Tell(int i)
        {
            if (told == i) return;
            told = i;
            tip.SetToolTip(this, i < 0 ? "" : Whole(history[i]));
        }

        public static string Whole(Result r)
        {
            return (r.Total ? "Total" : "Match") + " until " + At(r.When) + (r.By == "" ? "" : ", ended by " + r.By) + "\n" + string.Join("\n", r.Scores.Select(s => s.Name + ": " + s.Presses));
        }

        static string At(DateTime utc)
        {
            var t = utc.ToLocalTime();
            return t.ToString(t.Date == DateTime.Now.Date ? "HH:mm" : "d MMM HH:mm", CultureInfo.InvariantCulture);
        }

        static string Presses(int n) { return n + (n == 1 ? " press" : " presses"); }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            if (history.Count == 0)
            {
                Look.Draw(g, "Nothing yet. Each new match puts the result of the one before here.", body, new Rectangle(4, 0, W - 8, Row), Look.Dim, Look.OneLine);
                return;
            }
            int end = W - (MaxTop > 0 ? 14 : 6);
            for (int i = 0; i < Rows && top + i < history.Count; i++)
            {
                var r = history[top + i];
                int y = i * Row, x = 146, right = end - 92;
                Look.Thin(g, Look.Edge, 4, y, end - 6, 1);
                Look.Draw(g, At(r.When), small, new Rectangle(4, y + 1, 92, Row), Look.Dim, Look.OneLine);
                Look.Draw(g, r.Total ? "Total" : "Match", body, new Rectangle(98, y + 1, 46, Row), r.Total ? Look.AccLight : Look.Fg, Look.OneLine);
                for (int k = 0; k < r.Scores.Length; k++)
                {
                    // whoever had the most stands out; who doesn't fit is only counted
                    var s = r.Scores[k];
                    var font = s.Presses == r.Scores[0].Presses ? bold : body;
                    string t = s.Name + " " + s.Presses;
                    int w = Look.Width(g, t, font), rest = r.Scores.Length - k, room = right - x - (rest > 1 ? 34 : 0);
                    if (w > room && k > 0) { Look.Draw(g, "+" + rest, small, new Rectangle(x, y + 1, 34, Row), Look.Dim, Look.OneLine); break; }
                    Look.Draw(g, t, font, new Rectangle(x, y + 1, Math.Min(w + 1, room), Row), font == bold ? Look.Head : Look.Soft, Look.OneLine);
                    x += Math.Min(w, room) + 14;
                }
                Look.Draw(g, Presses(r.Sum), small, new Rectangle(end - 88, y + 1, 88, Row), Look.Dim, Look.OneLine | TextFormatFlags.Right);
            }
            if (MaxTop == 0) return;
            int area = H - 6, h = Math.Max(16, area * Rows / history.Count);
            Look.Fill(g, Look.Stroke, new RectangleF(W - 6, 3 + (area - h) * top / MaxTop, 4, h), 2);
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Told(this); }

        /// For screen readers: a list with one item for each result.
        class Told : ControlAccessibleObject
        {
            readonly PastMatches list;
            public Told(PastMatches l) : base(l) { list = l; }
            public override AccessibleRole Role { get { return AccessibleRole.List; } }
            public override int GetChildCount() { return list.history.Count; }
            public override AccessibleObject GetChild(int i) { return i >= 0 && i < list.history.Count ? new Item(this, i) : null; }

            class Item : AccessibleObject
            {
                readonly Told parent;
                readonly int i;
                public Item(Told parent, int i) { this.parent = parent; this.i = i; }
                public override AccessibleObject Parent { get { return parent; } }
                public override AccessibleRole Role { get { return AccessibleRole.ListItem; } }
                bool Shown { get { var l = parent.list; return i >= l.top && i < l.top + l.Rows; } }
                public override AccessibleStates State { get { return AccessibleStates.ReadOnly | (Shown ? 0 : AccessibleStates.Invisible | AccessibleStates.Offscreen); } }
                public override string Name { get { var h = parent.list.history; return i < h.Count ? Whole(h[i]).Replace("\n", ", ") : ""; } }
                public override Rectangle Bounds { get { var l = parent.list; return Shown ? l.RectangleToScreen(new Rectangle(0, Look.Px((i - l.top) * Row), l.Width, Look.Px(Row))) : Rectangle.Empty; } }
            }
        }
    }
}

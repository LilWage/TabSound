// The parts of the Room page that only show things: the numbers at the top, what was played lately, the picture
// before one is in a room, and the bar while a sound arrives.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace PartySoundboard
{
    /// Three numbers side by side, each with what it counts and a quieter line under that.
    public class Stats : Control
    {
        static readonly Font big = Look.Bold(16.5f), body = Look.Body(9.75f);
        readonly string[] numbers = { "", "", "" }, labels = { "", "", "" };
        readonly string[][] details = { new string[0], new string[0], new string[0] };
        readonly Color[][] colours = { new Color[0], new Color[0], new Color[0] };

        public Stats(int x, int y, int w, int h)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Location = new Point(x, y);
            Size = new Size(w, h);
            BackColor = Look.Card;
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
        }

        /// The quieter line can have parts in different colours, like "3 direct · 1 via relay".
        public void Set(int i, string number, string label, string[] detail, Color[] colour)
        {
            if (numbers[i] == number && labels[i] == label && details[i].SequenceEqual(detail) && colours[i].SequenceEqual(colour)) return;
            numbers[i] = number;
            labels[i] = label;
            details[i] = detail;
            colours[i] = colour;
            AccessibleName = string.Join(". ", Enumerable.Range(0, 3).Select(k => numbers[k] + " " + labels[k] + ", " + string.Concat(details[k])));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(Parent != null ? Parent.BackColor : Look.Bg);
            Look.Fill(g, BackColor, new RectangleF(0, 0, W, H), Look.CardRadius);
            int col = W / 3;
            for (int i = 1; i < 3; i++) Look.Thin(g, Look.Edge, i * col, 12, 1, H - 24);
            for (int i = 0; i < 3; i++)
            {
                int x = i * col + 16, nw = Look.Width(g, numbers[i], big);
                Look.Draw(g, numbers[i], big, new Rectangle(x, 0, nw + 2, H - 2), Look.Head, Look.OneLine);
                int tx = x + nw + 10, room = (i + 1) * col - 12 - tx;
                Look.Draw(g, labels[i], body, new Rectangle(tx, H / 2 - 20, room, 20), Look.Fg, Look.OneLine);
                int dx = tx;
                for (int k = 0; k < details[i].Length && dx < tx + room; k++)
                {
                    int w = Look.Width(g, details[i][k], body);
                    Look.Draw(g, details[i][k], body, new Rectangle(dx, H / 2, Math.Min(w + 1, tx + room - dx), 20), colours[i][k], Look.OneLine);
                    dx += w + 4;
                }
            }
        }
    }

    /// What was played lately, the newest at the top: who, which sound, with which key and when.
    public class Feed : Control
    {
        public const int Row = 32, Most = 30;
        class Play { public string Who, What, Key, Picture; public bool Me; public DateTime When; }
        readonly List<Play> plays = new List<Play>();
        static readonly Font body = Look.Body(9.75f), bold = Look.Bold(9.75f), small = Look.Body(9f), letter = Look.Bold(8f), key = Look.Mono(8.5f, true);

        public Feed(int x, int y, int w, int h)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Location = new Point(x, y);
            Size = new Size(w, h);
            TabStop = false;
            AccessibleName = "Recent plays";
            AccessibleRole = AccessibleRole.List;
        }

        public int Count { get { return plays.Count; } }
        /// The picture with this hash, or whose own it is; null for the first letter.
        public Func<string, bool, Portrait> Pictures = (hash, me) => null;

        public void Add(string who, bool me, string what, string keyName, string picture)
        {
            plays.Insert(0, new Play { Who = who, Me = me, What = what, Key = keyName ?? "", Picture = picture ?? "", When = DateTime.Now });
            if (plays.Count > Most) plays.RemoveAt(plays.Count - 1);
            AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
            AccessibleDescription = who + " played " + what;
            Invalidate();
        }

        public void Clear() { plays.Clear(); Invalidate(); }

        static string Ago(DateTime t)
        {
            var s = (DateTime.Now - t).TotalSeconds;
            if (s < 5) return "just now";
            if (s < 60) return (int)s + " s ago";
            if (s < 3600) return (int)(s / 60) + " min ago";
            return t.ToString("HH:mm");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            if (plays.Count == 0)
            {
                Look.Draw(g, "Nothing played yet. Press Tab and it shows up here, for everyone in the room.", body, new Rectangle(4, 0, W - 8, Row), Look.Dim, Look.OneLine);
                return;
            }
            for (int i = 0; i < plays.Count && (i + 1) * Row <= H; i++)
            {
                var p = plays[i];
                int y = i * Row;
                Look.Thin(g, Look.Edge, 4, y, W - 8, 1);
                Look.Face(g, p.Who, p.Me, new RectangleF(6, y + (Row - 20) / 2f + 1, 20, 20), letter, Pictures(p.Picture, p.Me));
                int whenW = 70, keyW = p.Key == "" ? 0 : Look.Width(g, p.Key, key) + 14, right = W - whenW - 6 - (keyW > 0 ? keyW + 10 : 0);
                int x = 34;
                foreach (var part in new[] { Tuple.Create(p.Who, bold, Look.Fg), Tuple.Create("played", small, Look.Dim), Tuple.Create(p.What, body, Look.SecLight) })
                {
                    if (x >= right) break;
                    int w = Look.Width(g, part.Item1, part.Item2);
                    Look.Draw(g, part.Item1, part.Item2, new Rectangle(x, y + 1, Math.Min(w + 1, right - x), Row), part.Item3, Look.OneLine);
                    x += w + 4; // a space, the same with every font
                }
                if (keyW > 0)
                {
                    var chip = new RectangleF(right + 10.5f, y + 7.5f, keyW - 1, Row - 14);
                    Look.Fill(g, Look.Bg, chip, 6);
                    Look.Outline(g, Look.Hover, 1, chip, 6, false);
                    Look.Draw(g, p.Key, key, Rectangle.Round(chip), Look.Head, Look.OneLine | TextFormatFlags.HorizontalCenter);
                }
                Look.Draw(g, Ago(p.When), small, new Rectangle(W - whenW - 6, y + 1, whenW, Row), Look.Dim, Look.OneLine | TextFormatFlags.Right);
            }
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Told(this); }

        /// For screen readers: a list with one item for each play.
        class Told : ControlAccessibleObject
        {
            readonly Feed feed;
            public Told(Feed f) : base(f) { feed = f; }
            public override AccessibleRole Role { get { return AccessibleRole.List; } }
            public override int GetChildCount() { return feed.plays.Count; }
            public override AccessibleObject GetChild(int i) { return i >= 0 && i < feed.plays.Count ? new Item(this, i) : null; }

            class Item : AccessibleObject
            {
                readonly Told parent;
                readonly int i;
                public Item(Told parent, int i) { this.parent = parent; this.i = i; }
                public override AccessibleObject Parent { get { return parent; } }
                public override AccessibleRole Role { get { return AccessibleRole.ListItem; } }
                public override AccessibleStates State { get { return AccessibleStates.ReadOnly; } }
                public override string Name
                {
                    get
                    {
                        var all = parent.feed.plays;
                        if (i >= all.Count) return "";
                        var p = all[i];
                        return p.Who + " played " + p.What + (p.Key != "" ? " with " + p.Key : "") + ", " + Ago(p.When);
                    }
                }
                public override Rectangle Bounds { get { var f = parent.feed; return f.RectangleToScreen(new Rectangle(0, Look.Px(i * Row), f.Width, Look.Px(Row))); } }
            }
        }
    }

    /// Before one is in a room: Tab on a key cap with sound going out to friends, on the accent colour.
    public class Hero : Control
    {
        static readonly Font cap = Look.Mono(20f, false), letter = Look.Bold(11f);

        public Hero(int x, int y, int w, int h)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Location = new Point(x, y);
            Size = new Size(w, h);
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = "Tab, heard by four friends";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(Parent != null ? Parent.BackColor : Look.Bg);
            Look.Fill(g, Look.Acc, new RectangleF(0, 0, W, H), Look.CardRadius);
            float cx = W / 2f, cy = H / 2f;
            // white on a dark accent, black on a light one
            Color ink = Look.Ink;
            using (var ring = new Pen(Color.FromArgb(70, ink), 1.5f))
            {
                g.DrawEllipse(ring, cx - 150, cy - 150, 300, 300);
                g.DrawEllipse(ring, cx - 116, cy - 116, 232, 232);
            }
            using (var arc = new Pen(ink, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawArc(arc, cx - 80, cy - 80, 160, 160, 150, 60);
                g.DrawArc(arc, cx - 80, cy - 80, 160, 160, -30, 60);
                g.DrawArc(arc, cx - 112, cy - 112, 224, 224, 140, 80);
                g.DrawArc(arc, cx - 112, cy - 112, 224, 224, -40, 80);
            }
            // the key: its side, then its top
            var side = new RectangleF(cx - 56, cy - 36, 112, 76);
            Look.Fill(g, Look.Bg, side, 12);
            var top = new RectangleF(cx - 50, cy - 32, 100, 58);
            Look.Fill(g, Color.FromArgb(30, 31, 34), top, 9);
            Look.Draw(g, "Tab", cap, Rectangle.Round(top), Look.Head, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            // friends around it
            var at = new[] { Tuple.Create("Ben", -150.0), Tuple.Create("Chris", -35.0), Tuple.Create("Ann", 145.0), Tuple.Create("Dee", 40.0) };
            foreach (var f in at)
            {
                double a = f.Item2 * Math.PI / 180;
                float fx = cx + (float)(150 * Math.Cos(a)), fy = cy + (float)(150 * Math.Sin(a));
                Look.Face(g, f.Item1, f.Item1 == "Ann", new RectangleF(fx - 20, fy - 20, 40, 40), letter);
            }
        }
    }

    /// How loud the microphone is, while something is recorded.
    public class Meter : Control
    {
        double level;

        public Meter(int x, int y, int w)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Location = new Point(x, y);
            Size = new Size(w, 4);
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = "How loud the microphone is";
        }

        /// 0 to 1. It falls slowly, so short sounds can be seen too; 0 empties it at once.
        public double Level
        {
            set
            {
                double v = value <= 0 ? 0 : Math.Max(value, level * .85);
                if (v == level) return;
                level = v;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            Look.Fill(g, Look.Box, new RectangleF(0, 0, W, H), 2);
            // as the ear hears it: 50 dB from end to end
            float w = level <= 0 ? 0 : W * (float)Math.Max(0, Math.Min(1, 1 + Math.Log10(level) / 2.5));
            if (w >= H) Look.Fill(g, level > .95 ? Look.Warn : Look.GoodText, new RectangleF(0, 0, w, H), 2);
        }
    }

    /// A thin bar with a piece that moves along it: something is on its way, without knowing how far it is.
    public class Bar : Control
    {
        readonly Timer timer = new Timer { Interval = 40 };
        int step;

        public Bar(int x, int y, int w)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Location = new Point(x, y);
            Size = new Size(w, 4);
            TabStop = false;
            AccessibleRole = AccessibleRole.ProgressBar;
            AccessibleName = "Getting a sound";
            timer.Tick += (s, e) => { step = (step + 1) % 60; Invalidate(); };
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            timer.Enabled = Visible && SystemInformation.UIEffectsEnabled; // when Windows asks for less motion, it stands still
        }

        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            Look.Fill(g, Look.Box, new RectangleF(0, 0, W, H), 2);
            float w = W * .35f, x = timer.Enabled ? (W + w) * step / 60f - w : (W - w) / 2;
            var state = g.Save();
            g.SetClip(new RectangleF(0, 0, W, H));
            Look.Fill(g, Look.Acc, new RectangleF(x, 0, w, H), 2);
            g.Restore(state);
        }
    }
}

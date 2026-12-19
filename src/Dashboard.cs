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
        static readonly Font big = new Font("Segoe UI", 16.5f, FontStyle.Bold), body = Look.Body(9.75f);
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
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Look.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Look.Fill(g, BackColor, new RectangleF(0, 0, Width, Height), Look.CardRadius);
            int col = Width / 3;
            using (var line = new SolidBrush(Look.Edge))
                for (int i = 1; i < 3; i++) g.FillRectangle(line, i * col, 12, 1, Height - 24);
            for (int i = 0; i < 3; i++)
            {
                int x = i * col + 16, nw = Look.Width(g, numbers[i], big);
                TextRenderer.DrawText(g, numbers[i], big, new Rectangle(x, 0, nw + 2, Height - 2), Look.Head, Look.OneLine);
                int tx = x + nw + 10, room = (i + 1) * col - 12 - tx;
                TextRenderer.DrawText(g, labels[i], body, new Rectangle(tx, Height / 2 - 20, room, 20), Look.Fg, Look.OneLine);
                int dx = tx;
                for (int k = 0; k < details[i].Length && dx < tx + room; k++)
                {
                    int w = Look.Width(g, details[i][k], body);
                    TextRenderer.DrawText(g, details[i][k], body, new Rectangle(dx, Height / 2, Math.Min(w + 1, tx + room - dx), 20), colours[i][k], Look.OneLine);
                    dx += w + 4;
                }
            }
        }
    }

    /// What was played lately, the newest at the top: who, which sound, with which key and when.
    public class Feed : Control
    {
        public const int Row = 32, Most = 30;
        class Play { public string Who, What, Key; public bool Me; public DateTime When; }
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

        public void Add(string who, bool me, string what, string keyName)
        {
            plays.Insert(0, new Play { Who = who, Me = me, What = what, Key = keyName ?? "", When = DateTime.Now });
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
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (plays.Count == 0)
            {
                TextRenderer.DrawText(g, "Nothing played yet. Press Tab and it shows up here, for everyone in the room.", body, new Rectangle(4, 0, Width - 8, Row), Look.Dim, Look.OneLine);
                return;
            }
            using (var line = new SolidBrush(Look.Edge))
                for (int i = 0; i < plays.Count && (i + 1) * Row <= Height; i++)
                {
                    var p = plays[i];
                    int y = i * Row;
                    g.FillRectangle(line, 4, y, Width - 8, 1);
                    Look.Face(g, p.Who, p.Me, new RectangleF(6, y + (Row - 20) / 2f + 1, 20, 20), letter);
                    int whenW = 70, keyW = p.Key == "" ? 0 : Look.Width(g, p.Key, key) + 14, right = Width - whenW - 6 - (keyW > 0 ? keyW + 10 : 0);
                    int x = 34;
                    foreach (var part in new[] { Tuple.Create(p.Who, bold, Look.Fg), Tuple.Create("played", small, Look.Dim), Tuple.Create(p.What, body, Look.SecLight) })
                    {
                        if (x >= right) break;
                        int w = Look.Width(g, part.Item1, part.Item2);
                        TextRenderer.DrawText(g, part.Item1, part.Item2, new Rectangle(x, y + 1, Math.Min(w + 1, right - x), Row), part.Item3, Look.OneLine);
                        x += w + 4; // a space, the same with every font
                    }
                    if (keyW > 0)
                    {
                        var chip = new RectangleF(right + 10.5f, y + 7.5f, keyW - 1, Row - 14);
                        Look.Fill(g, Look.Bg, chip, 6);
                        Look.Outline(g, Look.Hover, 1, chip, 6, false);
                        TextRenderer.DrawText(g, p.Key, key, Rectangle.Round(chip), Look.Head, Look.OneLine | TextFormatFlags.HorizontalCenter);
                    }
                    TextRenderer.DrawText(g, Ago(p.When), small, new Rectangle(Width - whenW - 6, y + 1, whenW, Row), Look.Dim, Look.OneLine | TextFormatFlags.Right);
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
                public override Rectangle Bounds { get { var f = parent.feed; return f.RectangleToScreen(new Rectangle(0, i * Row, f.Width, Row)); } }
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
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Look.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Look.Fill(g, Look.Acc, new RectangleF(0, 0, Width, Height), Look.CardRadius);
            float cx = Width / 2f, cy = Height / 2f;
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
            TextRenderer.DrawText(g, "Tab", cap, Rectangle.Round(top), Look.Head, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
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
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Look.Fill(g, Look.Box, new RectangleF(0, 0, Width, Height), 2);
            float w = Width * .35f, x = timer.Enabled ? (Width + w) * step / 60f - w : (Width - w) / 2;
            var state = g.Save();
            g.SetClip(new RectangleF(0, 0, Width, Height));
            Look.Fill(g, Look.Acc, new RectangleF(x, 0, w, Height), 2);
            g.Restore(state);
        }
    }
}

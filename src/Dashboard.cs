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
        /// The picture under the mouse: where it is, whose, and how to get it; nothing if there is none.
        public event Action<Rectangle, string, Func<Portrait>> Over;
        static readonly Point Nowhere = new Point(-1, -1);
        Point mouse = Nowhere, left = Nowhere;

        static Rectangle FaceAt(int i) { return new Rectangle(6, i * Row + (Row - 20) / 2 + 1, 20, 20); }
        int Shown { get { return Math.Min(plays.Count, Look.Units(Height) / Row); } }
        Func<Portrait> PictureOf(Play p) { return () => Pictures(p.Picture, p.Me); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (e.Location == left) return; // Windows says so too when only something above it went away
            left = Nowhere;
            mouse = e.Location;
            Hover();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mouse = Nowhere; Hover(); }

        /// Another window is in front now: nothing shows here until the mouse really moves again.
        public void Forget() { if (mouse != Nowhere) left = mouse; mouse = Nowhere; }

        void Hover()
        {
            if (Over == null) return;
            int x = Look.Units(mouse.X), y = Look.Units(mouse.Y), i = mouse == Nowhere || x < 0 || y < 0 || x > 30 ? -1 : y / Row;
            if (i < 0 || i >= Shown) Over(Rectangle.Empty, "", null);
            else Over(FaceAt(i), plays[i].Who, PictureOf(plays[i]));
        }

        /// Draws the pictures again that move and show something else by now.
        public void Step(long then, long now)
        {
            for (int i = 0; i < Shown; i++)
            {
                var p = PictureOf(plays[i])();
                if (p != null && p.Moved(then, now)) Invalidate(Look.Px(Rectangle.Inflate(FaceAt(i), 1, 1)));
            }
        }

        /// The picture with this hash, or whose own it is; null for the first letter.
        public Func<string, bool, Portrait> Pictures = (hash, me) => null;

        public void Add(string who, bool me, string what, string keyName, string picture)
        {
            plays.Insert(0, new Play { Who = who, Me = me, What = what, Key = keyName ?? "", Picture = picture ?? "", When = DateTime.Now });
            if (plays.Count > Most) plays.RemoveAt(plays.Count - 1);
            AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
            AccessibleDescription = who + " played " + what;
            Invalidate();
            if (mouse != Nowhere) Hover(); // another one is under it now
        }

        public void Clear() { plays.Clear(); Invalidate(); if (mouse != Nowhere) Hover(); }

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
                Look.Face(g, p.Who, p.Me, FaceAt(i), letter, Pictures(p.Picture, p.Me));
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

    /// Something that shows next to what the mouse is on, over everything else in the window.
    public abstract class Bubble : Control
    {
        protected Bubble()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Look.Card;
            TabStop = false;
            Visible = false;
            AccessibleRole = AccessibleRole.Graphic;
        }

        /// At the right of that place in the window, or at its left if there is no room; `room`: how large the window is.
        protected void ShowNext(Rectangle at, int w, int h, Size room)
        {
            int x = at.Right + 8;
            if (x + w > room.Width - 8) x = at.Left - 8 - w;
            var place = new Rectangle(x, Math.Max(8, Math.Min(room.Height - 8 - h, at.Top + at.Height / 2 - h / 2)), w, h);
            if (Look.At(this) != place) Look.Put(this, place);
            if (Visible) return;
            BringToFront();
            Visible = true;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            var before = Region;
            using (var p = Look.Round(new RectangleF(0, 0, Width, Height), Look.Px(Look.CardRadius))) Region = new Region(p);
            if (before != null) before.Dispose();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; } // what is behind it gets the mouse
            base.WndProc(ref m);
        }
    }

    /// Why a friend is connected through the relay, and what helps.
    public class WhyCard : Bubble
    {
        const int W = 316, Edge = 14;
        static readonly Font head = Look.Bold(9.75f), body = Look.Body(9.75f), small = Look.Body(9f);
        string title = "", last = "";
        List<string> why = new List<string>(), help = new List<string>();

        public WhyCard() { AccessibleRole = AccessibleRole.ToolTip; }

        /// What it says about a friend: the reason, and what to do about it.
        public static string[] Explain(RelayReason r, string name)
        {
            switch (r)
            {
                case RelayReason.WeHide: return new[] { "You hide your internet address, so friends reach you only through the relay.", "To connect directly, turn that off in Settings." };
                case RelayReason.TheyHide: return new[] { name + " hides their internet address.", "Only they can change that, in their Settings." };
                case RelayReason.Trying: return new[] { "Still trying to connect directly.", "This usually takes only a few seconds." };
                case RelayReason.WeFindNothing: return new[] { "Your PC can't find out its own internet address.", "A firewall, a VPN, or a school or work network may be in the way. Turn the VPN off, and allow PartySoundboard in Windows Firewall." };
                case RelayReason.TheyFindNothing: return new[] { name + "'s PC can't find out its own internet address.", "A firewall, a VPN, or a school or work network may be in the way there." };
                case RelayReason.StrictRouter: return new[] { "Your router uses another port for every friend, so most of them can't find the way in.", "Look for \"NAT type\" in the router's settings: Open or Moderate works, Strict often doesn't." };
                case RelayReason.Blocked: return new[] { "Both PCs tried, but nothing got through directly.", "Check on both: the newest version, no VPN, and PartySoundboard allowed in Windows Firewall. Some routers never let it through." };
                default: return null;
            }
        }

        /// Whether another try can change it.
        public static bool CanTry(RelayReason r) { return r == RelayReason.WeFindNothing || r == RelayReason.TheyFindNothing || r == RelayReason.StrictRouter || r == RelayReason.Blocked; }

        public string Says { get { return title + " " + string.Join(" ", why.Concat(help)) + " " + last; } }

        public void Show(Rectangle at, string name, string reason, string advice, bool again, Size room)
        {
            title = "Why " + name + " is on the relay";
            why = Look.Wrap(reason, body, W - 2 * Edge, 9);
            help = Look.Wrap(advice, body, W - 2 * Edge, 9);
            last = again ? "Click the ? to try again." : "Sounds still work. Only GIFs stand still.";
            AccessibleName = title;
            AccessibleDescription = reason + " " + advice;
            Invalidate();
            ShowNext(at, W, 2 * Edge + 22 + (why.Count + help.Count) * Look.Pitch(body) + 6 + 8 + 18, room);
        }

        public void Away() { Visible = false; }

        protected override void OnPaint(PaintEventArgs e)
        {
            int w, h, y = Edge, line = Look.Pitch(body);
            var g = Look.Start(e, this, out w, out h);
            g.Clear(BackColor);
            Look.Outline(g, Look.Stroke, 1, new RectangleF(0.5f, 0.5f, w - 1, h - 1), Look.CardRadius, false);
            Look.Draw(g, title, head, new Rectangle(Edge, y, w - 2 * Edge, 18), Look.Head, Look.OneLine | TextFormatFlags.EndEllipsis);
            y += 22;
            foreach (string t in why) { Look.Draw(g, t, body, new Rectangle(Edge, y, w - 2 * Edge, line), Look.Fg, Look.OneLine); y += line; }
            y += 6;
            foreach (string t in help) { Look.Draw(g, t, body, new Rectangle(Edge, y, w - 2 * Edge, line), Look.Dim, Look.OneLine); y += line; }
            y += 8;
            Look.Draw(g, last, small, new Rectangle(Edge, y, w - 2 * Edge, 18), Look.AccLight, Look.OneLine);
        }
    }

    /// Somebody's picture up close, next to the small one while the mouse is on that. The mouse goes through it.
    public class Closeup : Bubble
    {
        const int W = 176, H = 206, Side = 152;
        static readonly Font body = Look.Bold(9.75f);
        Func<Portrait> who;
        Portrait shown;
        string name = "";
        Control from;

        public Closeup() { Size = new Size(W, H); }

        /// `at`: the small picture, as a place in the window; `room`: how large that is. Without a picture it goes away.
        public void Show(Control small, Rectangle at, string name, Func<Portrait> who, Size room)
        {
            if (who == null || who() == null) { if (from == small) Away(); return; }
            from = small;
            this.who = who;
            if (this.name != name || shown != who()) { this.name = name; shown = who(); Invalidate(); } // (two can have the same name)
            AccessibleName = name + "'s picture";
            ShowNext(at, W, H, room);
        }

        public void Away() { from = null; who = null; shown = null; Visible = false; }

        public void Step(long then, long now)
        {
            if (!Visible) return;
            var p = who();
            if (p == null) Away(); // removed, or friends' pictures were turned off
            else if (p != shown || p.Moved(then, now)) { shown = p; Invalidate(); } // the large one may have arrived just now
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int w, h;
            var g = Look.Start(e, this, out w, out h);
            g.Clear(BackColor);
            Look.Outline(g, Look.Stroke, 1, new RectangleF(0.5f, 0.5f, w - 1, h - 1), Look.CardRadius, false);
            var p = who == null ? null : who();
            if (p != null) p.Paint(g, new RectangleF((w - Side) / 2f, 12, Side, Side));
            Look.Draw(g, name, body, new Rectangle(8, 12 + Side + 8, w - 16, 24), Look.Head, Look.OneLine | TextFormatFlags.HorizontalCenter);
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
            timer.Enabled = Visible && Look.Moves; // when Windows asks for less motion, it stands still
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

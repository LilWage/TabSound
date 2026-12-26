// The main window, the settings, and the start of the program.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PartySoundboard
{
    public class Settings
    {
        public string Name = "", Sound = "", LastCode = "", Colours = "Blurple";
        public string Pictures = "ask"; // friends': ask, on or off
        public int Volume = 70;
        public bool TabOn = true, Hide, Tray, TrayTold;
        public string MatchKey = "";                                       // starts a new match, like "1.120"
        public readonly List<string> Made = new List<string>();            // the rooms that were made here, the last used at the end: not their codes, only the relay topics made from them
        public string[] Keys = new string[SoundsWindow.Rows];              // "1.49:airhorn (12ab34cd).mp3"
        public readonly List<string> Refused = new List<string>();         // sounds the person said No to
        string path, old;
        /// The settings are there, but couldn't be read: then they aren't overwritten either.
        public bool Unread;
        /// Called when they couldn't be saved.
        public Action Trouble;

        static string folder;

        /// Where settings and sounds are kept: next to the program, or with the user if that can't be written to (e.g. Program Files).
        public static string Folder()
        {
            string env = Environment.GetEnvironmentVariable("PARTYSOUNDBOARD_DATA");
            if (!string.IsNullOrEmpty(env)) return env;
            return folder ?? (folder = Pick(AppDomain.CurrentDomain.BaseDirectory, Path.GetDirectoryName(Roaming("PartySoundboard"))));
        }

        public static string Pick(string wish, string other)
        {
            try
            {
                string f = Path.Combine(wish, "try " + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(f, "");
                File.Delete(f);
                return wish;
            }
            catch { }
            try { Directory.CreateDirectory(other); } catch { }
            return other;
        }

        static string Roaming(string name) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), name, name + ".ini"); }

        public static Settings Load()
        {
            var s = new Settings();
            s.path = Path.Combine(Folder(), "PartySoundboard.ini");
            string from = s.path, beside = AppDomain.CurrentDomain.BaseDirectory;
            if (!File.Exists(from))
            {
                // from when it was called TabSound, or from a folder that couldn't be written to, or can't be any more
                string tab = Path.Combine(Folder(), "TabSound.ini");
                bool test = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PARTYSOUNDBOARD_DATA"));
                if (File.Exists(tab)) from = s.old = tab;
                else from = new[] { test ? "" : Path.Combine(beside, "PartySoundboard.ini"), test ? "" : Path.Combine(beside, "TabSound.ini"), Roaming("PartySoundboard"), Roaming("TabSound") }.FirstOrDefault(File.Exists);
            }
            if (from == null) return s;
            string[] lines = null;
            for (int i = 0; i < 12 && lines == null; i++)
            {
                try { lines = File.ReadAllLines(from); }
                catch { Thread.Sleep(100); } // a virus scanner or a backup has it
            }
            if (lines == null) { s.Unread = true; return s; }
            try
            {
                foreach (string line in lines)
                {
                    int eq = line.IndexOf('='), n;
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    if (k == "name") s.Name = v;
                    else if (k == "sound") s.Sound = v;
                    else if (k == "room") s.LastCode = Unprotect(v);
                    else if (k == "made") s.Made.AddRange(Unprotect(v).Split(',').Where(c => c.StartsWith("tabsound_")).Take(20));
                    else if (k == "match") s.MatchKey = v;
                    else if (k == "hide") s.Hide = v == "on";
                    else if (k == "volume") { if (int.TryParse(v, out n)) s.Volume = Math.Max(0, Math.Min(100, n)); }
                    else if (k == "tray") { s.Tray = v != "off"; s.TrayTold = v == "told"; }
                    else if (k == "tab") s.TabOn = v != "off";
                    else if (k == "colours") s.Colours = v;
                    else if (k == "pictures") s.Pictures = v == "on" || v == "off" ? v : "ask";
                    else if (k == "refused") s.Refused.AddRange(v.Split(',').Where(SoundRef.IsHash).Take(300));
                    else if (k.StartsWith("key") && int.TryParse(k.Substring(3), out n) && n >= 1 && n <= s.Keys.Length) s.Keys[n - 1] = v;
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
            var t = new StringBuilder();
            Action<string, string> add = (k, v) => t.Append(k).Append('=').Append((v ?? "").Replace("\r", "").Replace("\n", "")).Append("\r\n");
            add("name", Name);
            add("sound", Sound);
            add("room", Protect(LastCode));
            if (Made.Count > 0) add("made", Protect(string.Join(",", Made)));
            if (MatchKey != "") add("match", MatchKey);
            add("hide", Hide ? "on" : "off");
            add("volume", Volume.ToString());
            add("tray", !Tray ? "off" : TrayTold ? "told" : "on");
            add("tab", TabOn ? "on" : "off");
            add("colours", Colours);
            add("pictures", Pictures);
            for (int i = 0; i < Keys.Length; i++) if (!string.IsNullOrEmpty(Keys[i])) add("key" + (i + 1), Keys[i]);
            if (Refused.Count > 0) add("refused", string.Join(",", Refused));
            bool done = false;
            for (int i = 0; i < 5 && !done && !Unread; i++)
            {
                try { Write(path, t.ToString()); done = true; }
                catch { Thread.Sleep(50); }
            }
            if (!done) { if (Trouble != null) Trouble(); return; } // the next save tries again
            if (old == null) return;
            try { File.Delete(old); } catch { }
            old = null;
        }

        /// Never half a file, even if the PC goes off in the middle of it.
        static void Write(string path, string text)
        {
            string part = path + ".part";
            File.WriteAllText(part, text);
            if (File.Exists(path)) File.Replace(part, path, null); else File.Move(part, path);
        }
    }

    /// A slider from 0 to 100 that jumps to wherever it is pressed and follows the mouse from there.
    public class Slider : Control
    {
        const int Pad = 10; // room for the knob at both ends
        int value;
        bool drag, over;
        public Color Accent = Color.White, Line = Color.Gray, Knob = Color.White;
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
                AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            }
        }

        void MoveTo(int x) { float pad = Pad * Look.Scale; Value = (int)Math.Round((x - pad) * 100.0 / Math.Max(1, Width - 2 * pad)); }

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
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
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
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            // a line in the accent colour up to a white knob, which grows a little under the mouse
            float y = H / 2f, x = Pad + (W - 2 * Pad) * value / 100f, r = drag ? 7.5f : over ? 9 : 8;
            using (var a = new Pen(Line, 4))
            using (var b = new Pen(Accent, 4))
            using (var k = new SolidBrush(Knob))
            using (var rim = new Pen(Look.Lip, 1))
            {
                a.StartCap = a.EndCap = b.StartCap = b.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                g.DrawLine(a, Pad, y, W - Pad, y);
                if (value > 0) g.DrawLine(b, Pad, y, x, y);
                g.FillEllipse(k, x - r, y - r, 2 * r, 2 * r);
                g.DrawEllipse(rim, x - r, y - r, 2 * r, 2 * r);
            }
            if (Focused && ShowFocusCues) using (var f = new Pen(Accent, 2)) g.DrawEllipse(f, x - r - 3, y - r - 3, 2 * r + 6, 2 * r + 6);
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Told(this); }

        /// For screen readers: a slider, and where it is.
        class Told : ControlAccessibleObject
        {
            readonly Slider s;
            public Told(Slider s) : base(s) { this.s = s; }
            public override AccessibleRole Role { get { return AccessibleRole.Slider; } }
            public override string Value { get { return s.Value + "%"; } set { int v; if (int.TryParse((value ?? "").TrimEnd('%'), out v)) s.Value = v; } }
        }
    }

    /// Who is in the room, as a table: name, how they are connected, the delay, and how often they pressed. Draws
    /// itself in one go, so it never flickers; the columns stay where they are whether it scrolls or not, and it
    /// stays where it was scrolled to.
    public class FriendList : Control
    {
        public const int Row = 36, HeadRow = 24;
        // dot and name, connection, presses, the hash of the picture, presses in this match, and of friends why they are on the relay
        // (a RelayReason) and their id; or one text
        string[][] rows = new string[0][];
        int top;
        readonly Font small = Look.Body(9f), mono = Look.Mono(9.75f, false), letter = Look.Bold(8.5f);

        public FriendList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public string[][] Rows { get { return rows; } }
        /// The picture with this hash; null for the first letter.
        public Func<string, Portrait> Pictures = hash => null;
        /// The picture under the mouse: where it is, whose, and how to get it; nothing if there is none.
        public event Action<Rectangle, string, Func<Portrait>> Over;
        /// The "?" under the mouse: where it is, and whose row; null if there is none.
        public event Action<Rectangle, string[]> Why;
        public event Action<string[]> WhyClicked;
        int asked = -1; // the line with that "?"
        static readonly Point Nowhere = new Point(-1, -1);
        Point mouse = Nowhere, left = Nowhere;
        public int TopRow { get { return top; } }
        int Visible1 { get { return Math.Max(1, (Look.Units(Height) - HeadRow) / Row); } }
        int MaxTop { get { return Math.Max(0, rows.Length - Visible1); } }

        public void ShowRows(string[][] r)
        {
            if (r.Length == rows.Length && r.Zip(rows, (a, b) => a.SequenceEqual(b)).All(x => x)) return;
            rows = r;
            top = Math.Min(top, MaxTop);
            Invalidate();
            if (mouse != Nowhere) Hover(); // perhaps somebody else is under it now
        }

        public void ScrollBy(int n)
        {
            int t = Math.Max(0, Math.Min(MaxTop, top + n));
            if (t == top) return;
            top = t;
            Invalidate();
            if (mouse != Nowhere) Hover();
        }

        static Rectangle FaceAt(int line) { return new Rectangle(4, HeadRow + line * Row + (Row - 22) / 2, 22, 22); }
        Func<Portrait> PictureOf(string hash) { return () => Pictures(hash); }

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
        public void Forget() { if (mouse != Nowhere) left = mouse; mouse = Nowhere; Ask(-1); }

        public static RelayReason ReasonIn(string[] row) { int n; return row.Length > 6 && int.TryParse(row[5], out n) ? (RelayReason)n : RelayReason.None; }

        /// Where the "?" of a line is; empty if it has none.
        Rectangle AskAt(Graphics g, int line)
        {
            if (line < 0 || line >= Visible1 || top + line >= rows.Length || ReasonIn(rows[top + line]) == RelayReason.None) return Rectangle.Empty;
            string kind, delay;
            Split(rows[top + line][1], out kind, out delay);
            int w = Look.Units(Width), x = (int)(w * .36) + 14 + Look.Width(g, kind, Font) + 7;
            return x + 16 > (int)(w * .60) ? Rectangle.Empty : new Rectangle(x, HeadRow + line * Row + (Row - 16) / 2, 16, 16);
        }

        public Rectangle AskAt(int line) { using (var g = CreateGraphics()) return AskAt(g, line); }

        void Ask(int line)
        {
            if (line == asked) return;
            asked = line;
            Cursor = line < 0 ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }

        void Hover()
        {
            int x = Look.Units(mouse.X), y = Look.Units(mouse.Y), on = mouse == Nowhere || y < HeadRow ? -1 : (y - HeadRow) / Row;
            var ask = on < 0 ? Rectangle.Empty : AskAt(on);
            Ask(!ask.IsEmpty && Rectangle.Inflate(ask, 5, 7).Contains(x, y) ? on : -1);
            if (Why != null) Why(ask, asked < 0 ? null : rows[top + asked]);
            if (Over == null) return;
            int line = x < 0 || x > 30 ? -1 : on;
            if (line < 0 || line >= Visible1 || top + line >= rows.Length || rows[top + line].Length < 4) Over(Rectangle.Empty, "", null);
            else Over(FaceAt(line), rows[top + line][0].Substring(1), PictureOf(rows[top + line][3]));
        }

        /// Draws the pictures again that move and show something else by now.
        public void Step(long then, long now)
        {
            for (int i = 0; i < Visible1 && top + i < rows.Length; i++)
            {
                var p = rows[top + i].Length < 4 ? null : Pictures(rows[top + i][3]);
                if (p != null && p.Moved(then, now)) Invalidate(Look.Px(Rectangle.Inflate(FaceAt(i), 1, 1)));
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ScrollBy(-Math.Sign(e.Delta)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (asked >= 0 && top + asked < rows.Length) { if (e.Button == MouseButtons.Left && WhyClicked != null) WhyClicked(rows[top + asked]); return; }
            int x = Look.Units(Width - e.X), y = Look.Units(e.Y);
            if (x <= 12 && y > HeadRow) ScrollBy(y < (Look.Units(Height) + HeadRow) / 2 ? -1 : 1); // on the bar
        }

        /// "direct, 18 ms" becomes Direct and 18 ms.
        static void Split(string how, out string kind, out string delay)
        {
            int comma = how.IndexOf(", ");
            delay = comma > 0 ? how.Substring(comma + 2) : "–";
            kind = how == "you" ? "This PC" : how.StartsWith("direct") ? "Direct" : how.StartsWith("relay back") ? "R" + how.Substring(1) : "Via relay";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            var f = Look.OneLine;
            int end = W - (MaxTop > 0 ? 14 : 4), c1 = (int)(W * .36), c2 = (int)(W * .60), c3 = (int)(W * .72), cm = end - 48; // cm: where the match's numbers end
            Look.Draw(g, "Name", small, new Rectangle(4, 0, c1 - 4, HeadRow), Look.Dim, f);
            Look.Draw(g, "Connection", small, new Rectangle(c1, 0, c2 - c1, HeadRow), Look.Dim, f);
            Look.Draw(g, "Delay", small, new Rectangle(c2, 0, c3 - c2 - 8, HeadRow), Look.Dim, f | TextFormatFlags.Right);
            Look.Draw(g, "Match", small, new Rectangle(c3, 0, cm - c3, HeadRow), Look.Dim, f | TextFormatFlags.Right);
            Look.Draw(g, "Total", small, new Rectangle(cm, 0, end - cm, HeadRow), Look.Dim, f | TextFormatFlags.Right);
            int most = 1;
            foreach (var t in rows) { int n; if (t.Length > 4 && int.TryParse(t[4], out n)) most = Math.Max(most, n); }
            for (int i = 0; i < Visible1 && top + i < rows.Length; i++)
            {
                string[] t = rows[top + i];
                int y = HeadRow + i * Row;
                Look.Thin(g, Look.Edge, 0, y, end, 1);
                if (t.Length < 3) { Look.Draw(g, t[0], Font, new Rectangle(4, y, end - 4, Row), Look.Dim, f); continue; }
                string name = t[0].Substring(1), kind, delay;
                bool me = t[1] == "you", direct = t[0][0] == '●';
                Split(t[1], out kind, out delay);
                Look.Face(g, name, me, FaceAt(i), letter, t.Length > 3 ? Pictures(t[3]) : null);
                int nw = Math.Min(Look.Width(g, name, Font), c1 - 40 - (me ? 40 : 0));
                Look.Draw(g, name, Font, new Rectangle(34, y, nw + 1, Row), Look.Fg, f);
                if (me) Look.Draw(g, "(you)", small, new Rectangle(34 + nw + 6, y, 40, Row), Look.Dim, f);
                // a filled dot when connected directly, a ring through the relay
                Color c = me ? Look.Dim : direct ? Look.GoodText : Look.Warn;
                float dy = y + Row / 2f - 4;
                if (!me && direct) using (var dot = new SolidBrush(Look.Good)) g.FillEllipse(dot, c1, dy, 8, 8);
                else if (!me) using (var ring = new Pen(Look.Warn, 2)) g.DrawEllipse(ring, c1 + 1, dy + 1, 6, 6);
                Look.Draw(g, kind, Font, new Rectangle(c1 + (me ? 0 : 14), y, c2 - c1 - 14, Row), c, f);
                var ask = AskAt(g, i);
                if (!ask.IsEmpty)
                {
                    Color q = i == asked ? Look.Fg : Look.Warn;
                    using (var p = new Pen(q, 1.5f)) g.DrawEllipse(p, ask.X + 1, ask.Y + 1, 14, 14);
                    Look.Draw(g, "?", small, ask, q, f | TextFormatFlags.HorizontalCenter);
                }
                Look.Draw(g, delay, mono, new Rectangle(c2, y, c3 - c2 - 8, Row), delay == "–" ? Look.Dim : Look.Fg, f | TextFormatFlags.Right);
                int n;
                int.TryParse(t[4], out n);
                float bar = n <= 0 ? 0 : Math.Max(4, 50f * n / most);
                if (bar > 0) Look.Fill(g, me ? Look.Acc : Look.Hover, new RectangleF(cm - 38 - bar, y + Row / 2f - 2, bar, 4), 2);
                Look.Draw(g, t[4], mono, new Rectangle(cm - 34, y, 34, Row), Look.Fg, f | TextFormatFlags.Right);
                Look.Draw(g, t[2], mono, new Rectangle(end - 42, y, 42, Row), Look.Dim, f | TextFormatFlags.Right);
            }
            if (MaxTop == 0) return;
            int area = H - HeadRow - 6, h = Math.Max(16, area * Visible1 / rows.Length);
            Look.Fill(g, Look.Stroke, new RectangleF(W - 6, HeadRow + 3 + (area - h) * top / MaxTop, 4, h), 2);
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Told(this); }

        /// For screen readers: a list with one item for everyone in the room.
        class Told : ControlAccessibleObject
        {
            readonly FriendList list;
            public Told(FriendList l) : base(l) { list = l; }
            public override AccessibleRole Role { get { return AccessibleRole.List; } }
            public override int GetChildCount() { return list.rows.Length; }
            public override AccessibleObject GetChild(int i) { return i >= 0 && i < list.rows.Length ? new Item(this, i) : null; }

            class Item : AccessibleObject
            {
                readonly Told parent;
                readonly int i;
                public Item(Told parent, int i) { this.parent = parent; this.i = i; }
                public override AccessibleObject Parent { get { return parent; } }
                public override AccessibleRole Role { get { return AccessibleRole.ListItem; } }
                public override AccessibleStates State { get { return AccessibleStates.ReadOnly | (Shown ? 0 : AccessibleStates.Invisible | AccessibleStates.Offscreen); } }
                bool Shown { get { var l = parent.list; return i >= l.top && i < l.top + l.Visible1; } }

                public override string Name
                {
                    get
                    {
                        var rows = parent.list.rows;
                        if (i >= rows.Length) return "";
                        string[] t = rows[i];
                        return t.Length < 3 ? t[0] : t[0].Substring(1) + ", " + t[1] + ", pressed " + t[4] + " in this match, " + t[2] + " in total";
                    }
                }

                /// Why somebody is on the relay, and what helps.
                public override string Description
                {
                    get
                    {
                        var rows = parent.list.rows;
                        var says = i >= rows.Length ? null : WhyCard.Explain(ReasonIn(rows[i]), rows[i][0].Substring(1));
                        return says == null ? null : string.Join(" ", says);
                    }
                }

                public override Rectangle Bounds
                {
                    get { var l = parent.list; return Shown ? l.RectangleToScreen(new Rectangle(0, Look.Px(HeadRow + (i - l.top) * Row), l.Width, Look.Px(Row))) : Rectangle.Empty; }
                }
            }
        }
    }

    /// The window: a rail at the left with the pages Room, Sounds and Settings. The page's name and a line under the
    /// title bar stay where they are; that line says what just happened, and otherwise what the page is for.
    public class MainForm : Form
    {
        readonly Net net = new Net();
        readonly Settings cfg;
        readonly Trigger trigger = new Trigger();
        readonly Library library;
        readonly Album album;
        readonly HashSet<string> noPicture = new HashSet<string>(); // those that couldn't be had, until the next room
        readonly Dictionary<string, string> smaller = new Dictionary<string, string>(); // the small picture to a large one that isn't here
        static readonly Font offerLetter = Look.Bold(10f);
        readonly History history;
        PastMatches past;
        Card recent;
        RoundButton btnPast;
        readonly Closeup closeup = new Closeup();
        readonly WhyCard why = new WhyCard();
        readonly System.Windows.Forms.Timer frames = new System.Windows.Forms.Timer { Interval = 40 }; // for pictures that move
        long drawnAt;
        readonly Binding[] keys = Enumerable.Range(0, SoundsWindow.Rows).Select(_ => new Binding()).ToArray();
        readonly string screenshot;
        readonly bool local;
        readonly Binding tab = new Binding { Key = Combo.Tab };
        /// The Tab sound, if it isn't the one everybody has and can be shared.
        volatile SoundFile main;
        SoundsWindow sounds;
        TextBox txtName, txtName2, txtCode;
        Label lblTitle, lblStatus, lblCode, lblVol, lblOffer, lblOfferNote, lblTab, lblTabNote, lblColours, lblRelay, lblUpdate, lblUpdateNote;
        FriendList lstFriends;
        Slider trkVol;
        CheckBox chkTab, chkHide, chkTray, chkPictures;
        FaceButton btnFace;
        Cropper cropper; // only while a photo is being cut
        RailSwitch swLive;
        Rail rail;
        Panel[] pages;
        Panel pnlOut, pnlIn;
        Card chip, cardOffer;
        Stats stats;
        Feed feed;
        Bar getting;
        Button btnUpdate, btnYes, btnNo, btnAdd;
        RoundButton btnMatch, btnMatchKey, btnTotal;
        DateTime totalAsked = DateTime.MinValue;
        Combo matchKey;
        bool matchWaits; // for its key
        Swatch[] swatches;
        NotifyIcon tray;
        MenuItem trayTab;
        System.Windows.Forms.Timer uiTimer;
        bool quitting, updating, statusBad, codeShown, worked;
        int refreshing, playedAt = Environment.TickCount - 1000, matchAt = Environment.TickCount - 1000;
        DateTime newCodeAsked = DateTime.MinValue;
        /// Done once the window has been open for a few seconds, or when it is closed after that.
        public Action WhenItWorks;
        int page;
        string status = "", offerText = "";
        Release latest;
        DateTime lastCheck = DateTime.MinValue, answerUntil = DateTime.MinValue, statusAt = DateTime.MinValue;
        Offer offer;                  // the one that is asked about right now
        DateTime offerSince;
        string balloonFor = "";

        public Net Network { get { return net; } }
        public SoundsWindow SoundsForm { get { return sounds; } }
        public Binding[] Bindings { get { return keys; } }
        public Binding TabKey { get { return tab; } }
        /// Starts a new match; none if it isn't set.
        public Combo MatchKey { get { return matchKey; } }
        public Library Sounds { get { return library; } }
        /// "Name: sound (size)" while a friend's sound is offered; otherwise what the card says.
        public string OfferText { get { return offerText; } }
        /// What just happened; empty after a few seconds.
        public string StatusText { get { return status; } }
        public FriendList List { get { return lstFriends; } }
        public int Page { get { return page; } }

        static readonly string[] Titles = { "Room", "Sounds", "Settings" };
        const int Wide = 940, High = 548; // the window inside its frame, in units
        readonly float wish;              // "--scale 1.5": whatever Windows is set to
        int dpi;

        public MainForm(string[] args)
        {
            cfg = Settings.Load();
            local = args.Contains("--local");
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "--screenshot") screenshot = args[i + 1];
                if (args[i] == "--scale") float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out wish);
            }
            Look.Use(Look.Find(cfg.Colours));
            Text = "PartySoundboard";
            ClientSize = new Size(Wide, High);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Look.Bg;
            ForeColor = Look.Fg;
            DoubleBuffered = true;
            Font = Look.Body(9.75f);
            Icon = Look.AppIcon(SystemInformation.IconSize);

            library = new Library(Path.Combine(Settings.Folder(), "sounds"));
            album = new Album(Settings.Folder());
            history = new History(Settings.Folder());
            try
            {
                // the whole folder was moved somewhere else
                string moved = string.IsNullOrEmpty(cfg.Sound) ? "" : Path.Combine(library.Folder, Path.GetFileName(cfg.Sound));
                if (moved != "" && !File.Exists(cfg.Sound) && File.Exists(moved)) cfg.Sound = moved;
            }
            catch (ArgumentException) { } // not a path at all
            if (string.IsNullOrEmpty(cfg.Sound) || !File.Exists(cfg.Sound))
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                string found = new[] { "sound.mp3", "sound.wav" }.Select(n => Path.Combine(dir, n)).FirstOrDefault(File.Exists);
                if (found == null)
                {
                    found = Path.Combine(Settings.Folder(), "sound.wav");
                    try { Sound.WriteDefault(found); } catch { found = ""; }
                }
                cfg.Sound = found;
            }
            else if (Sound.IsOldChime(cfg.Sound)) { try { Sound.WriteDefault(cfg.Sound); } catch { } }

            for (int i = 0; i < keys.Length; i++)
            {
                string[] p = (cfg.Keys[i] ?? "").Split(new[] { ':' }, 2);
                keys[i].Key = Combo.Load(p[0]);
                if (p.Length < 2 || p[1] == "" || p[1] != Path.GetFileName(p[1])) continue;
                keys[i].Sound = library.Look(Path.Combine(library.Folder, p[1]));
                if (keys[i].Sound == null) keys[i].Missing = p[1];
            }
            matchKey = Combo.Load(cfg.MatchKey);
            if (keys.Any(k => k.Key.Equals(matchKey))) matchKey = new Combo(); // changed by hand
            DescribeTab();
            sounds = new SoundsWindow(tab, keys, library) { Reserved = matchKey };
            sounds.Changed += KeysChanged;
            sounds.Try += k => { string err = Sound.Play(k == tab ? cfg.Sound : k.Sound.Path, cfg.Volume); Status(err ?? "Only you heard that.", err != null); };
            sounds.AskAgain += () => { cfg.Refused.Clear(); cfg.Save(); RefreshOffers(); };
            sounds.Wanted += () => ShowPage(1);
            sounds.Back += () => ShowPage(0);
            Build();
            ShowTab();
            WatchKeys();
            cfg.Trouble = () => Status(cfg.Unread ? "Your settings couldn't be read. Restart the app." : "Settings couldn't be saved: the file is in use.", true);
            if (cfg.Unread) cfg.Trouble();
            Look.Changed += Recolour;
            Deactivate += (s, e) => { away = true; if (cropper != null) cropper.Paused = true; sounds.Stop(); StopMatchKey(); lstFriends.Forget(); feed.Forget(); rail.Forget(); closeup.Away(); why.Away(); frames.Stop(); };
            // pictures move only while the window is in front or the mouse is on one, so that a game keeps the PC to itself
            Activated += (s, e) => { away = false; Portrait.Calm = !Look.Moves; frames.Start(); if (cropper != null) cropper.Paused = false; };
            closeup.VisibleChanged += (s, e) => { if (closeup.Visible) frames.Start(); else if (ActiveForm != this) frames.Stop(); };
            frames.Tick += (s, e) => MovePictures();
            Activated += (s, e) => Ui(() => { if (dpi != 0 && Look.Dpi(this) != dpi && WindowState == FormWindowState.Normal) Suit(Look.Dpi(this), Screen.FromControl(this).WorkingArea); }); // changed while it was minimized

            net.Name = Net.Clean(cfg.Name);
            // however fast messages come in, only one of these waits for the window at a time
            net.Changed += () =>
            {
                if (Interlocked.Exchange(ref refreshing, 1) != 0) return;
                if (!Ui(() => { Interlocked.Exchange(ref refreshing, 0); RefreshFriends(); RefreshOffers(); })) Interlocked.Exchange(ref refreshing, 0);
            };
            net.Played += (who, me, s, extra, face) => Ui(() => OnPlayed(who, me, s, extra, face));
            net.MatchStarted += (who, me, all) => Ui(() => { RefreshFriends(); Status(Started(who, me, all, me && net.SomeWait), me && net.SomeWait); });
            net.Ended += r => Ui(() => { if (!history.Add(r)) Status("The history couldn't be saved. Is the disk full?", true); past.Renew(); });
            net.Info += s => Ui(() => Status(s, true));
            net.Arrived += (s, data) => Ui(() => OnArrived(s, data));
            net.SetPicture(album.MyHash, album.MyLarge);
            net.ReadMine = hash =>
            {
                if (hash == album.MyHash) return album.MyBytes;
                var large = album.MyLarge;
                if (large != null && hash == large.Hash) return album.MyLargeBytes;
                var m = main;
                var f = m != null && m.Ref.Hash == hash ? m : library.Find(hash);
                return f == null ? null : library.Bytes(f.Path);
            };
            net.NoDirect = cfg.Hide;
            if (screenshot != null || local) { net.Bind = IPAddress.Loopback; net.RelayBase = "memory"; } // stays on this PC
            net.Start();
            ShareMine();
            string code = Room.Normalize(cfg.LastCode);
            if (code != null) JoinRoom(new Room(code)); else ShowRoom();
            ShowPage(0);
            RefreshOffers();
            // the rest of the folder can take a moment
            ThreadPool.QueueUserWorkItem(_ => { library.Load(); Ui(RefreshOffers); });

            uiTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            uiTimer.Tick += (s, e) =>
            {
                RefreshFriends();
                RefreshOffers();
                ShowRelay();
                if (feed.Count > 0 && feed.Visible) feed.Invalidate(); // "12 s ago"
                if (status != "" && status != Opening && (DateTime.Now - statusAt).TotalSeconds > 6) { status = ""; ShowStatus(); }
                if (answerUntil != DateTime.MinValue && DateTime.UtcNow > answerUntil && !updating) ShowUpdate();
                if (!local && screenshot == null && (DateTime.UtcNow - lastCheck).TotalHours > 12) CheckUpdate(false);
            };
            uiTimer.Start();
            if (args.Contains("--after") && !args.Contains("--quiet")) Status("Updated to " + Updater.Current + ".", false);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageW(IntPtr h, int msg, IntPtr w, string l);

        void Build()
        {
            rail = new Rail(ClientSize.Height) { TabIndex = 0 };
            for (int i = 0; i < Titles.Length; i++)
            {
                int n = i;
                rail.Add(Titles[i], new[] { "people", "keys", "sliders" }[i]).Click += (s, e) => ShowPage(n);
            }
            swLive = new RailSwitch(6, ClientSize.Height - 104, cfg.TabOn);
            swLive.CheckedChanged += (s, e) => KeysOn(swLive.Checked);
            rail.Controls.Add(swLive);
            rail.Me = Net.Clean(cfg.Name);
            rail.Face = album.Mine;
            rail.Over += (at, who, face) => Closer(rail, at, who, face);
            Controls.Add(rail);
            Controls.Add(closeup);
            Controls.Add(why);

            // the page's name, and next to it what just happened
            lblTitle = Look.Line(80, 13, 120, 30, 13.5f, Look.Head);
            lblTitle.Font = Look.Bold(13.5f);
            lblTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblTitle.AutoEllipsis = false;
            Controls.Add(lblTitle);
            lblStatus = Look.Line(200, 20, 400, 20, 9.75f, Look.Dim);
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(lblStatus);

            pages = new Panel[Titles.Length];
            for (int i = 0; i < pages.Length; i++)
            {
                pages[i] = new Panel { Location = new Point(64, 0), Size = new Size(ClientSize.Width - 64, ClientSize.Height), BackColor = Look.Bg, Visible = false, TabIndex = 1 + i, AccessibleName = Titles[i], AccessibleRole = AccessibleRole.PropertyPage };
                Controls.Add(pages[i]);
            }
            BuildRoom(pages[0]);
            BuildSounds(pages[1]);
            BuildSettings(pages[2]);
            lblTitle.BringToFront();
            lblStatus.BringToFront();

            // seen only while the window is hidden
            trayTab = new MenuItem("Keys play sounds", (s, e) => KeysOn(!cfg.TabOn)) { Checked = cfg.TabOn };
            var open = new MenuItem("Open PartySoundboard", (s, e) => ShowUp()) { DefaultItem = true };
            tray = new NotifyIcon { Text = "PartySoundboard", Icon = Look.AppIcon(SystemInformation.SmallIconSize), ContextMenu = new ContextMenu(new[] {
                open, new MenuItem("Play Tab for all", (s, e) => PressTab()), trayTab, new MenuItem("-"), new MenuItem("Quit", (s, e) => Quit()) }) };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowUp(); };
            tray.BalloonTipClicked += (s, e) => ShowUp();
        }

        const int MatchX = 565 - 12 - 100 - 108; // the button New match, in the card with the people

        void BuildRoom(Panel p)
        {
            int w = p.Width;

            // not in a room: a picture, and making or joining one
            pnlOut = new Panel { Location = Point.Empty, Size = p.Size, BackColor = Look.Bg };
            pnlOut.Controls.Add(new Hero(16, 60, 420, p.Height - 76));
            int x = 456, fw = w - 16 - x;
            pnlOut.Controls.Add(Look.Text("Press a key. Everyone hears it.", x - 2, 90, 13.5f, Look.Head, true));
            pnlOut.Controls.Add(Look.Para("The same sound plays on every friend's PC at once, also while you are in a game. No account needed.", x - 1, 124, fw, 40, 9.75f, Look.Dim));
            pnlOut.Controls.Add(Look.Text("Your name", x - 1, 174, 9.75f, Look.Fg, true));
            var name = new Field(x, 196, fw, 36);
            txtName = name.Box;
            txtName.AccessibleName = "Your name";
            txtName.Text = cfg.Name;
            txtName.MaxLength = 24;
            txtName.TextChanged += (s, e) => NameTyped(txtName);
            txtName.Leave += (s, e) => cfg.Save();
            pnlOut.Controls.Add(name);
            var create = Look.Btn("Create a room", x, 248, fw, 40, true);
            create.Click += (s, e) => CreateRoom();
            pnlOut.Controls.Add(create);
            pnlOut.Controls.Add(new Rule("or join a friend", x, 302, fw));
            var code = new Field(x, 334, fw - 92, 36);
            txtCode = code.Box;
            code.Letters = Look.Mono(10.5f, false);
            txtCode.AccessibleName = "A friend's room code";
            txtCode.CharacterCasing = CharacterCasing.Upper;
            txtCode.HandleCreated += (s, e) => SendMessageW(txtCode.Handle, 0x1501, (IntPtr)1, "Paste the room code"); // grey hint
            txtCode.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; JoinTyped(); } };
            pnlOut.Controls.Add(code);
            var join = Look.Btn("Join", x + fw - 84, 334, 84, 36, false);
            join.Click += (s, e) => JoinTyped();
            pnlOut.Controls.Add(join);
            pnlOut.Controls.Add(Look.Text("A code looks like K7Q2-M9XD-4PTW. Treat it like a password.", x - 1, 380, 9f, Look.Dim, false));
            pnlOut.Controls.Add(new Rule("", x, 410, fw));
            pnlOut.Controls.Add(Look.Para("If Windows Firewall asks, allow private networks. Next time, the app goes back to your room by itself.", x - 1, 432, fw, 40, 9f, Look.Dim));
            p.Controls.Add(pnlOut);

            // in a room
            pnlIn = new Panel { Location = Point.Empty, Size = p.Size, BackColor = Look.Bg, Visible = false };
            var leave = Look.Btn("Leave", w - 16 - 72, 16, 72, 32, false);
            leave.Kind = RoundButton.Kinds.Warn;
            leave.AccessibleName = "Leave the room";
            leave.Click += (s, e) => LeaveRoom();
            pnlIn.Controls.Add(leave);
            chip = new Card(leave.Left - 10 - 240, 16, 240, 32, "") { BackColor = Look.Bg, Outlined = false, AccessibleName = "Room code" };
            chip.Paint += (s, e) => Look.Outline(e.Graphics, Look.Edge, 1, new RectangleF(0.5f, 0.5f, 239, 31), Look.CardRadius - 2, false);
            lblCode = Look.Line(10, 0, 130, 32, 10f, Look.Head);
            lblCode.Font = Look.Mono(10f, true);
            lblCode.TextAlign = ContentAlignment.MiddleLeft;
            lblCode.Cursor = Cursors.Hand;
            lblCode.Click += (s, e) => { codeShown = !codeShown; ShowCode(); };
            var tip = new ToolTip();
            tip.SetToolTip(lblCode, "Click to show or hide the code. Copy works either way.");
            chip.Controls.Add(lblCode);
            var copy = Look.Btn("Copy", chip.Width - 3 - 62, 3, 62, 26, true);
            copy.AccessibleName = "Copy the room code";
            copy.Click += (s, e) => CopyCode();
            chip.Controls.Add(copy);
            var fresh = Look.Btn("↺", chip.Width - 3 - 62 - 4 - 28, 3, 28, 26, false);
            fresh.Kind = RoundButton.Kinds.Reset;
            fresh.AccessibleName = "New room code";
            tip.SetToolTip(fresh, "New code: the old one no longer leads to you");
            fresh.Click += (s, e) => AskNewCode();
            chip.Controls.Add(fresh);
            pnlIn.Controls.Add(chip);

            stats = new Stats(16, 60, w - 32, 60);
            pnlIn.Controls.Add(stats);

            var people = new Card(16, 132, 565, 214, "People");
            lstFriends = new FriendList { Location = new Point(8, 34), Size = new Size(549, FriendList.HeadRow + 4 * FriendList.Row + 4), ForeColor = Look.Fg, Font = Look.Body(9.75f), AccessibleName = "People in the room", Pictures = FaceOf };
            lstFriends.Over += (at, who, face) => Closer(lstFriends, at, who, face);
            lstFriends.Why += ShowWhy;
            lstFriends.WhyClicked += TryDirectly;
            people.Controls.Add(lstFriends);
            // for whoever made the room: everyone's match counter back to 0, also with a key during a game
            btnMatchKey = Look.Btn("", MatchX - 8 - 124, 5, 124, 26, false);
            btnMatchKey.Kind = RoundButton.Kinds.Key;
            btnMatchKey.Font = Look.Mono(8.25f, true);
            btnMatchKey.AutoEllipsis = true;
            btnMatchKey.Click += (s, e) => { if (matchWaits) StopMatchKey(); else WaitForMatchKey(); };
            btnMatchKey.Leave += (s, e) => StopMatchKey();
            people.Controls.Add(btnMatchKey);
            btnMatch = Look.Btn("New match", MatchX, 5, 100, 26, false);
            btnMatch.AccessibleName = "New match: everyone's match counter starts at 0";
            btnMatch.Click += (s, e) => NewMatch();
            people.Controls.Add(btnMatch);
            btnTotal = Look.Btn("Reset total", MatchX + 108, 5, 100, 26, false);
            btnTotal.AccessibleName = "Reset total: everyone's match and total counters start at 0";
            btnTotal.Click += (s, e) => AskNewTotal();
            people.Controls.Add(btnTotal);
            ShowMatchKey();
            pnlIn.Controls.Add(people);

            var cardTab = new Card(591, 132, 269, 160, "Your Tab sound") { Outlined = true };
            cardTab.Paint += (s, e) =>
            {
                var g = e.Graphics;
                var key = new RectangleF(217.5f, 9.5f, 39, 22);
                Look.Fill(g, Look.Bg, key, 6);
                Look.Outline(g, Look.Sec, 1, key, 6, false);
                Look.Draw(g, "Tab", Look.Mono(8.5f, true), Rectangle.Round(key), Look.Head, Look.OneLine | TextFormatFlags.HorizontalCenter);
                Look.Icon(g, "wave", Look.Sec, 10, 50, 30);
            };
            lblTab = Look.Line(50, 46, 207, 20, 9.75f, Look.Head);
            lblTab.Font = Look.Bold(9.75f);
            cardTab.Controls.Add(lblTab);
            lblTabNote = Look.Line(50, 66, 207, 18, 9f, Look.Dim);
            cardTab.Controls.Add(lblTabNote);
            var play = Look.Btn("Play for everyone", 12, 116, 245, 32, true);
            play.Icon = "play";
            play.AccessibleName = "Play your Tab sound for everyone";
            play.Click += (s, e) =>
            {
                // Enter held down clicks it all the time; friends' PCs skip faster ones anyway
                if (unchecked(Environment.TickCount - playedAt) < 450) return;
                playedAt = Environment.TickCount;
                PressTab();
            };
            cardTab.Controls.Add(play);
            pnlIn.Controls.Add(cardTab);

            var vol = new Card(591, 302, 269, 44, "") { AccessibleName = "Volume" };
            vol.Controls.Add(Look.Text("Volume", 11, 12, 9.75f, Look.Fg, true));
            trkVol = new Slider { Location = new Point(70, 6), Size = new Size(152, 32), Value = cfg.Volume, Accent = Look.Acc, Line = Look.Down, AccessibleName = "Volume" };
            lblVol = Look.Line(222, 12, 36, 20, 9.75f, Look.AccLight);
            lblVol.Font = Look.Mono(9.75f, false);
            lblVol.TextAlign = ContentAlignment.MiddleRight;
            lblVol.Text = cfg.Volume.ToString();
            trkVol.Changed += () => { cfg.Volume = trkVol.Value; Sound.SetVolume(cfg.Volume); lblVol.Text = trkVol.Value.ToString(); ShowVolume(); };
            trkVol.Released += () => cfg.Save();
            vol.Controls.Add(trkVol);
            vol.Controls.Add(lblVol);
            pnlIn.Controls.Add(vol);

            recent = new Card(16, 356, 565, 176, "Recent plays");
            feed = new Feed(8, 36, 549, 4 * Feed.Row) { Pictures = (hash, me) => me ? album.Mine : FaceOf(hash) };
            feed.Over += (at, who, face) => Closer(feed, at, who, face);
            recent.Controls.Add(feed);
            past = new PastMatches(history, 8, 36, 549, 4 * PastMatches.Row) { Visible = false };
            recent.Controls.Add(past);
            btnPast = Look.Btn("Past matches", 565 - 12 - 112, 5, 112, 26, false);
            btnPast.Click += (s, e) => ShowPast(!past.Visible);
            recent.Controls.Add(btnPast);
            pnlIn.Controls.Add(recent);

            cardOffer = new Card(591, 356, 269, 176, "Sounds from friends") { TitleX = 28 };
            cardOffer.Paint += (s, e) =>
            {
                var g = e.Graphics;
                Color dot = offer != null ? Look.Warn : net.Waiting > 0 ? Look.Acc : Look.Faint;
                using (var b = new SolidBrush(dot)) g.FillEllipse(b, 13, 15, 8, 8);
                if (offer != null) Look.Face(g, offer.Name, false, OfferFace, offerLetter, FaceOf(offer.Picture));
            };
            lblOffer = Look.Line(50, 40, 207, 20, 9.75f, Look.Fg);
            cardOffer.Controls.Add(lblOffer);
            lblOfferNote = Look.Line(50, 60, 207, 18, 9f, Look.Dim);
            cardOffer.Controls.Add(lblOfferNote);
            getting = new Bar(12, 96, 245) { Visible = false };
            cardOffer.Controls.Add(getting);
            btnYes = Look.Btn("Accept", 12, 132, 118, 32, true);
            btnYes.Visible = false;
            btnYes.Click += (s, e) => Answer(true);
            cardOffer.Controls.Add(btnYes);
            btnNo = Look.Btn("No", 139, 132, 118, 32, false);
            btnNo.Visible = false;
            btnNo.Click += (s, e) => Answer(false);
            cardOffer.Controls.Add(btnNo);
            pnlIn.Controls.Add(cardOffer);

            p.Controls.Add(pnlIn);
        }

        void BuildSounds(Panel p)
        {
            btnAdd = Look.Btn("Add a key", p.Width - 16 - 116, 16, 116, 32, true);
            ((RoundButton)btnAdd).Icon = "plus";
            btnAdd.Click += (s, e) => sounds.AddKey();
            p.Controls.Add(btnAdd);
            sounds.Location = new Point(16, 60);
            sounds.Size = new Size(p.Width - 32, p.Height - 76);
            p.Controls.Add(sounds);
            sounds.Show();
        }

        static Label Section(string t, int x, int y) { return Look.Text(t, x - 1, y, 9.75f, Look.Soft, true); }

        void BuildSettings(Panel p)
        {
            const int L = 16, LW = 572, R = 598, RW = 262, T = 9; // a label at T has its text at 12, where the lines and buttons begin
            p.Controls.Add(Section("General", L, 58));
            var general = new Card(L, 80, LW, 232, "") { AccessibleName = "General" };
            general.Rule(56);
            general.Rule(112);
            general.Rule(168);
            btnFace = new FaceButton(9, 5, 46);
            btnFace.Set(Net.Clean(cfg.Name), album.Mine);
            btnFace.Click += (s, e) =>
            {
                if (album.Mine == null) ChoosePicture();
                else new ContextMenu(new[] { new MenuItem("Choose another picture…", (a, b) => ChoosePicture()), new MenuItem("Remove your picture", (a, b) => SetPicture(null)) }).Show(btnFace, new Point(0, btnFace.Height));
            };
            general.Controls.Add(btnFace);
            general.Controls.Add(Look.Text("Your name and picture", 64, 9, 9.75f, Look.Head, false));
            general.Controls.Add(Look.Text("What friends see in the room", 64, 29, 9f, Look.Dim, false));
            var name = new Field(LW - 12 - 210, 11, 210, 34);
            txtName2 = name.Box;
            txtName2.AccessibleName = "Your name";
            txtName2.Text = cfg.Name;
            txtName2.MaxLength = 24;
            txtName2.TextChanged += (s, e) => NameTyped(txtName2);
            txtName2.Leave += (s, e) => cfg.Save();
            general.Controls.Add(name);
            chkTab = new Toggle("Keys play sounds for everyone", "Also while you are in a game. Keys typed in this window never count.", 0, 56, LW, cfg.TabOn);
            chkTab.CheckedChanged += (s, e) => KeysOn(chkTab.Checked);
            general.Controls.Add(chkTab);
            chkTray = new Toggle("Closing hides it in the tray", "Open it again from its icon next to the clock; right-click the icon to quit.", 0, 112, LW, cfg.Tray);
            chkTray.CheckedChanged += (s, e) => { cfg.Tray = chkTray.Checked; cfg.Save(); };
            general.Controls.Add(chkTray);
            general.Controls.Add(Look.Text("Colours", T, 177, 9.75f, Look.Head, false));
            lblColours = Look.Line(T, 197, 300, 18, 9f, Look.Dim);
            general.Controls.Add(lblColours);
            swatches = new Swatch[Look.Palettes.Length];
            for (int i = 0; i < swatches.Length; i++)
            {
                var sw = new Swatch(Look.Palettes[i], LW - 12 - (swatches.Length - i) * 36 + 4, 180) { Checked = Look.Palettes[i] == Look.Current };
                sw.CheckedChanged += (s, e) =>
                {
                    var me = (Swatch)s;
                    if (!me.Checked || Look.Current == me.Palette) return;
                    cfg.Colours = me.Palette.Name;
                    cfg.Save();
                    Look.Use(me.Palette);
                };
                swatches[i] = sw;
                general.Controls.Add(sw);
            }
            p.Controls.Add(general);

            p.Controls.Add(Section("Privacy", L, 324));
            var privacy = new Card(L, 346, LW, 186, "") { AccessibleName = "Privacy" };
            privacy.Rule(56);
            privacy.Rule(112);
            chkHide = new Toggle("Hide my internet address from friends (a bit slower)", "Off: friends connect to your PC directly and can see its internet address.", 0, 0, LW, cfg.Hide);
            chkHide.CheckedChanged += (s, e) =>
            {
                cfg.Hide = chkHide.Checked;
                cfg.Save();
                net.SetHidden(cfg.Hide);
                if (net.Room != null) Status(cfg.Hide ? "Hidden. Your presses go through the relay now." : "Connecting to your friends directly again.", false);
            };
            privacy.Controls.Add(chkHide);
            chkPictures = new Toggle("Show friends' pictures", "They come from friends in your room, new ones too. Off: you see first letters.", 0, 56, LW, cfg.Pictures == "on");
            chkPictures.CheckedChanged += (s, e) => ShowPictures(chkPictures.Checked);
            privacy.Controls.Add(chkPictures);
            privacy.Controls.Add(Look.Text("Relay", T, 121, 9.75f, Look.Head, false));
            privacy.Controls.Add(Look.Para("When friends can't connect directly, presses go through ntfy.sh, which takes 250 messages a day from each connection.", T, 141, 420, 32, 9f, Look.Dim));
            lblRelay = Look.Line(LW - T - 140, 119, 140, 22, 9.75f, Look.GoodText);
            lblRelay.TextAlign = ContentAlignment.MiddleRight;
            privacy.Controls.Add(lblRelay);
            p.Controls.Add(privacy);

            p.Controls.Add(Section("Updates", R, 58));
            var upd = new Card(R, 80, RW, 150, "") { AccessibleName = "Updates" };
            upd.Paint += (s, e) =>
            {
                var g = e.Graphics;
                bool newer = Updater.IsNewer(latest) && latest.Ready;
                Look.Fill(g, newer ? Look.AccSoft : Look.Box, new RectangleF(12, 12, 32, 32), 16);
                Look.Icon(g, newer ? "upload" : "reset", newer ? Look.AccLight : Look.Head, 20, 20, 16);
            };
            lblUpdate = Look.Line(54, 10, RW - 66, 20, 9.75f, Look.Head);
            lblUpdate.Font = Look.Bold(9.75f);
            upd.Controls.Add(lblUpdate);
            lblUpdateNote = Look.Para("", 54, 30, RW - 66, 36, 9f, Look.Dim);
            upd.Controls.Add(lblUpdateNote);
            btnUpdate = Look.Btn("Check for updates", 12, 72, RW - 24, 32, false);
            btnUpdate.Click += (s, e) => CheckUpdate(true);
            upd.Controls.Add(btnUpdate);
            upd.Controls.Add(Look.Text("Nothing is installed without your click.", T, 116, 9f, Look.Dim, false));
            p.Controls.Add(upd);

            p.Controls.Add(Section("About", R, 242));
            var about = new Card(R, 264, RW, 202, "") { AccessibleName = "About" };
            about.Controls.Add(Look.Para("It listens only for Tab and the keys you set. Other keys are ignored and never leave this PC.", T, 12, RW - 2 * T, 58, 9.75f, Look.Fg));
            about.Controls.Add(Look.Para("Messages and files are encrypted with keys made from the room code.", T, 74, RW - 2 * T, 36, 9f, Look.Dim));
            about.Controls.Add(Look.Text("PartySoundboard " + Updater.Current, T, 116, 9f, Look.Dim, false));
            var code = Look.Btn("See the code on GitHub", 12, 158, RW - 24, 32, false);
            code.Click += (s, e) => { try { Process.Start("https://github.com/LilWage/TabSound"); } catch { Status("Couldn't open the browser.", true); } };
            about.Controls.Add(code);
            p.Controls.Add(about);
            ShowUpdate();
            ShowRelay();
            Recolour();
        }

        // ---- pages and the line at the top

        public void ShowPage(int i)
        {
            if (i != 1)
            {
                sounds.Stop();
                if (sounds.StopRecording()) Status("The recording was thrown away, because you left the page.", true);
            }
            StopMatchKey();
            closeup.Away();
            why.Away();
            var open = cropper;
            cropper = null;
            opening++;
            if (status == Opening) status = "";
            page = i;
            for (int k = 0; k < pages.Length; k++) pages[k].Visible = k == i;
            rail.Chosen = i;
            if (i == 1) sounds.CanAskAgain = cfg.Refused.Count > 0;
            Header();
            if (open == null) return;
            if (i == 2) btnFace.Focus();
            Controls.Remove(open);
            Ui(open.Dispose); // not now: perhaps one of its buttons was just clicked
        }

        /// The page's name, and the line next to it as long as there is room before the page's own buttons.
        void Header()
        {
            lblTitle.Text = Titles[page];
            int wide = Look.Need(Titles[page], lblTitle.Font), left = 80 + wide + 10;
            int right = page == 0 && net.Room != null ? 64 + Look.At(chip).Left - 12 : page == 1 ? 64 + Look.At(btnAdd).Left - 12 : Wide - 16;
            Look.Put(lblTitle, new Rectangle(80, 13, wide, 30));
            Look.Put(lblStatus, new Rectangle(left, 20, right - left, 22));
            ShowStatus();
        }

        string Tagline()
        {
            if (page == 1) return "Tab and up to ten more keys. Changes are saved right away.";
            if (cropper != null) return "Choose what friends see, then click Use it.";
            if (page == 2) return "Changes are saved right away, on this PC only.";
            return net.Room == null ? "Make a room or join a friend's. Then press Tab." : "Press a key and everyone here hears it, even mid-game.";
        }

        void Status(string s, bool bad)
        {
            status = s ?? "";
            statusBad = bad;
            statusAt = DateTime.Now;
            ShowStatus();
        }

        void ShowStatus()
        {
            if (lblStatus == null) return;
            string t = status != "" ? status : Tagline();
            Color c = status == "" ? Look.Dim : statusBad ? Look.Bad : Look.AccLight;
            if (lblStatus.Text != t) lblStatus.Text = t;
            if (lblStatus.ForeColor != c) lblStatus.ForeColor = c;
        }

        /// Everything that keeps a colour of the palette takes the new one.
        void Recolour()
        {
            if (trkVol != null) trkVol.Accent = Look.Acc;
            if (lblVol != null) lblVol.ForeColor = Look.AccLight;
            if (lblColours != null) lblColours.Text = Look.Current.Name + ": " + Look.Current.Note;
            ShowStatus();
            if (sounds != null) sounds.ShowRows();
            Invalidate(true);
        }

        void KeysOn(bool on)
        {
            if (cfg.TabOn == on && chkTab.Checked == on && swLive.Checked == on) return;
            cfg.TabOn = on;
            chkTab.Checked = on;
            swLive.Checked = on;
            if (trayTab != null) trayTab.Checked = on;
            cfg.Save();
        }

        /// The name can be typed on the first page and in Settings: both show the same.
        void NameTyped(TextBox from)
        {
            var other = from == txtName ? txtName2 : txtName;
            if (other != null && other.Text != from.Text) other.Text = from.Text;
            cfg.Name = from.Text;
            net.Name = Net.Clean(from.Text);
            rail.Me = Net.Clean(from.Text);
            if (btnFace != null) btnFace.Set(Net.Clean(from.Text), album.Mine);
            RefreshFriends();
        }

        // ---- pictures

        void ChoosePicture()
        {
            using (var d = new OpenFileDialog { Title = "Choose a picture, GIF or video", Filter = FilmFile.Filter })
                if (d.ShowDialog(this) == DialogResult.OK) CutPicture(d.FileName);
        }

        const string Opening = "Opening the video…";
        volatile int opening; // goes up with each file and each page: a video that is ready later isn't wanted any more
        bool away;            // another window is in front

        /// Opens a photo, a GIF or a video, to choose the part of it that friends see.
        public void CutPicture(string file)
        {
            string why;
            byte[] gif;
            if (FilmFile.MayBeVideo(file)) { OpenVideo(file); return; }
            var photo = Picture.Open(file, out why, out gif);
            if (photo == null) { Status(why, true); return; }
            FilmFile film = null;
            try { if (gif != null) film = FilmFile.OfGif(gif, photo.Size); } catch (Exception) { } // then only its beginning
            Cut(photo, film);
        }

        void OpenVideo(string file)
        {
            ShowPage(2);
            int mine = ++opening;
            Status(Opening, false);
            FilmFile.Apart(() =>
            {
                Bitmap first;
                string why;
                var film = FilmFile.OfVideo(file, () => mine != opening, out first, out why);
                Ui(() =>
                {
                    if (mine == opening && film != null) { Cut(first, film); return; }
                    if (first != null) first.Dispose();
                    if (mine == opening) Status(why, true);
                });
            });
        }

        void Cut(Bitmap photo, FilmFile film)
        {
            ShowPage(2);
            cropper = new Cropper(photo, film, Net.Clean(cfg.Name), Look.At(pages[2])) { Paused = away };
            cropper.Used += (small, large) => { ShowPage(2); SetPicture(small, large); };
            cropper.Cancelled += () => ShowPage(2);
            Controls.Add(cropper);
            Look.Rescale(this, Look.Scale); // it is written in units, like everything
            pages[2].Visible = false;
            cropper.View.Focus();
            status = "";
            ShowStatus();
        }

        /// Your own picture from now on, small and large; null for none.
        public void SetPicture(byte[] b, byte[] large = null)
        {
            closeup.Away();
            why.Away();
            bool saved = album.SetMine(b, large);
            net.SetPicture(album.MyHash, album.MyLarge);
            rail.Face = album.Mine;
            btnFace.Set(Net.Clean(cfg.Name), album.Mine);
            RefreshFriends();
            feed.Invalidate();
            Status(!saved ? "Your picture couldn't be saved. Is the disk full?" : b == null ? "Removed. Friends see your first letter." : "That's your picture now.", !saved);
        }

        /// The picture with this hash, if it is here and may be shown.
        Portrait FaceOf(string hash)
        {
            if (string.IsNullOrEmpty(hash)) return null;
            if (IsMine(hash)) return album.Mine;
            if (cfg.Pictures != "on") return null;
            string small;
            return album.Find(hash) ?? (smaller.TryGetValue(hash, out small) ? album.Find(small) : null);
        }

        bool IsMine(string hash) { return hash == album.MyHash || (album.MyLarge != null && hash == album.MyLarge.Hash); }

        // ---- pictures that move, and the one under the mouse

        static readonly Rectangle OfferFace = new Rectangle(12, 42, 30, 30);

        void MovePictures()
        {
            long then = drawnAt, now = drawnAt = Portrait.Clock();
            if (WindowState == FormWindowState.Minimized) return;
            rail.Step(then, now);
            closeup.Step(then, now);
            if (page == 2) btnFace.Step(then, now);
            if (page != 0 || net.Room == null) return;
            lstFriends.Step(then, now);
            if (feed.Visible) feed.Step(then, now);
            var p = offer == null ? null : FaceOf(offer.Picture);
            if (p != null && p.Moved(then, now)) cardOffer.Invalidate(Look.Px(Rectangle.Inflate(OfferFace, 1, 1)));
        }

        /// The mouse is on a small picture, or no longer on one.
        void Closer(Control c, Rectangle at, string who, Func<Portrait> face)
        {
            if (face != null) for (var k = c; k != null && k != this; k = k.Parent) at.Offset(Look.At(k).Location);
            closeup.Show(c, at, who, face, new Size(Wide, High));
        }

        public Closeup Closeup { get { return closeup; } }
        public WhyCard Why { get { return why; } }

        /// The mouse is on the "?" of a friend who is connected through the relay, or no longer on one.
        void ShowWhy(Rectangle at, string[] row)
        {
            var reason = row == null ? RelayReason.None : FriendList.ReasonIn(row);
            var says = row == null ? null : WhyCard.Explain(reason, row[0].Substring(1));
            if (says == null) { why.Away(); return; }
            for (Control k = lstFriends; k != null && k != this; k = k.Parent) at.Offset(Look.At(k).Location);
            why.Show(at, row[0].Substring(1), says[0], says[1], WhyCard.CanTry(reason), new Size(Wide, High));
        }

        void TryDirectly(string[] row)
        {
            if (!WhyCard.CanTry(FriendList.ReasonIn(row)) || !net.TryAgain(row[6])) return;
            Status("Trying to reach " + row[0].Substring(1) + " directly…", false);
            RefreshFriends();
        }

        /// A friend's picture for the list; asks them for it if it isn't here yet.
        string Seen(FriendInfo f)
        {
            if (f.Large != null && !noPicture.Contains(f.Large.Hash))
            {
                if (smaller.Count > 200) smaller.Clear();
                smaller[f.Large.Hash] = f.Picture;
                // until the large one is here, the small one shows if that is here already
                bool here = IsMine(f.Large.Hash) || album.Find(f.Large.Hash) != null;
                if (cfg.Pictures == "on" && !here) net.Want(f.Large, f.Id);
                // one that moves takes a while, and can't come at all without a direct connection: the small one is there first
                if (here || !Picture.Moves(f.Large)) return FaceOf(f.Large.Hash) != null ? f.Large.Hash : "";
            }
            if (FaceOf(f.Picture) != null) return f.Picture;
            if (f.Picture != "" && cfg.Pictures == "on" && !noPicture.Contains(f.Picture)) net.Want(Picture.Ref(f.Picture), f.Id);
            return "";
        }

        void ShowPictures(bool on)
        {
            cfg.Pictures = on ? "on" : "off";
            cfg.Save();
            if (chkPictures.Checked != on) chkPictures.Checked = on;
            noPicture.Clear();
            RefreshFriends();
            RefreshOffers();
            feed.Invalidate();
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

        void CopyCode()
        {
            try { Clipboard.SetText(net.Room.Code); Status("Code copied. Send it to your friends.", false); }
            catch { Status("Couldn't copy. Try again.", true); }
        }

        public void OpenSounds() { sounds.CanAskAgain = cfg.Refused.Count > 0; ShowPage(1); }

        // ---- updates

        /// Asks GitHub for the latest version. Only a click goes on to install it.
        void CheckUpdate(bool clicked)
        {
            if (updating) return;
            updating = true;
            lastCheck = DateTime.UtcNow;
            string shown = btnUpdate.Text;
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
                    if (r == null) { AnswerOnButton("Can't check now", Look.Bad); Status("Couldn't ask GitHub for updates. Try again later.", true); }
                    else if (!Updater.IsNewer(r)) { AnswerOnButton("Latest version ✓", Look.GoodText); Status("No update: you have the latest version, " + Updater.Current + ".", false); }
                    else if (!r.Ready) { AnswerOnButton(r.Tag + " soon", Look.Warn); Status(r.Tag + " is still being prepared. Try again in a few minutes.", false); }
                    else if (Updater.Agreed(shown, r)) Update(r);
                    else Status(r.Tag + " is out. Click the button to install it.", false);
                });
            });
        }

        /// Says it on the button itself, for a few seconds.
        void AnswerOnButton(string text, Color c)
        {
            btnUpdate.Text = text;
            btnUpdate.ForeColor = c;
            answerUntil = DateTime.UtcNow.AddSeconds(5);
        }

        void ShowUpdate()
        {
            answerUntil = DateTime.MinValue;
            bool newer = Updater.IsNewer(latest) && latest.Ready;
            btnUpdate.Text = newer ? Updater.Offer(latest) : "Check for updates";
            Look.Strong(btnUpdate, newer);
            lblUpdate.Text = newer ? latest.Tag + " is ready" : latest != null ? "Up to date" : "Not checked yet";
            lblUpdateNote.Text = "You have " + Updater.Current + ". " + (newer ? "It restarts by itself, in the same room." : "It asks GitHub at start and every 12 hours.");
            rail.Pages[2].Badge = newer;
            if (btnUpdate.Parent != null) btnUpdate.Parent.Invalidate(Look.Px(new Rectangle(0, 0, 54, 54)));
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
                catch (UnauthorizedAccessException) { error = "This folder can't be changed. Download " + r.Tag + " from GitHub."; }
                catch (Exception ex) { error = "Not updated: " + ex.Message; }
                Ui(() =>
                {
                    updating = false;
                    if (error != null) { ShowUpdate(); Status(error, true); return; }
                    try { Updater.Restart(exe, local ? "--local" : ""); Quit(); }
                    catch { Status("Updated. Close PartySoundboard and open it again.", false); }
                });
            });
        }

        EventWaitHandle secondStart;
        volatile bool leaving;

        /// Opening PartySoundboard again while it runs brings this window up.
        public void ListenForSecondStart(EventWaitHandle again)
        {
            secondStart = again;
            var t = new Thread(() => { using (again) while (again.WaitOne() && !leaving) Ui(ShowUp); });
            t.IsBackground = true;
            t.Start();
        }

        // ---- room

        void JoinTyped()
        {
            string code = Room.Normalize(txtCode.Text);
            if (code == null) { Status("That isn't a room code. It looks like K7Q2-M9XD-4PTW.", true); return; }
            JoinRoom(new Room(code));
            txtCode.Text = "";
        }

        /// A new room. This PC remembers that it made it, for as long as the settings are there.
        public void CreateRoom()
        {
            var r = new Room(Room.NewCode());
            cfg.Made.Add(r.Topic);
            if (cfg.Made.Count > 20) cfg.Made.RemoveAt(0);
            JoinRoom(r);
        }

        public void JoinRoom(Room r)
        {
            net.Name = Net.Clean(txtName.Text);
            bool made = cfg.Made.Remove(r.Topic);
            if (made) cfg.Made.Add(r.Topic);
            net.Join(r, made);
            noPicture.Clear();
            codeShown = false;
            newCodeAsked = DateTime.MinValue;
            cfg.LastCode = r.Code;
            cfg.Save();
            ShowRoom();
        }

        /// The first click says what it does, the second one does it.
        void AskNewCode()
        {
            if (Math.Abs((DateTime.UtcNow - newCodeAsked).TotalSeconds) < 6) { NewCode(); return; }
            newCodeAsked = DateTime.UtcNow;
            Status("Get a new code? Friends have to join again. Click once more.", false);
        }

        /// Another room with a code nobody has yet. Friends get in only with that one, so whoever has the old code stays outside.
        public void NewCode()
        {
            offer = null;
            feed.Clear();
            CreateRoom();
            RefreshOffers();
            Status("New code. Click Copy and send it to your friends.", false);
        }

        /// Dots until it is clicked: anyone who sees the code, like in a stream, could come in.
        void ShowCode()
        {
            var r = net.Room;
            lblCode.Text = r == null || !codeShown ? Dots : r.Code;
            lblCode.AccessibleName = codeShown ? "Room code " + lblCode.Text : "Room code, hidden. Click to show it.";
        }

        public const string Dots = "••••-••••-••••";

        public void LeaveRoom()
        {
            cfg.LastCode = "";
            cfg.Save();
            net.Leave(0);
            offer = null;
            feed.Clear();
            ShowRoom();
            RefreshOffers();
            Status("You left the room.", false);
        }

        void ShowRoom()
        {
            var r = net.Room;
            ShowCode();
            pnlIn.Visible = r != null;
            pnlOut.Visible = r == null;
            RefreshFriends();
            if (pages != null) Header();
        }

        // ---- matches

        void NewMatch()
        {
            StopMatchKey();
            if (net.Room == null) Status("You're not in a room.", true);
            else if (unchecked(Environment.TickCount - matchAt) < 1000) return; // Enter held down, or a double click
            else if (net.Looking) Status("Still looking for whoever made the room. Try again in a moment.", true);
            else if (net.ResetMatch()) matchAt = Environment.TickCount;
            else Status("Only whoever made the room can start a new match.", true);
        }

        /// What was played lately, or how the matches before this one ended.
        void ShowPast(bool on)
        {
            closeup.Away();
            why.Away();
            past.Visible = on;
            feed.Visible = !on;
            recent.Title = recent.AccessibleName = on ? "Past matches" : "Recent plays";
            btnPast.Text = on ? "Recent plays" : "Past matches";
        }

        /// The totals as well. The first click says what it does, the second one does it: there is no way back.
        void AskNewTotal()
        {
            StopMatchKey();
            double asked = Math.Abs((DateTime.UtcNow - totalAsked).TotalSeconds);
            if (asked < .5) { totalAsked = DateTime.UtcNow; return; } // a double click is only one
            if (asked >= 6)
            {
                totalAsked = DateTime.UtcNow;
                Status("Set everyone's match and total to 0? Click once more.", false);
                return;
            }
            totalAsked = DateTime.MinValue;
            if (net.ResetMatch(true)) matchAt = Environment.TickCount;
            else Status("Only whoever made the room can reset the total.", true);
        }

        /// What it says when the counters begin again. `wait`: some friends don't know yet.
        static string Started(string who, bool me, bool all, bool wait)
        {
            if (wait) return (all ? "Reset." : "New match.") + " Some friends hear of it when the relay is back.";
            if (all) return me ? "All counters start at 0." : who == null ? "All counters started again at 0." : who + " set all counters to 0.";
            return me ? "New match: everyone starts at 0." : who == null ? "A new match started." : who + " started a new match.";
        }

        void ShowMatchKey()
        {
            string t = matchWaits ? "Press keys…" : matchKey.IsNone ? "Set a hotkey" : matchKey.Name;
            if (btnMatchKey.Text != t) btnMatchKey.Text = t;
            // as wide as the key is drawn, so it stays next to the button
            int wide = Math.Min(180, Math.Max(41, Look.Need(t, btnMatchKey.Font) - 2 * Look.Inset(btnMatchKey.Font) + 15));
            var at = new Rectangle(MatchX - 8 - wide, 5, wide, 26);
            if (Look.At(btnMatchKey) != at) Look.Put(btnMatchKey, at);
            btnMatchKey.ForeColor = matchWaits ? Look.AccLight : matchKey.IsNone ? Look.Dim : Look.Head;
            btnMatchKey.Lit = matchWaits;
            btnMatchKey.Empty = matchKey.IsNone;
            btnMatchKey.AccessibleName = matchKey.IsNone ? "Set a hotkey for a new match" : "Hotkey for a new match: " + matchKey.Name;
        }

        void WaitForMatchKey()
        {
            matchWaits = true;
            ShowMatchKey();
            Status("Press the key for a new match. Esc stops" + (matchKey.IsNone ? "." : ", Del removes it."), false);
        }

        void StopMatchKey()
        {
            if (!matchWaits) return;
            matchWaits = false;
            ShowMatchKey();
        }

        /// The key that starts a new match, or none. False, and it says why, if it can't be that one.
        public bool SetMatchKey(Combo c)
        {
            if (!c.IsNone)
            {
                var other = keys.FirstOrDefault(k => k.Key.Equals(c));
                string why = c.Vk == Combo.Tab.Vk ? "Tab plays your sound. Pick another key." : other != null ? c.Name + " is already used on the Sounds page."
                    : c.IsTyping ? "You'd press that while typing. Use Ctrl or Alt." : c.Mods == 0 && c.Problem() != null && Trigger.ModifierOf(c.Vk) == 0 ? "Hold Ctrl or Alt as well, or use an F-key." : c.Problem();
                if (why != null) { Status(why, true); return false; }
            }
            matchKey = c;
            sounds.Reserved = c;
            cfg.MatchKey = c.Save();
            cfg.Save();
            WatchKeys();
            StopMatchKey();
            ShowMatchKey();
            Status(c.IsNone ? "No hotkey for a new match." : c.Name + " starts a new match, also in a game.", false);
            return true;
        }

        bool TakeMatchKey(ref Message m, Keys keyData)
        {
            int vk = (int)(keyData & Keys.KeyCode);
            if (vk == 0x1B) { StopMatchKey(); Status("", false); return true; }
            if (Trigger.ModifierOf(vk) != 0) return true; // the other key is still to come
            var c = Combo.From(ref m, keyData);
            if (c.Mods == 0 && (vk == 0x2E || vk == 0x08) && c.Vk == vk) SetMatchKey(new Combo()); else SetMatchKey(c);
            return true;
        }

        static string Delay(FriendInfo f) { return f.Rtt >= 0 ? ", " + f.Rtt + " ms" : ""; }

        void RefreshFriends()
        {
            if (lstFriends == null) return;
            var rows = new List<string[]>();
            var list = net.Friends();
            if (net.Room == null) rows.Add(new[] { "Create a room or join one." });
            else
            {
                var back = net.RelayBack;
                rows.Add(new[] { "●" + Net.Clean(net.Name), "you", net.Presses.ToString(), album.MyHash, net.Match.ToString() });
                foreach (var f in list)
                    rows.Add(new[] { (f.Direct ? "●" : "○") + f.Name, f.Direct ? "direct" + Delay(f) : back != null ? "relay back " + back.Value.ToString("HH:mm") : "through the relay" + Delay(f), f.Presses.ToString(), Seen(f), f.Match.ToString(), ((int)f.Reason).ToString(), f.Id });
                if (list.Count == 0) rows.Add(new[] { back != null ? "Friends show up when the relay is back, at " + back.Value.ToString("HH:mm") + "." : "Waiting for friends to join… Send them the code above." });
            }
            lstFriends.ShowRows(rows.ToArray());

            // the numbers at the top
            int direct = list.Count(f => f.Direct), relay = list.Count - direct;
            string[] how = list.Count == 0 ? new[] { "Just you so far" } : relay == 0 ? new[] { direct + " direct" } : direct == 0 ? new[] { relay + " via relay" } : new[] { direct + " direct", "·", relay + " via relay" };
            Color[] colours = list.Count == 0 ? new[] { Look.Dim } : relay == 0 ? new[] { Look.GoodText } : direct == 0 ? new[] { Look.Warn } : new[] { Look.GoodText, Look.Dim, Look.Warn };
            stats.Set(0, (list.Count + 1).ToString(), "in the room", how, colours);
            int mine = net.Match, match = mine + list.Sum(f => f.Match), total = net.Presses + list.Sum(f => f.Presses);
            var most = list.OrderByDescending(f => f.Match).FirstOrDefault();
            string lead = match == 0 ? "nobody pressed yet" : most != null && most.Match > mine ? most.Name + " leads with " + most.Match : "you lead with " + mine;
            stats.Set(1, match.ToString(), (match == 1 ? "press" : "presses") + " this match", new[] { total + " in total · " + lead }, new[] { Look.Dim });
            if (net.Room != null)
            {
                bool may = net.CanReset;
                if (!may) StopMatchKey();
                btnMatch.Visible = btnMatchKey.Visible = btnTotal.Visible = may;
            }
            ShowVolume();
        }

        void ShowVolume() { if (stats != null) stats.Set(2, cfg.Volume + "%", "volume", new[] { "On this PC only" }, new[] { Look.Dim }); }

        /// Whether the relay still takes messages today.
        void ShowRelay()
        {
            if (lblRelay == null) return;
            var back = net.RelayBack;
            string t = back != null ? "Back at " + back.Value.ToString("HH:mm") : cfg.Hide ? "In use for all" : "Ready";
            Color c = back != null ? Look.Warn : Look.GoodText;
            if (lblRelay.Text != t) lblRelay.Text = t;
            if (lblRelay.ForeColor != c) lblRelay.ForeColor = c;
        }

        // ---- sounds

        /// What Tab plays, from the settings.
        void DescribeTab()
        {
            try { tab.Sound = Library.Describe(cfg.Sound); }
            catch { if (File.Exists(cfg.Sound)) tab.Alone = Path.GetFileName(cfg.Sound); }
            main = tab.Sound != null && tab.Sound.Ref.Hash != Sound.DefaultHash ? tab.Sound : null;
        }

        /// The Tab card on the Room page.
        void ShowTab()
        {
            if (lblTab == null) return;
            bool usual = tab.Sound != null && tab.Sound.Ref.Hash == Sound.DefaultHash;
            lblTab.Text = usual ? "scoreboard" : tab.Sound != null ? tab.Sound.Ref.Title : tab.Alone != "" ? tab.Alone : "File is gone";
            lblTab.ForeColor = tab.Sound != null || tab.Alone != "" ? Look.Head : Look.Bad;
            lblTabNote.Text = usual ? "The default: everyone has it" : tab.Sound != null ? SoundFormat.SizeText(tab.Sound.Ref.Size) + " · friends accept it once" : tab.Alone != "" ? "Only you hear this one" : "Choose it again in Sounds";
        }

        void ShareMine()
        {
            var m = main;
            net.SetMine(new[] { m == null ? null : m.Ref }.Concat(keys.Where(k => k.Sound != null && !k.Key.IsNone).Select(k => k.Sound.Ref)).Where(r => r != null && r.Hash != Sound.DefaultHash));
        }

        void WatchKeys() { trigger.Watch(new[] { Combo.Tab, matchKey }.Concat(keys.Where(k => k.Sound != null).Select(k => k.Key))); }

        void KeysChanged()
        {
            if (tab.Sound != null)
            {
                cfg.Sound = tab.Sound.Path;
                main = tab.Sound.Ref.Hash != Sound.DefaultHash ? tab.Sound : null;
                Sound.Prepare(cfg.Sound);
            }
            for (int i = 0; i < keys.Length; i++)
            {
                var k = keys[i];
                string file = k.Sound != null ? k.Sound.Name : k.Missing;
                cfg.Keys[i] = k.Key.IsNone && file == "" ? "" : k.Key.Save() + ":" + file;
            }
            cfg.Save();
            WatchKeys();
            ShareMine();
            ShowTab();
        }

        void PressTab() { var m = main; lastKey = "Tab"; net.Play(m == null ? null : m.Ref, false); }

        string lastKey = "";

        /// A key from the list was pressed.
        public void Press(Combo c)
        {
            if (c.IsNone) return;
            if (c.Equals(Combo.Tab)) { PressTab(); return; }
            if (c.Equals(matchKey)) { NewMatch(); return; }
            var k = keys.FirstOrDefault(x => x.Key.Equals(c) && x.Sound != null);
            if (k != null) { lastKey = c.Name; net.Play(k.Sound.Ref, true); }
        }

        void OnPlayed(string who, bool me, SoundRef s, bool extra, string face)
        {
            // what was played, for the list on the Room page: the key only for one's own presses and for Tab
            if (net.Room != null) feed.Add(me ? Net.Clean(net.Name) : who, me, s == null ? "scoreboard" : s.Title, me ? lastKey : extra ? "" : "Tab", face);
            string path = cfg.Sound, what = "it";
            if (s != null)
            {
                var m = main;
                var f = m != null && m.Ref.Hash == s.Hash ? m : library.Find(s.Hash);
                what = s.Title;
                if (extra && f == null && s.Hash == Sound.DefaultHash)
                {
                    // everyone has that one, perhaps not as a file
                    try { f = library.Default(); } catch { }
                }
                if (f != null && (extra || s.Hash != Sound.DefaultHash)) path = f.Path;
                else if (extra && me)
                {
                    // deleted by hand
                    foreach (var k in keys.Where(k => k.Sound != null && k.Sound.Ref.Hash == s.Hash)) { k.Missing = k.Sound.Name; k.Sound = null; }
                    sounds.ShowRows();
                    KeysChanged();
                    Status(what + " is gone. Choose it again in Sounds.", true);
                    return;
                }
                else if (extra)
                {
                    // nothing to play yet: their own Tab sound would be the wrong one
                    RefreshFriends();
                    Status(who + " played " + what + (cfg.Refused.Contains(s.Hash) ? ", which you refused." : net.IsWaiting(s.Hash) ? ", which is on its way." : ". Accept it to hear it."), false);
                    return;
                }
                else what = "it";
            }
            string err = Sound.Play(path, cfg.Volume);
            if (err != null && path == cfg.Sound && !File.Exists(path))
            {
                tab.Sound = null;
                tab.Alone = "";
                sounds.ShowRows();
                ShowTab();
                err = "The Tab sound is gone. Choose it again in Sounds.";
            }
            RefreshFriends();
            if (err != null) { Status(err, true); return; }
            if (!me) { Status(who + " played " + what + ".", false); return; }
            var friends = net.Friends();
            var back = net.RelayBack;
            if (net.Room == null) Status("Only you heard that: you're not in a room.", false);
            else if (back != null && friends.Any(f => !f.Direct)) Status((friends.Any(f => f.Direct) ? "Only direct friends heard it." : "No friend heard it.") + " The relay is back at " + back.Value.ToString("HH:mm") + ".", true);
            else if (friends.Count == 0) Status("Only you heard that: nobody else is here.", false);
            else Status("You played " + what + ".", false);
        }

        // ---- sounds from friends

        /// Sounds of friends that aren't here, weren't refused and aren't on their way.
        Offer Open(Offer o)
        {
            var left = o.Sounds.Where(x => x.Hash != Sound.DefaultHash && library.Find(x.Hash) == null && (main == null || main.Ref.Hash != x.Hash) && !cfg.Refused.Contains(x.Hash) && !net.IsWaiting(x.Hash)).ToArray();
            return left.Length == 0 ? null : new Offer { Id = o.Id, Name = o.Name, Picture = o.Picture, Sounds = left };
        }

        void RefreshOffers()
        {
            if (lblOffer == null || library == null) return;
            var all = net.Room == null ? new List<Offer>() : net.Shared().Select(Open).Where(o => o != null).ToList();
            // no sounds to ask about: then once, whether friends' pictures may show. That offer has no sounds.
            if (all.Count == 0 && net.Room != null && cfg.Pictures == "ask")
                all = net.Friends().Where(f => f.Picture != "").Select(f => new Offer { Id = f.Id, Name = f.Name, Sounds = new SoundRef[0] }).ToList();
            // the question stays the same until it is answered or its friend is gone
            var same = offer == null ? null : all.FirstOrDefault(o => o.Id == offer.Id);
            if (same == null || !same.Sounds.Select(x => x.Hash).SequenceEqual(offer.Sounds.Select(x => x.Hash)))
            {
                offer = same ?? all.FirstOrDefault();
                offerSince = DateTime.UtcNow;
            }
            int waiting = net.Waiting;
            bool face = offer != null && offer.Sounds.Length == 0;
            string what = offer == null ? "" : face ? "a picture" : offer.Sounds.Length == 1 ? offer.Sounds[0].Title : offer.Sounds.Length + " sounds";
            string size = offer == null ? "" : SoundFormat.SizeText(offer.Sounds.Sum(x => (long)x.Size));
            offerText = face ? offer.Name + " has a picture. Show friends' pictures?" : offer != null ? offer.Name + ": " + what + " (" + size + ")"
                : waiting > 0 ? "Getting " + (waiting == 1 ? "a sound" : waiting + " sounds") + "…" : "Sounds from friends show up here.";
            // the card: who shares what, with Accept and No; a bar while sounds arrive; or that nothing waits
            string text = offer != null ? offer.Name + (face ? " has " : " shares ") + what : waiting > 0 ? offerText : "Nothing waiting. A friend's new sound shows up here first.";
            string note = face ? "Show friends' pictures?" : offer != null ? size + " · fetched only if you accept" : waiting > 0 ? "From friends in this room" : "";
            var bounds = offer != null ? new Rectangle(50, 40, 207, 20) : waiting > 0 ? new Rectangle(12, 40, 245, 20) : new Rectangle(12, 40, 245, 40);
            var c = offer != null || waiting > 0 ? Look.Fg : Look.Dim;
            bool changed = lblOffer.Text != text || Look.At(lblOffer) != bounds;
            if (lblOffer.Text != text) lblOffer.Text = text;
            if (Look.At(lblOffer) != bounds) Look.Put(lblOffer, bounds);
            if (lblOffer.ForeColor != c) lblOffer.ForeColor = c;
            if (lblOfferNote.Text != note) lblOfferNote.Text = note;
            lblOfferNote.Visible = note != "";
            Look.Put(lblOfferNote, offer != null ? new Rectangle(50, 60, 207, 18) : new Rectangle(12, 60, 245, 18));
            getting.Visible = offer == null && waiting > 0;
            if (btnYes.Visible != (offer != null))
            {
                btnYes.Visible = btnNo.Visible = offer != null;
                changed = true;
            }
            if (changed) cardOffer.Invalidate(Look.Px(new Rectangle(0, 0, 50, 80))); // the dot and the picture

            // in the tray nobody sees that
            string key = offer == null ? "" : offer.Id + offer.Sounds.Length;
            if (tray.Visible && key != "" && key != balloonFor) tray.ShowBalloonTip(5000, text, "Click here to accept or refuse.", ToolTipIcon.None);
            balloonFor = key;
        }

        public void Answer(bool yes)
        {
            // a double-click must not answer the next question as well
            if (offer == null || (DateTime.UtcNow - offerSince).TotalMilliseconds < 500) return;
            var o = offer;
            offer = null;
            if (o.Sounds.Length == 0)
            {
                ShowPictures(yes);
                Status(yes ? "Friends' pictures show up in a moment." : "You see first letters. You can change that in Settings.", false);
                return;
            }
            if (yes) foreach (var s in o.Sounds) net.Want(s, o.Id);
            else
            {
                cfg.Refused.AddRange(o.Sounds.Select(x => x.Hash));
                if (cfg.Refused.Count > 300) cfg.Refused.RemoveRange(0, cfg.Refused.Count - 300);
                cfg.Save();
                Status("Refused. You can change that under Sounds.", false);
            }
            sounds.CanAskAgain = cfg.Refused.Count > 0;
            RefreshOffers();
        }

        void OnArrived(SoundRef s, byte[] data)
        {
            if (Picture.Is(s))
            {
                if (data == null) noPicture.Add(s.Hash);
                else if (cfg.Pictures == "on") album.Add(s.Hash, data, s.Ext == Picture.LargeExt);
                RefreshFriends();
                lstFriends.Invalidate(); // it may take the place of the small one
                feed.Invalidate();       // what was played earlier shows it too
                cardOffer.Invalidate(Look.Px(Rectangle.Inflate(OfferFace, 1, 1)));
                return;
            }
            SoundFile f = null;
            try { f = data == null ? null : library.AddReceived(data, s); }
            catch { Status(s.Title + " couldn't be saved. Is the disk full?", true); RefreshOffers(); return; }
            if (f == null) Status(s.Title + " didn't arrive. Accept it again to retry.", true);
            else { Sound.Prepare(f.Path); Status(s.Title + " is ready.", false); }
            RefreshOffers();
        }

        // ---- window

        /// False if there is no window to do it.
        bool Ui(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) { BeginInvoke(a); return true; } } catch { }
            return false;
        }

        /// While Sounds or the hotkey for a new match waits for a key, every key goes there, wherever the keyboard is.
        protected override bool ProcessCmdKey(ref Message m, Keys keyData)
        {
            if (sounds.IsCapturing && sounds.TakeKey(ref m, keyData)) return true;
            if (matchWaits) return TakeMatchKey(ref m, keyData);
            // Enter held down is one click, however slowly Windows repeats it: the second one can't be undone
            if (keyData == Keys.Enter && (m.LParam.ToInt64() & 0x40000000) != 0 && btnTotal != null && m.HWnd == btnTotal.Handle) return true;
            return base.ProcessCmdKey(ref m, keyData);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Look.Frame(this);
            if (!RawKeys.Register(Handle)) Status("Couldn't watch the keys.", true);
            // open now, so the first press is quick
            BeginInvoke((Action)(() => { Sound.Prepare(cfg.Sound); foreach (var k in keys) if (k.Sound != null) Sound.Prepare(k.Sound.Path); }));
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            var area = Screen.FromControl(this).WorkingArea;
            Suit(Look.Dpi(this), area);
            Location = new Point(area.X + (area.Width - Width) / 2, area.Y + Math.Max(0, (area.Height - Height) / 2));
        }

        /// As large as Windows is set to for that screen, or a little smaller if it wouldn't fit there.
        void Suit(int dpi, Rectangle area)
        {
            this.dpi = dpi;
            Size frame = Size - ClientSize;
            float fits = Math.Min((area.Width - frame.Width) / (float)Wide, (area.Height - frame.Height) / (float)High);
            Rescale(wish > 0 ? wish : Math.Max(1, Math.Min(dpi / 96f, fits)));
            if (wish <= 0) Look.Fit(this, area.Height); // a very low screen
        }

        public void Rescale(float scale)
        {
            if (AutoScroll) { AutoScrollPosition = Point.Empty; AutoScroll = false; }
            Look.Rescale(this, scale);
            var size = new Size(Look.Px(Wide), Look.Px(High));
            ClientSize = size;
            if (ClientSize != size) Size += size - ClientSize; // Windows gives each screen its own frame
            Header();
            Invalidate(true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var well = new System.Windows.Forms.Timer { Interval = 5000 };
            well.Tick += (s, ev) => { well.Dispose(); Worked(); };
            well.Start();
            if (screenshot == null) return;
            var t = new System.Windows.Forms.Timer { Interval = 2500 };
            t.Tick += (s, ev) =>
            {
                t.Stop();
                Snap(this, screenshot);
                Close();
            };
            t.Start();
        }

        void Worked()
        {
            if (worked) return;
            worked = true;
            if (WhenItWorks != null) WhenItWorks();
        }

        public static void Snap(Form f, string file)
        {
            using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(file); }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x00FF) // WM_INPUT
            {
                int vk;
                bool up;
                if (RawKeys.Read(m.LParam, out vk, out up))
                {
                    // typing in our own windows doesn't count
                    var c = trigger.Press(vk, up, RawKeys.Held(), DateTime.UtcNow);
                    if (!c.IsNone && cfg.TabOn && !RawKeys.OursInFront()) Press(c);
                }
            }
            if (m.Msg == 0x02E0 && pages != null && WindowState == FormWindowState.Normal) // WM_DPICHANGED: moved to a screen with another scale, or that was changed in Windows
            {
                var to = Rectangle.FromLTRB(Marshal.ReadInt32(m.LParam, 0), Marshal.ReadInt32(m.LParam, 4), Marshal.ReadInt32(m.LParam, 8), Marshal.ReadInt32(m.LParam, 12));
                Suit((int)((long)m.WParam & 0xFFFF), Screen.FromRectangle(to).WorkingArea);
                Location = to.Location;
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // only when the person closes the window: never in the way of Windows shutting down
            if (cfg.Tray && !quitting && screenshot == null && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                sounds.Stop();
                sounds.StopRecording();
                tray.Visible = true;
                Hide();
                if (!cfg.TrayTold)
                {
                    cfg.TrayTold = true;
                    tray.ShowBalloonTip(4000, "PartySoundboard is still running", "Your keys keep working. Click the icon to open it, or right-click it to quit.", ToolTipIcon.None);
                }
                cfg.Save();
                return;
            }
            cfg.Save();
            base.OnFormClosing(e);
        }

        /// Only now it is sure: before, another program can still stop Windows from shutting down, and then this one goes on.
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            // saying goodbye to friends can take a second or two: not in front of the person, as a window that hangs
            tray.Visible = false;
            tray.Dispose();
            Hide();
            // whoever opens it again from here on gets a new one, as soon as this one is gone
            leaving = true;
            if (secondStart != null) secondStart.Set();
            secondStart = null;
            sounds.StopRecording();
            uiTimer.Stop();
            frames.Stop();
            net.Dispose();
            Sound.Close();
            Look.Changed -= Recolour;
            Worked();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            Look.Changed -= Recolour;
            base.Dispose(disposing);
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(int process);

        /// There is another one already. True if it was just closing and is gone now, so that this one can start; false if it shows
        /// its window instead; null if it does neither. `one`: what only one of them can have; `show`: what the other one listens to.
        public static bool? OnlyOne(Mutex one, string show, int waitMs)
        {
            var since = Stopwatch.StartNew();
            bool told = false;
            do
            {
                EventWaitHandle other;
                bool there;
                try { there = EventWaitHandle.TryOpenExisting(show, out other); }
                catch (UnauthorizedAccessException) { return null; }
                if (there)
                    using (other)
                    {
                        if (told) return false; // it was told, and still listens: it isn't closing
                        other.Set();
                    }
                told = there;
                try { if (one.WaitOne(there ? 300 : 100)) return true; }
                catch (AbandonedMutexException) { return true; } // it ended without giving it back
            }
            while (since.ElapsedMilliseconds < waitMs);
            return null;
        }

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
            // still the old name: TabSound and PartySoundboard must not run side by side and play everything twice
            string name = "TabSound.One." + (Environment.UserName + Environment.GetEnvironmentVariable("PARTYSOUNDBOARD_DATA")).GetHashCode();
            using (var one = new Mutex(true, name, out first))
            {
                if (!first && !args.Contains("--allow-second"))
                {
                    // show the one that runs, also if it sits in the tray
                    AllowSetForegroundWindow(-1);
                    bool? alone = OnlyOne(one, name + ".show", 10000);
                    if (alone == null) MessageBox.Show("PartySoundboard is already running. Look for its icon in the tray, next to the clock.", "PartySoundboard");
                    if (alone != true) return;
                    first = true;
                }
                if (first && Updater.TakeNewName(Application.ExecutablePath, args)) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var form = new MainForm(args);
                if (first) form.WhenItWorks = () => Updater.CleanUp(Application.ExecutablePath);
                if (first) form.ListenForSecondStart(new EventWaitHandle(false, EventResetMode.AutoReset, name + ".show"));
                Application.Run(form);
            }
        }
    }
}

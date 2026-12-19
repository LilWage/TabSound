// The main window, the settings, and the start of the program.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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
        public string Name = "", Sound = "", LastCode = "";
        public int Volume = 70;
        public bool TabOn = true, Hide, Tray, TrayTold;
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
                    else if (k == "hide") s.Hide = v == "on";
                    else if (k == "volume") { if (int.TryParse(v, out n)) s.Volume = Math.Max(0, Math.Min(100, n)); }
                    else if (k == "tray") { s.Tray = v != "off"; s.TrayTold = v == "told"; }
                    else if (k == "tab") s.TabOn = v != "off";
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
            add("hide", Hide ? "on" : "off");
            add("volume", Volume.ToString());
            add("tray", !Tray ? "off" : TrayTold ? "told" : "on");
            add("tab", TabOn ? "on" : "off");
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
        public Color Accent = Color.White, Line = Color.Gray, Knob = Color.FromArgb(46, 51, 62);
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
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            // as in Windows 11: a thin line, and a round knob with a dot that grows under the mouse
            float y = Height / 2f, x = Pad + (Width - 2 * Pad) * value / 100f, r = 9, dot = drag ? 4.5f : over ? 6 : 5;
            using (var a = new Pen(Line, 4))
            using (var b = new Pen(Accent, 4))
            using (var k = new SolidBrush(Knob))
            using (var rim = new Pen(Look.Edge, 1))
            using (var d = new SolidBrush(Accent))
            {
                a.StartCap = a.EndCap = b.StartCap = b.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                g.DrawLine(a, Pad, y, Width - Pad, y);
                if (value > 0) g.DrawLine(b, Pad, y, x, y);
                g.FillEllipse(k, x - r, y - r, 2 * r, 2 * r);
                g.DrawEllipse(rim, x - r, y - r, 2 * r, 2 * r);
                g.FillEllipse(d, x - dot, y - dot, 2 * dot, 2 * dot);
            }
            if (Focused && ShowFocusCues) using (var f = new Pen(Accent, 2)) g.DrawEllipse(f, x - r - 2.5f, y - r - 2.5f, 2 * r + 5, 2 * r + 5);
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

    /// Who is in the room. Draws itself in one go, so it never flickers; the columns stay where they are whether
    /// it scrolls or not, and it stays where it was scrolled to.
    public class FriendList : Control
    {
        public const int Row = 24;
        string[][] rows = new string[0][]; // dot and name, connection, presses; or one text
        int top;
        readonly Font small = new Font("Segoe UI", 9f);

        public FriendList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public string[][] Rows { get { return rows; } }
        public int TopRow { get { return top; } }
        int Visible1 { get { return Height / Row; } }
        int MaxTop { get { return Math.Max(0, rows.Length - Visible1); } }

        public void ShowRows(string[][] r)
        {
            if (r.Length == rows.Length && r.Zip(rows, (a, b) => a.SequenceEqual(b)).All(x => x)) return;
            rows = r;
            top = Math.Min(top, MaxTop);
            Invalidate();
        }

        public void ScrollBy(int n)
        {
            int t = Math.Max(0, Math.Min(MaxTop, top + n));
            if (t == top) return;
            top = t;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ScrollBy(-Math.Sign(e.Delta)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.X >= Width - 12) ScrollBy(e.Y < Height / 2 ? -1 : 1); // on the bar
        }

        // the colours of the round pictures with a friend's first letter
        static readonly Color[] Faces = { Color.FromArgb(110, 160, 240), Color.FromArgb(222, 140, 214), Color.FromArgb(240, 178, 92), Color.FromArgb(128, 204, 128), Color.FromArgb(240, 128, 128), Color.FromArgb(160, 146, 240) };
        readonly Font letter = new Font("Segoe UI Semibold", 7.5f);

        /// The same colour for the same name, on every PC.
        static Color Face(string name)
        {
            int h = 0;
            foreach (char c in name) h = unchecked(h * 31 + c);
            return Faces[(h & 0x7fffffff) % Faces.Length];
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Look.Bg);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Look.Fill(g, BackColor, new RectangleF(0, 0, Width, Height), 8);
            var f = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            for (int i = 0; i < Visible1 && top + i < rows.Length; i++)
            {
                string[] t = rows[top + i];
                int y = i * Row;
                if (t.Length < 3) { TextRenderer.DrawText(g, t[0], Font, new Rectangle(10, y, Width - 28, Row), Look.Dim, f); continue; }
                string name = t[0].Substring(1);
                bool direct = t[0][0] == '●';
                // a round picture with the first letter, and a dot on it: filled when connected directly, a ring through the relay
                const float d = 18, b = 8;
                float cx = 9, cy = y + (Row - d) / 2;
                using (var face = new SolidBrush(Face(name))) g.FillEllipse(face, cx, cy, d, d);
                TextRenderer.DrawText(g, name.Length > 0 ? char.ToUpper(name[0]).ToString() : "?", letter, new Rectangle((int)cx, (int)cy, (int)d, (int)d), Look.Ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                float bx = cx + d - b + 1.5f, by = cy + d - b + 1.5f;
                using (var ring = new SolidBrush(BackColor)) g.FillEllipse(ring, bx - 2, by - 2, b + 4, b + 4);
                if (direct) using (var dot = new SolidBrush(Look.Acc)) g.FillEllipse(dot, bx, by, b, b);
                else using (var dot = new Pen(Look.Dim, 1.6f)) g.DrawEllipse(dot, bx + .8f, by + .8f, b - 1.6f, b - 1.6f);
                TextRenderer.DrawText(g, name, Font, new Rectangle(34, y, 156, Row), Look.Fg, f);
                TextRenderer.DrawText(g, t[1], small, new Rectangle(192, y, 112, Row), Look.Dim, f);
                TextRenderer.DrawText(g, t[2], Font, new Rectangle(304, y, Width - 304 - 14, Row), Look.Acc, f | TextFormatFlags.Right);
            }
            if (MaxTop == 0) return;
            int h = Math.Max(16, Height * Visible1 / rows.Length);
            Look.Fill(g, Look.Stroke, new RectangleF(Width - 7, 3 + (Height - 6 - h) * top / MaxTop, 4, h), 2);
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
                        return t.Length < 3 ? t[0] : t[0].Substring(1) + ", " + t[1] + ", pressed " + t[2];
                    }
                }

                public override Rectangle Bounds
                {
                    get { var l = parent.list; return Shown ? l.RectangleToScreen(new Rectangle(0, (i - l.top) * Row, l.Width, Row)) : Rectangle.Empty; }
                }
            }
        }
    }

    public class MainForm : Form
    {
        readonly Net net = new Net();
        readonly Settings cfg;
        readonly Trigger trigger = new Trigger();
        readonly Library library;
        readonly Binding[] keys = Enumerable.Range(0, SoundsWindow.Rows).Select(_ => new Binding()).ToArray();
        readonly string screenshot;
        readonly bool local;
        readonly Binding tab = new Binding { Key = Combo.Tab };
        /// The Tab sound, if it isn't the one everybody has and can be shared.
        volatile SoundFile main;
        SoundsWindow sounds;
        TextBox txtName, txtCode;
        Label lblCode, lblStatus, lblVol, lblOffer;
        FriendList lstFriends;
        Slider trkVol;
        CheckBox chkTab, chkHide, chkTray;
        NotifyIcon tray;
        MenuItem trayTab;
        Panel pnlOut, pnlIn;
        Button btnUpdate, btnYes, btnNo;
        System.Windows.Forms.Timer uiTimer;
        readonly Icon head = Look.AppIcon(new Size(40, 40));
        bool quitting, updating;
        Release latest;
        DateTime lastCheck = DateTime.MinValue, answerUntil = DateTime.MinValue, statusAt = DateTime.MinValue;
        Offer offer;                  // the one that is asked about right now
        DateTime offerSince;
        string balloonFor = "";

        public Net Network { get { return net; } }
        public SoundsWindow SoundsForm { get { return sounds; } }
        public Binding[] Bindings { get { return keys; } }
        public Binding TabKey { get { return tab; } }
        public Library Sounds { get { return library; } }
        public string OfferText { get { return lblOffer.Text; } }
        public string StatusText { get { return lblStatus.Text; } }
        public FriendList List { get { return lstFriends; } }

        public MainForm(string[] args)
        {
            cfg = Settings.Load();
            local = args.Contains("--local");
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--screenshot") screenshot = args[i + 1];
            Text = "PartySoundboard";
            ClientSize = new Size(420, 620);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Look.Bg;
            ForeColor = Look.Fg;
            DoubleBuffered = true;
            Font = new Font("Segoe UI", 10f);
            Icon = Look.AppIcon(SystemInformation.IconSize);

            library = new Library(Path.Combine(Settings.Folder(), "sounds"));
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
            DescribeTab();
            Build();
            sounds = new SoundsWindow(tab, keys, library);
            sounds.Changed += KeysChanged;
            sounds.Try += k => { string err = Sound.Play(k == tab ? cfg.Sound : k.Sound.Path, cfg.Volume); Status(err ?? "Only you heard that.", err != null); };
            sounds.AskAgain += () => { cfg.Refused.Clear(); cfg.Save(); RefreshOffers(); };
            WatchKeys();
            cfg.Trouble = () => Status(cfg.Unread ? "Your settings couldn't be read. Restart the app." : "Settings couldn't be saved: the file is in use.", true);
            if (cfg.Unread) cfg.Trouble();

            net.Name = Net.Clean(cfg.Name);
            net.Changed += () => Ui(() => { RefreshFriends(); RefreshOffers(); });
            net.Played += (who, me, s, extra) => Ui(() => OnPlayed(who, me, s, extra));
            net.Info += s => Ui(() => Status(s, true));
            net.Arrived += (s, data) => Ui(() => OnArrived(s, data));
            net.ReadMine = hash =>
            {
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
            RefreshOffers();
            // the rest of the folder can take a moment
            ThreadPool.QueueUserWorkItem(_ => { library.Load(); Ui(RefreshOffers); });

            uiTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            uiTimer.Tick += (s, e) =>
            {
                RefreshFriends();
                RefreshOffers();
                if (lblStatus.Text != "" && (DateTime.Now - statusAt).TotalSeconds > 6) lblStatus.Text = "";
                if (answerUntil != DateTime.MinValue && DateTime.UtcNow > answerUntil && !updating) ShowUpdate();
                if (!local && screenshot == null && (DateTime.UtcNow - lastCheck).TotalHours > 12) CheckUpdate(false);
            };
            uiTimer.Start();
            if (args.Contains("--after") && !args.Contains("--quiet")) Status("Updated to " + Updater.Current + ".", false);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageW(IntPtr h, int msg, IntPtr w, string l);

        // the picture beside the name, and the card at the bottom that sounds from friends appear on
        static readonly Rectangle Head = new Rectangle(18, 15, 40, 40), Footer = new Rectangle(12, 574, 396, 40);

        void Build()
        {
            Controls.Add(Look.Text("PartySoundboard", 64, 9, 17f, Look.Fg, true));
            btnUpdate = Look.Btn("Check for updates", 270, 14, 130, 28, false);
            btnUpdate.Font = new Font("Segoe UI", 9f);
            btnUpdate.Click += (s, e) => CheckUpdate(true);
            Controls.Add(btnUpdate);
            Controls.Add(Look.Text("Press a key and your friends hear it too.", 66, 42, 9.5f, Look.Dim, false));

            Controls.Add(Look.Text("Your name", 20, 74, 9f, Look.Dim, false));
            var name = new Field(20, 94, 380, 30);
            txtName = name.Box;
            txtName.AccessibleName = "Your name";
            txtName.Text = cfg.Name;
            txtName.MaxLength = 24;
            txtName.TextChanged += (s, e) => { cfg.Name = txtName.Text; net.Name = Net.Clean(txtName.Text); RefreshFriends(); };
            txtName.Leave += (s, e) => cfg.Save();
            Controls.Add(name);

            Controls.Add(Look.Text("Room", 20, 130, 9f, Look.Dim, false));
            pnlOut = new Panel { Location = new Point(20, 150), Size = new Size(380, 86), BackColor = Look.Bg };
            var create = Look.Btn("Create a room", 0, 0, 380, 34, true);
            create.Click += (s, e) => JoinRoom(new Room(Room.NewCode()));
            pnlOut.Controls.Add(create);
            var code = new Field(0, 47, 262, 34);
            pnlOut.Controls.Add(code);
            txtCode = code.Box;
            txtCode.AccessibleName = "A friend's room code";
            txtCode.CharacterCasing = CharacterCasing.Upper;
            txtCode.HandleCreated += (s, e) => SendMessageW(txtCode.Handle, 0x1501, (IntPtr)1, "or paste a friend's code"); // grey hint
            txtCode.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; JoinTyped(); } };
            var join = Look.Btn("Join", 270, 47, 110, 34, false);
            join.Click += (s, e) => JoinTyped();
            pnlOut.Controls.Add(join);
            Controls.Add(pnlOut);

            pnlIn = new Panel { Location = new Point(20, 150), Size = new Size(380, 86), BackColor = Look.Bg, Visible = false };
            lblCode = Look.Line(0, 0, 380, 34, 20f, Look.Acc);
            lblCode.Font = new Font("Consolas", 20f, FontStyle.Bold);
            lblCode.Cursor = Cursors.Hand;
            lblCode.Click += (s, e) => CopyCode();
            new ToolTip().SetToolTip(lblCode, "Click to copy");
            pnlIn.Controls.Add(lblCode);
            pnlIn.Controls.Add(Look.Text("Send this code to your friends.", 2, 33, 9f, Look.Dim, false));
            var copy = Look.Btn("Copy code", 0, 52, 185, 32, false);
            copy.Click += (s, e) => CopyCode();
            pnlIn.Controls.Add(copy);
            var leave = Look.Btn("Leave room", 195, 52, 185, 32, false);
            leave.Click += (s, e) => LeaveRoom();
            pnlIn.Controls.Add(leave);
            Controls.Add(pnlIn);

            Controls.Add(Look.Text("In the room", 20, 242, 9f, Look.Dim, false));
            Controls.Add(Look.Text("Pressed", 340, 242, 9f, Look.Dim, false));
            lstFriends = new FriendList { Location = new Point(20, 262), Size = new Size(380, 5 * FriendList.Row), BackColor = Look.Box, ForeColor = Look.Fg, Font = new Font("Segoe UI", 10.5f), AccessibleName = "In the room" };
            Controls.Add(lstFriends);

            var play = Look.Btn("Play Tab for all", 20, 394, 185, 34, true);
            play.Click += (s, e) => PressTab();
            Controls.Add(play);
            var more = Look.Btn("Sounds…", 215, 394, 185, 34, false);
            more.Click += (s, e) => OpenSounds();
            Controls.Add(more);

            Controls.Add(Look.Text("Volume", 20, 442, 9f, Look.Dim, false));
            trkVol = new Slider { Location = new Point(78, 435), Size = new Size(274, 32), Value = cfg.Volume, BackColor = Look.Bg, Accent = Look.Acc, Line = Look.Stroke, AccessibleName = "Volume" };
            lblVol = Look.Line(356, 441, 44, 20, 9.5f, Look.Fg);
            lblVol.TextAlign = ContentAlignment.TopRight;
            lblVol.Text = cfg.Volume + "%";
            trkVol.Changed += () => { cfg.Volume = trkVol.Value; Sound.SetVolume(cfg.Volume); lblVol.Text = trkVol.Value + "%"; };
            trkVol.Released += () => cfg.Save();
            Controls.Add(trkVol);
            Controls.Add(lblVol);

            chkTab = new Toggle("Keys play sounds for everyone", 20, 472, cfg.TabOn);
            chkTab.CheckedChanged += (s, e) => { cfg.TabOn = trayTab.Checked = chkTab.Checked; cfg.Save(); };
            Controls.Add(chkTab);
            chkTray = new Toggle("Closing hides it in the tray", 20, 496, cfg.Tray);
            chkTray.CheckedChanged += (s, e) => { cfg.Tray = chkTray.Checked; cfg.Save(); };
            Controls.Add(chkTray);
            chkHide = new Toggle("Hide my internet address from friends (a bit slower)", 20, 520, cfg.Hide);
            chkHide.CheckedChanged += (s, e) =>
            {
                cfg.Hide = chkHide.Checked;
                cfg.Save();
                net.SetHidden(cfg.Hide);
                if (net.Room != null) Status(cfg.Hide ? "Hidden. Your presses go through the relay now." : "Connecting to your friends directly again.", false);
            };
            Controls.Add(chkHide);

            lblStatus = Look.Line(20, 550, 380, 20, 9.5f, Look.Acc);
            Controls.Add(lblStatus);
            lblOffer = Look.Line(20, 585, 230, 20, 9.5f, Look.Dim);
            Controls.Add(lblOffer);
            btnYes = Look.Btn("Accept", 256, 580, 76, 28, true);
            btnYes.Visible = false;
            btnYes.Click += (s, e) => Answer(true);
            Controls.Add(btnYes);
            btnNo = Look.Btn("No", 338, 580, 62, 28, false);
            btnNo.Visible = false;
            btnNo.Click += (s, e) => Answer(false);
            Controls.Add(btnNo);

            // seen only while the window is hidden
            trayTab = new MenuItem("Keys play sounds", (s, e) => chkTab.Checked = !chkTab.Checked) { Checked = cfg.TabOn };
            var open = new MenuItem("Open PartySoundboard", (s, e) => ShowUp()) { DefaultItem = true };
            tray = new NotifyIcon { Text = "PartySoundboard", Icon = Look.AppIcon(SystemInformation.SmallIconSize), ContextMenu = new ContextMenu(new[] {
                open, new MenuItem("Play Tab for all", (s, e) => PressTab()), trayTab, new MenuItem("-"), new MenuItem("Quit", (s, e) => Quit()) }) };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowUp(); };
            tray.BalloonTipClicked += (s, e) => ShowUp();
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
            try { Clipboard.SetText(lblCode.Text); Status("Code copied.", false); }
            catch { Status("Couldn't copy. Try again.", true); }
        }

        public void OpenSounds() { sounds.CanAskAgain = cfg.Refused.Count > 0; sounds.ShowNextTo(this); }

        // ---- updates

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
                    if (r == null) { AnswerOnButton("Can't check now", Look.Bad); Status("Couldn't ask GitHub for updates. Try again later.", true); }
                    else if (!Updater.IsNewer(r)) { AnswerOnButton("Latest version ✓", Look.Acc); Status("No update: you have the latest version, " + Updater.Current + ".", false); }
                    else if (!r.Ready) { AnswerOnButton(r.Tag + " soon", Look.Acc); Status(r.Tag + " is still being prepared. Try again in a few minutes.", false); }
                    else Update(r);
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
            btnUpdate.Text = newer ? "Update to " + latest.Tag : "Check for updates";
            Look.Strong(btnUpdate, newer);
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

        /// Opening PartySoundboard again while it runs brings this window up.
        public void ListenForSecondStart(EventWaitHandle again)
        {
            var t = new Thread(() => { while (true) { again.WaitOne(); Ui(ShowUp); } });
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

        public void JoinRoom(Room r)
        {
            net.Name = Net.Clean(txtName.Text);
            net.Join(r);
            cfg.LastCode = r.Code;
            cfg.Save();
            ShowRoom();
        }

        public void LeaveRoom()
        {
            cfg.LastCode = "";
            cfg.Save();
            net.Leave(0);
            offer = null;
            ShowRoom();
            RefreshOffers();
            Status("You left the room.", false);
        }

        void ShowRoom()
        {
            var r = net.Room;
            if (r != null) lblCode.Text = r.Code;
            pnlIn.Visible = r != null;
            pnlOut.Visible = r == null;
            RefreshFriends();
        }

        void RefreshFriends()
        {
            if (lstFriends == null) return;
            var rows = new List<string[]>();
            if (net.Room == null) rows.Add(new[] { "Create a room or join one." });
            else
            {
                var list = net.Friends();
                var back = net.RelayBack;
                rows.Add(new[] { "●" + Net.Clean(net.Name), "you", net.Presses.ToString() });
                foreach (var f in list)
                    rows.Add(new[] { (f.Direct ? "●" : "○") + f.Name, f.Direct ? "direct" + (f.Rtt >= 0 ? ", " + f.Rtt + " ms" : "") : back != null ? "relay back " + back.Value.ToString("HH:mm") : "through the relay", f.Presses.ToString() });
                if (list.Count == 0) rows.Add(new[] { back != null ? "Friends show up when the relay is back, at " + back.Value.ToString("HH:mm") + "." : "Waiting for friends to join…" });
            }
            lstFriends.ShowRows(rows.ToArray());
        }

        // ---- sounds

        /// What Tab plays, from the settings.
        void DescribeTab()
        {
            try { tab.Sound = Library.Describe(cfg.Sound); }
            catch { if (File.Exists(cfg.Sound)) tab.Alone = Path.GetFileName(cfg.Sound); }
            main = tab.Sound != null && tab.Sound.Ref.Hash != Sound.DefaultHash ? tab.Sound : null;
        }
        void ShareMine()
        {
            var m = main;
            net.SetMine(new[] { m == null ? null : m.Ref }.Concat(keys.Where(k => k.Sound != null && !k.Key.IsNone).Select(k => k.Sound.Ref)).Where(r => r != null && r.Hash != Sound.DefaultHash));
        }

        void WatchKeys() { trigger.Watch(new[] { Combo.Tab }.Concat(keys.Where(k => k.Sound != null).Select(k => k.Key))); }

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
        }

        void PressTab() { var m = main; net.Play(m == null ? null : m.Ref, false); }

        /// A key from the list was pressed.
        public void Press(Combo c)
        {
            if (c.IsNone) return;
            if (c.Equals(Combo.Tab)) { PressTab(); return; }
            var k = keys.FirstOrDefault(x => x.Key.Equals(c) && x.Sound != null);
            if (k != null) net.Play(k.Sound.Ref, true);
        }

        void OnPlayed(string who, bool me, SoundRef s, bool extra)
        {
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
            return left.Length == 0 ? null : new Offer { Id = o.Id, Name = o.Name, Sounds = left };
        }

        void RefreshOffers()
        {
            if (lblOffer == null || library == null) return;
            var all = net.Room == null ? new List<Offer>() : net.Shared().Select(Open).Where(o => o != null).ToList();
            // the question stays the same until it is answered or its friend is gone
            var same = offer == null ? null : all.FirstOrDefault(o => o.Id == offer.Id);
            if (same == null || !same.Sounds.Select(x => x.Hash).SequenceEqual(offer.Sounds.Select(x => x.Hash)))
            {
                offer = same ?? all.FirstOrDefault();
                offerSince = DateTime.UtcNow;
            }
            int waiting = net.Waiting;
            string text = offer != null ? offer.Name + ": " + (offer.Sounds.Length == 1 ? offer.Sounds[0].Title : offer.Sounds.Length + " sounds") + " (" + SoundFormat.SizeText(offer.Sounds.Sum(x => (long)x.Size)) + ")"
                : waiting > 0 ? "Getting " + (waiting == 1 ? "a sound" : waiting + " sounds") + "…" : "Sounds from friends show up here.";
            var c = offer != null ? Look.Fg : Look.Dim;
            if (lblOffer.Text != text) lblOffer.Text = text;
            if (lblOffer.ForeColor != c) lblOffer.ForeColor = c;
            if (btnYes.Visible != (offer != null))
            {
                btnYes.Visible = btnNo.Visible = offer != null;
                Invalidate(Scrolled(new Rectangle(Footer.X, Footer.Y, 6, Footer.Height))); // the mark that a friend asks
            }

            // in the tray nobody sees that
            string key = offer == null ? "" : offer.Id + offer.Sounds.Length;
            if (tray.Visible && key != "" && key != balloonFor) tray.ShowBalloonTip(5000, offer.Name + " shares " + (offer.Sounds.Length == 1 ? offer.Sounds[0].Title : offer.Sounds.Length + " sounds"), "Click here to accept or refuse.", ToolTipIcon.None);
            balloonFor = key;
        }

        public void Answer(bool yes)
        {
            // a double-click must not answer the next question as well
            if (offer == null || (DateTime.UtcNow - offerSince).TotalMilliseconds < 500) return;
            var o = offer;
            offer = null;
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
            SoundFile f = null;
            try { f = data == null ? null : library.AddReceived(data, s); }
            catch { Status(s.Title + " couldn't be saved. Is the disk full?", true); RefreshOffers(); return; }
            if (f == null) Status(s.Title + " didn't arrive. Accept it again to retry.", true);
            else { Sound.Prepare(f.Path); Status(s.Title + " is ready.", false); }
            RefreshOffers();
        }

        // ---- window

        void Status(string s, bool bad)
        {
            lblStatus.ForeColor = bad ? Look.Bad : Look.Acc;
            lblStatus.Text = s;
            statusAt = DateTime.Now;
        }

        void Ui(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
        }

        Rectangle Scrolled(Rectangle r) { r.Offset(AutoScrollPosition); return r; }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.DrawIcon(head, Scrolled(Head));
            var card = Scrolled(Footer);
            Look.Fill(g, Look.Card, card, 8);
            if (offer != null) Look.Fill(g, Look.Acc, new RectangleF(card.X, card.Y + 9, 3, card.Height - 18), 1.5f);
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
            if (Height <= area.Height) return;
            Look.Fit(this, area.Height);
            Top = area.Top;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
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
                    if (!c.IsNone && chkTab.Checked && !RawKeys.OursInFront()) Press(c);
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
                sounds.Hide();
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
            // still the old name: TabSound and PartySoundboard must not run side by side and play everything twice
            string name = "TabSound.One." + (Environment.UserName + Environment.GetEnvironmentVariable("PARTYSOUNDBOARD_DATA")).GetHashCode();
            using (new Mutex(true, name, out first))
            {
                if (!first && !args.Contains("--allow-second"))
                {
                    // show the one that runs, also if it sits in the tray
                    try { AllowSetForegroundWindow(-1); using (var other = EventWaitHandle.OpenExisting(name + ".show")) other.Set(); }
                    catch { MessageBox.Show("PartySoundboard is already running. Look for its icon in the tray, next to the clock.", "PartySoundboard"); }
                    return;
                }
                if (first && Updater.TakeNewName(Application.ExecutablePath, args)) return;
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

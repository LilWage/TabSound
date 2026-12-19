// How every window looks: the colours, the dark window frame, and the controls that draw themselves (buttons,
// switches, text fields). Each control keeps the behaviour of the Windows control it is made from, so the keyboard and
// screen readers work as usual.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PartySoundboard
{
    /// Colours and controls that all windows share.
    public static class Look
    {
        public static readonly Color Bg = Color.FromArgb(19, 21, 26), Card = Color.FromArgb(26, 29, 36), Box = Color.FromArgb(31, 35, 43),
            Hover = Color.FromArgb(40, 45, 55), Down = Color.FromArgb(24, 27, 33), Lip = Color.FromArgb(11, 12, 15),
            Edge = Color.FromArgb(55, 61, 72),       // quiet lines around things that are clear without them
            Stroke = Color.FromArgb(100, 109, 124),  // lines that must be seen (3:1 or more against Bg and Box)
            Fg = Color.FromArgb(232, 235, 240), Dim = Color.FromArgb(138, 147, 160), Faint = Color.FromArgb(84, 91, 104),
            Acc = Color.FromArgb(53, 208, 186), AccHover = Color.FromArgb(96, 222, 204), AccDown = Color.FromArgb(42, 182, 163),
            Ink = Color.FromArgb(5, 20, 17), Bad = Color.FromArgb(255, 120, 110);

        public const float Radius = 6;

        public static Label Text(string t, int x, int y, float size, Color c, bool bold)
        {
            return new Label { Text = t, Location = new Point(x, y), AutoSize = true, ForeColor = c, BackColor = Color.Transparent, UseMnemonic = false,
                Font = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size) };
        }

        /// Text that changes: its place and size never do; what doesn't fit ends in "…".
        public static Label Line(int x, int y, int w, int h, float size, Color c)
        {
            var l = Text("", x, y, size, c, false);
            l.AutoSize = false;
            l.Size = new Size(w, h);
            l.AutoEllipsis = true;
            return l;
        }

        public static RoundButton Btn(string t, int x, int y, int w, int h, bool strong)
        {
            return new RoundButton { Text = t, Location = new Point(x, y), Size = new Size(w, h), Strong = strong,
                Font = new Font(strong ? "Segoe UI Semibold" : "Segoe UI", 9.5f) };
        }

        public static void Strong(Button b, bool strong)
        {
            var r = b as RoundButton;
            if (r != null) r.Strong = strong;
        }

        /// On a low screen (or one with large text) the window gets a scroll bar instead of going past the edge.
        public static void Fit(Form f, int room)
        {
            if (f.Height <= room) return;
            int content = f.ClientSize.Height, frame = f.Height - content;
            f.ClientSize = new Size(f.ClientSize.Width + SystemInformation.VerticalScrollBarWidth, Math.Max(200, room - frame));
            f.AutoScroll = true;
            f.AutoScrollMinSize = new Size(0, content);
        }

        public static Icon AppIcon(Size size)
        {
            using (var f = typeof(Look).Assembly.GetManifestResourceStream("PartySoundboard.ico"))
                return f == null ? SystemIcons.Application : new Icon(f, size);
        }

        // ---- drawing

        /// A rectangle with round corners.
        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, Color c, RectangleF r, float radius)
        {
            using (var p = Round(r, radius))
            using (var b = new SolidBrush(c))
                g.FillPath(b, p);
        }

        /// A line around r; r is where the middle of the line goes.
        public static void Outline(Graphics g, Color c, float width, RectangleF r, float radius, bool dashed)
        {
            using (var p = Round(r, radius))
            using (var pen = new Pen(c, width))
            {
                if (dashed) pen.DashPattern = new[] { 3f, 2.5f };
                g.DrawPath(pen, p);
            }
        }

        /// The ring that shows where the keyboard is. Only drawn after the keyboard was used, as Windows does.
        public static void Focus(Graphics g, Color c, RectangleF r, float radius) { Outline(g, c, 2, r, radius, false); }

        // ---- the window frame

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string list);

        /// A dark title bar (Windows 10 1809 and later), in the window's own colour with round corners on Windows 11.
        /// Older Windows keeps its usual frame.
        public static void Frame(Form f)
        {
            try
            {
                int on = 1;
                if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4); // 19: before Windows 10 2004
                int round = 2, border = Colorref(Edge), caption = Colorref(Bg), text = Colorref(Fg);
                DwmSetWindowAttribute(f.Handle, 33, ref round, 4);
                DwmSetWindowAttribute(f.Handle, 34, ref border, 4);
                DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);
                DwmSetWindowAttribute(f.Handle, 36, ref text, 4);
                SetWindowTheme(f.Handle, "DarkMode_Explorer", null); // dark scroll bars, for a low screen
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        static int Colorref(Color c) { return c.R | c.G << 8 | c.B << 16; }
    }

    /// A button in the app's own look: round corners, and a look for hover, pressed, disabled and keyboard focus.
    public class RoundButton : Button
    {
        public enum Kinds { Plain, Key, Play, Clear }

        static ToolTip tip;
        bool strong, over, down, empty, lit, clipped;
        Kinds kind;

        public RoundButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Opaque, false);
            FlatStyle = FlatStyle.Flat;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent; // the corners show what is behind
            ForeColor = Look.Fg;
        }

        /// Filled with the accent colour: the main thing to do.
        public bool Strong
        {
            get { return strong; }
            set { strong = value; ForeColor = value ? Look.Ink : Look.Fg; Invalidate(); }
        }

        /// Drawn as a key on a keyboard, or as a play or clear symbol.
        public Kinds Kind { get { return kind; } set { if (kind != value) { kind = value; Invalidate(); } } }

        /// Nothing chosen yet: a dashed outline instead of a filled button.
        public bool Empty { get { return empty; } set { if (empty != value) { empty = value; Invalidate(); } } }

        /// Outlined in the accent colour, e.g. while it waits for a key.
        public bool Lit { get { return lit; } set { if (lit != value) { lit = value; Invalidate(); } } }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            over = true;
            Invalidate();
            if (clipped)
            {
                if (tip == null) tip = new ToolTip();
                tip.SetToolTip(this, Text); // the whole name of what ends in "…"
            }
            else if (tip != null) tip.SetToolTip(this, null);
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture && down) { down = false; Invalidate(); } }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            // first, because the click can open a window that stays until it is closed
            if (down) { down = false; Invalidate(); }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaintBackground(e); // what is behind the round corners
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            bool on = Enabled, focus = Focused && ShowFocusCues;
            Color text = on ? ForeColor : Look.Faint;
            int lip = 0;

            if (!on && kind != Kinds.Key && !strong)
            {
                // nothing to do here: only a faint outline
                Look.Outline(g, Look.Box, 1, r, Look.Radius, false);
            }
            else if (empty && !lit)
            {
                if (over || down) Look.Fill(g, down ? Look.Down : Look.Box, r, Look.Radius);
                Look.Outline(g, over ? Look.Dim : Look.Stroke, 1, r, Look.Radius, !over);
            }
            else if (strong)
            {
                Look.Fill(g, !on ? Look.Box : down ? Look.AccDown : over ? Look.AccHover : Look.Acc, new RectangleF(0, 0, Width, Height), Look.Radius + .5f);
                if (!on) text = Look.Dim;
            }
            else if (kind == Kinds.Key)
            {
                // a key: its top, and below it the side, which gets shorter while it is pressed
                lip = down ? 1 : 3;
                Look.Fill(g, Look.Lip, new RectangleF(0, 0, Width, Height), Look.Radius + .5f);
                var top = new RectangleF(0.5f, 0.5f + (3 - lip), Width - 1, Height - 4);
                Look.Fill(g, over ? Look.Hover : Look.Box, top, Look.Radius);
                Look.Outline(g, lit ? Look.Acc : Look.Edge, lit ? 1.5f : 1, top, Look.Radius, false);
            }
            else
            {
                Look.Fill(g, down ? Look.Down : over ? Look.Hover : Look.Box, r, Look.Radius);
                Look.Outline(g, lit ? Look.Acc : over ? Look.Stroke : Look.Edge, lit ? 1.5f : 1, r, Look.Radius, false);
            }

            if (kind == Kinds.Play || kind == Kinds.Clear) Symbol(g, !on ? Look.Faint : !over ? Look.Fg : kind == Kinds.Play ? Look.Acc : Look.Bad);
            else
            {
                bool cap = lip > 0;
                var box = new Rectangle(0, cap ? 3 - lip - 1 : 0, Width, Height - (cap ? 3 : 0));
                bool left = TextAlign == ContentAlignment.MiddleLeft;
                if (left) { box.X += 10; box.Width -= 18; } else { box.X += 4; box.Width -= 8; }
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding
                    | (left ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) | (AutoEllipsis ? TextFormatFlags.EndEllipsis : 0);
                TextRenderer.DrawText(g, Text, Font, box, text, flags);
                clipped = AutoEllipsis && TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width > box.Width;
            }

            if (focus) Look.Focus(g, strong ? Look.Ink : Look.Acc, new RectangleF(2, 2, Width - 4, Height - 4), Look.Radius - 1.5f);
        }

        /// ▶ or ✕, drawn instead of written, so they are sharp and large enough.
        void Symbol(Graphics g, Color c)
        {
            float x = Width / 2f, y = Height / 2f;
            if (kind == Kinds.Play)
            {
                var t = new[] { new PointF(x - 3.5f, y - 5.5f), new PointF(x + 5.5f, y), new PointF(x - 3.5f, y + 5.5f) };
                using (var b = new SolidBrush(c)) g.FillPolygon(b, t);
                using (var p = new Pen(c, 1.5f) { LineJoin = LineJoin.Round }) g.DrawPolygon(p, t);
                return;
            }
            using (var p = new Pen(c, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(p, x - 4.5f, y - 4.5f, x + 4.5f, y + 4.5f);
                g.DrawLine(p, x + 4.5f, y - 4.5f, x - 4.5f, y + 4.5f);
            }
        }
    }

    /// An on/off switch, as in the Windows settings. It is still a CheckBox, for the keyboard and screen readers.
    public class Toggle : CheckBox
    {
        const int TrackW = 36, TrackH = 18, TrackX = 2, TextX = 48;
        bool over;

        public Toggle(string text, int x, int y, bool on)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = false;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            ForeColor = Look.Fg;
            Font = new Font("Segoe UI", 10f);
            Text = text;
            Checked = on;
            Location = new Point(x, y);
            Size = new Size(TextX + TextRenderer.MeasureText(text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width + 4, 22);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float top = (Height - TrackH) / 2f;
            var track = new RectangleF(TrackX, top, TrackW, TrackH);
            float knob = over ? 14 : 12, cx = Checked ? track.Right - TrackH / 2f : track.X + TrackH / 2f, cy = top + TrackH / 2f;
            if (Checked) Look.Fill(g, over ? Look.AccHover : Look.Acc, track, TrackH / 2f);
            else
            {
                Look.Fill(g, over ? Look.Hover : Look.Box, track, TrackH / 2f);
                Look.Outline(g, over ? Look.Dim : Look.Stroke, 1, new RectangleF(track.X + .5f, track.Y + .5f, track.Width - 1, track.Height - 1), TrackH / 2f, false);
            }
            using (var b = new SolidBrush(Checked ? Look.Ink : over ? Look.Fg : Look.Dim)) g.FillEllipse(b, cx - knob / 2, cy - knob / 2, knob, knob);
            if (Focused && ShowFocusCues) Look.Focus(g, Look.Acc, RectangleF.Inflate(track, 2, 2), TrackH / 2f + 2);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(TextX, 0, Width - TextX, Height), Enabled ? ForeColor : Look.Dim,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    /// A text box in a round frame. The line along its bottom turns to the accent colour while one types in it.
    public class Field : Control
    {
        public readonly TextBox Box;
        bool over;

        public Field(int x, int y, int w, int h)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false); // the box inside takes the focus
            TabStop = false;
            Location = new Point(x, y);
            Size = new Size(w, h);
            BackColor = Look.Bg;
            Cursor = Cursors.IBeam;
            Box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Look.Box, ForeColor = Look.Fg, Font = new Font("Segoe UI", 11f) };
            Box.Location = new Point(10, (h - Box.Height) / 2);
            Box.Width = w - 20;
            Box.GotFocus += (s, e) => Invalidate();
            Box.LostFocus += (s, e) => Invalidate();
            Box.MouseEnter += (s, e) => Hover(true);
            Box.MouseLeave += (s, e) => Hover(false);
            Controls.Add(Box);
        }

        void Hover(bool on) { if (over != on) { over = on; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Hover(true); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(ClientRectangle.Contains(PointToClient(Cursor.Position))); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Box.Focus(); } // a click on the frame

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            bool typing = Box.Focused;
            Look.Fill(g, Look.Box, r, Look.Radius);
            Look.Outline(g, typing || over ? Look.Dim : Look.Stroke, 1, r, Look.Radius, false);
            if (!typing) return;
            using (var p = Look.Round(r, Look.Radius))
            using (var b = new SolidBrush(Look.Acc))
            {
                g.SetClip(p);
                g.FillRectangle(b, 0, Height - 2.5f, Width, 2.5f);
                g.ResetClip();
            }
        }
    }
}

// How the window looks: the darkest dark theme (black, for OLED screens) with round corners, an accent colour and a
// second colour that can be chosen in Settings, and the controls that draw themselves. Each control keeps the behaviour
// of the Windows control it is made from, so the keyboard and screen readers work as usual.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PartySoundboard
{
    /// Two colours that go together: the accent (buttons, the chosen page) and a second one (the Tab card, sound names).
    public class Palette
    {
        public readonly string Name, Note;
        public readonly Color Acc, Sec;

        public Palette(string name, string note, int acc, int sec)
        {
            Name = name;
            Note = note;
            Acc = Color.FromArgb(255, Color.FromArgb(acc));
            Sec = Color.FromArgb(255, Color.FromArgb(sec));
        }
    }

    /// Colours and drawing that the whole window shares.
    public static class Look
    {
        public static readonly Color Bg = Color.FromArgb(0, 0, 0), Card = Color.FromArgb(15, 16, 18),
            Box = Color.FromArgb(43, 45, 49), Hover = Color.FromArgb(58, 60, 66), Down = Color.FromArgb(78, 80, 88),
            Lip = Color.FromArgb(26, 27, 30),        // the side of a key, the line beside the rail, a button that can't be used
            Edge = Color.FromArgb(34, 35, 39),       // lines between rows: the rows are clear without them
            Stroke = Color.FromArgb(98, 101, 109),   // lines that must be seen: 3:1 or more on black and on cards
            Off = Color.FromArgb(128, 132, 142),     // a switch that is off, a key under the mouse
            Fg = Color.FromArgb(219, 222, 225), Head = Color.FromArgb(242, 243, 245), Soft = Color.FromArgb(181, 186, 193),
            Dim = Color.FromArgb(155, 161, 170),     // 7:1 on cards
            Faint = Color.FromArgb(109, 111, 120),   // only for what can't be used
            RowHover = Color.FromArgb(30, 31, 34), RailHover = Color.FromArgb(20, 21, 23),
            Good = Color.FromArgb(35, 165, 90), GoodText = Color.FromArgb(45, 199, 112), GoodFill = Color.FromArgb(36, 128, 70),
            Warn = Color.FromArgb(240, 178, 50), Bad = Color.FromArgb(250, 119, 124), BadFill = Color.FromArgb(218, 55, 60),
            BadDown = Color.FromArgb(161, 40, 40), BadSoft = Color.FromArgb(42, 20, 22);

        /// From the chosen palette; Use sets them all.
        public static Color Acc, AccHover, AccDown, Ink, AccLight, AccSoft, AccWeak, Sec, SecLight, SecSoft;
        public static Palette Current;

        public static readonly Palette[] Palettes = {
            new Palette("Blurple", "blurple with fuchsia", 0x5865F2, 0xEB459E),
            new Palette("Violet", "violet with pink", 0x7C3AED, 0xF472B6),
            new Palette("Fuchsia", "fuchsia with blurple", 0xEB459E, 0x5865F2),
            new Palette("Ocean", "blue with sky blue", 0x1F6FEB, 0x38BDF8),
            new Palette("Sunset", "orange with rose", 0xFF6B3D, 0xFF4D8D),
            new Palette("Mono", "white with grey", 0xF2F3F5, 0x949BA4) };

        /// After the palette changed, so everything that keeps a colour can take the new one.
        public static event Action Changed;

        public const float Radius = 8, CardRadius = 12;

        static Look() { Use(Palettes[0]); }

        public static Palette Find(string name)
        {
            foreach (var p in Palettes) if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p;
            return Palettes[0];
        }

        /// Everything else follows from the two colours: the text on a button is white or black, whichever can be read
        /// better (4.5:1 or more in every palette), and the lighter and darker shades are mixed from them.
        public static void Use(Palette p)
        {
            Current = p;
            Color a = p.Acc, s = p.Sec, white = Color.FromArgb(255, 255, 255), black = Color.FromArgb(0, 0, 0);
            double w = Contrast(a, white), b = Contrast(a, black);
            bool whiteInk = w >= 4.5 || w > b;
            Acc = a;
            Ink = whiteInk ? white : black;
            AccHover = whiteInk ? Mix(a, black, .18) : Mix(a, white, .18);
            AccDown = whiteInk ? Mix(a, black, .32) : Mix(a, black, .1);
            AccLight = Mix(a, white, .62);
            AccSoft = Mix(a, black, .74);
            AccWeak = Mix(a, black, .6);
            Sec = s;
            SecLight = Mix(s, white, .55);
            SecSoft = Mix(s, black, .8);
            if (Changed != null) Changed();
        }

        public static Color Mix(Color a, Color b, double t)
        {
            Func<int, int, int> m = (x, y) => (int)Math.Round(Math.Max(0, Math.Min(255, x + (y - x) * t)));
            return Color.FromArgb(m(a.R, b.R), m(a.G, b.G), m(a.B, b.B));
        }

        static double Channel(int v) { double c = v / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        public static double Luminance(Color c) { return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B); }

        public static double Contrast(Color a, Color b)
        {
            double x = Luminance(a), y = Luminance(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        // ---- the size of everything

        // Places, sizes and fonts are written in units: pixels of a screen whose scale in Windows is 100%. Scale is how many
        // pixels of the window's own screen one unit takes, like 1.5. Everything is drawn in those pixels, so text, lines and
        // symbols are as sharp at 125% or 200% as at 100%. (Otherwise Windows makes a picture of the window larger: blurred.)
        static float scale = 1;
        public static float Scale { get { return scale; } }

        public static int Px(float units) { return (int)Math.Round(units * scale); }
        public static Rectangle Px(Rectangle r) { return new Rectangle(Px(r.X), Px(r.Y), Px(r.Width), Px(r.Height)); }
        public static int Units(int px) { return (int)Math.Round(px / scale); }

        class Place { public Rectangle At; }
        static readonly ConditionalWeakTable<Control, Place> places = new ConditionalWeakTable<Control, Place>();

        /// Where a control is, in units.
        public static Rectangle At(Control c) { Place p; return places.TryGetValue(c, out p) ? p.At : c.Bounds; }

        /// Puts a control there.
        public static void Put(Control c, Rectangle units) { places.GetOrCreateValue(c).At = units; Lay(c); }

        static void Lay(Control c)
        {
            var r = At(c);
            if (c is Words && c.AutoSize) { c.Location = new Point(Px(r.X), Px(r.Y)); c.Size = c.GetPreferredSize(Size.Empty); }
            else c.Bounds = Px(r);
            var field = c as Field;
            if (field != null) field.Suit();
        }

        /// Everything in there for another scale. It starts from the units each time, so going back and forth changes nothing.
        public static void Rescale(Control root, float to)
        {
            var all = Inside(root).ToList();
            foreach (var c in all) { Place p; if (!places.TryGetValue(c, out p)) places.GetOrCreateValue(c).At = c.Bounds; }
            scale = to;
            foreach (var c in all) Lay(c);
        }

        static IEnumerable<Control> Inside(Control c)
        {
            foreach (Control x in c.Controls)
            {
                yield return x;
                if (!(x is Field)) foreach (var y in Inside(x)) yield return y; // a field places its text box itself
            }
        }

        [DllImport("user32.dll")]
        static extern int GetDpiForWindow(IntPtr w);

        /// 96 for 100%, 144 for 150%: what Windows is set to for the screen the window is on.
        public static int Dpi(Control c)
        {
            try { int dpi = GetDpiForWindow(c.Handle); if (dpi > 0) return dpi; }
            catch (EntryPointNotFoundException) { } // before Windows 10 1607
            using (var g = c.CreateGraphics()) return (int)Math.Round(g.DpiY);
        }

        /// Every control begins to draw with this: from here on in units, with smooth edges. w and h are its size in them.
        public static Graphics Start(PaintEventArgs e, Control c, out int w, out int h)
        {
            var g = e.Graphics;
            w = Math.Max(1, Units(c.Width));
            h = Math.Max(1, Units(c.Height));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half; // whole numbers are the edges of pixels, not their middles
            if (c.Width > 0 && c.Height > 0) g.ScaleTransform((float)c.Width / w, (float)c.Height / h);
            return g;
        }

        /// r in pixels, its edges moved to the nearest whole ones. At 100% they are where they should be already.
        static RectangleF Whole(Matrix m, RectangleF r)
        {
            float[] e = m.Elements;
            if (scale == 1) { r.Offset(e[4], e[5]); return r; }
            return RectangleF.FromLTRB((float)Math.Round(r.Left * e[0] + e[4]), (float)Math.Round(r.Top * e[3] + e[5]), (float)Math.Round(r.Right * e[0] + e[4]), (float)Math.Round(r.Bottom * e[3] + e[5]));
        }

        /// Draws something in pixels.
        static void InPixels(Graphics g, Action<Matrix> draw)
        {
            using (var was = g.Transform)
            {
                g.ResetTransform();
                try { draw(was); }
                finally { g.Transform = was; }
            }
        }

        // ---- text

        // in pixels of a screen at 100%: size is in points, as everywhere in Windows
        static Font Make(string name, float size, FontStyle style) { return new Font(name, size * 96 / 72, style, GraphicsUnit.Pixel); }
        public static Font Body(float size) { return Make("Segoe UI", size, FontStyle.Regular); }
        public static Font Bold(float size) { return Make("Segoe UI Semibold", size, FontStyle.Regular); }
        public static Font Mono(float size, bool bold) { return Make("Consolas", size, bold ? FontStyle.Bold : FontStyle.Regular); }

        static readonly Dictionary<string, Font> made = new Dictionary<string, Font>();

        /// f as large as the window's screen needs it.
        public static Font Sized(Font f)
        {
            if (scale == 1) return f;
            string key = f.Name + "|" + f.Style + "|" + f.Size * scale;
            Font large;
            if (!made.TryGetValue(key, out large)) made[key] = large = new Font(f.FontFamily, f.Size * scale, f.Style, GraphicsUnit.Pixel);
            return large;
        }

        /// Letters that are surely in the font. From, to, from, to...: Latin, Greek, Cyrillic, Vietnamese, punctuation and arrows.
        const string Letters = "\u0020\u007E\u00A0\u024F\u0386\u03CE\u0400\u04FF\u1E00\u1EFF\u2010\u2027\u202F\u203A\u20AC\u20AC\u2190\u2195";

        static bool Has(char c)
        {
            if (c < ' ') return true; // a new line
            for (int i = 0; i < Letters.Length; i += 2) if (c >= Letters[i] && c <= Letters[i + 1]) return true;
            return false;
        }

        // Text looks as it does in a browser: the letters keep their own shapes and widths, also where those end between two
        // pixels, and their edges are smoothed in shades of grey. Windows' usual way (TextRenderer) makes each letter a whole
        // number of pixels wide, which spaces them unevenly, and ClearType colours the edges, which shows on OLED screens.
        static readonly Graphics meter = Meter();
        static readonly StringFormat whole = Typographic(StringTrimming.None), ended = Typographic(StringTrimming.EllipsisCharacter);

        static Graphics Meter()
        {
            var g = Graphics.FromImage(new Bitmap(1, 1));
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            return g;
        }

        static StringFormat Typographic(StringTrimming trim)
        {
            return new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces, Trimming = trim };
        }

        static float Up(Font f) { return f.Size * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style); }
        static float High(Font f) { return Up(f) * (1 + (float)f.FontFamily.GetCellDescent(f.Style) / f.FontFamily.GetCellAscent(f.Style)); }

        /// From one line of a text to the next.
        public static int Pitch(Font f) { return (int)Math.Round(High(f)); }
        /// The room a label leaves at both sides of its text.
        public static int Inset(Font f) { return (int)Math.Ceiling(High(f) / 6); }

        public static int Width(Graphics g, string t, Font f)
        {
            if (string.IsNullOrEmpty(t)) return 0;
            f = Sized(f);
            float w = t.All(Has) ? meter.MeasureString(t, f, PointF.Empty, whole).Width : TextRenderer.MeasureText(g, t, f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
            return (int)Math.Ceiling(w / scale);
        }

        /// How wide a label has to be for this text.
        public static int Need(string t, Font f) { return Width(meter, t, f) + 2 * Inset(f); }

        /// The text in lines of that width; whatever is left after so many lines is all in the last one.
        public static List<string> Wrap(string t, Font f, int width, int most)
        {
            var lines = new List<string>();
            while (lines.Count < most - 1)
            {
                int end = t.Length;
                while (end > 0 && Width(meter, t.Substring(0, end), f) > width) end = t.LastIndexOf(' ', end - 1);
                if (end <= 0 || end == t.Length) break;
                lines.Add(t.Substring(0, end));
                t = t.Substring(end + 1);
            }
            lines.Add(t);
            return lines;
        }

        /// Every text the app draws itself goes through here.
        public static void Draw(Graphics g, string t, Font f, Rectangle r, Color c, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(t)) return;
            f = Sized(f);
            var offset = g.PixelOffsetMode;
            InPixels(g, m =>
            {
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.TextContrast = 0; // light letters on black look thin and dull with more
                g.PixelOffsetMode = PixelOffsetMode.None;
                float[] e = m.Elements;
                var box = new RectangleF(r.X * e[0] + e[4], r.Y * e[3] + e[5], r.Width * e[0], r.Height * e[3]);
                if (!t.All(Has)) { TextRenderer.DrawText(g, t, f, Rectangle.Round(box), c, flags); return; } // finds the letters in other fonts; goes by the hint too
                float w = meter.MeasureString(t, f, PointF.Empty, whole).Width, up = Up(f), high = High(f), x = box.X, y = box.Y;
                bool tooLong = w > box.Width + 1 && (flags & TextFormatFlags.EndEllipsis) != 0;
                if (!tooLong && (flags & TextFormatFlags.Right) != 0) x = box.Right - w;
                else if (!tooLong && (flags & TextFormatFlags.HorizontalCenter) != 0) x = box.X + (box.Width - w) / 2;
                if ((flags & TextFormatFlags.VerticalCenter) != 0) y += (box.Height - high) / 2;
                // Windows makes the letters whole pixels high. Put on whole pixels too, their lines across are sharp; half a
                // pixel off, each is a blur over two.
                y = (float)(Math.Round(y + up) - Math.Round(up));
                x = (float)Math.Round(x);
                using (var b = new SolidBrush(c))
                {
                    if (tooLong) g.DrawString(t, f, b, new RectangleF(x, y, box.Width, high + 2), ended);
                    else g.DrawString(t, f, b, x, y, whole);
                }
            });
            g.PixelOffsetMode = offset;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        class LogFont
        {
            public int Height, Width, Escapement, Orientation, Weight;
            public byte Italic, Underline, StrikeOut, Script, OutPrecision, ClipPrecision, Quality, PitchAndFamily;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string FaceName;
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateFontIndirectW([In] LogFont f);
        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr o);
        [DllImport("user32.dll")]
        static extern IntPtr SendMessageW(IntPtr h, int msg, IntPtr w, IntPtr l);

        /// Windows itself draws what is typed into a text box: this gives it grey edges too.
        public static void Smooth(TextBox b)
        {
            IntPtr mine = IntPtr.Zero;
            EventHandler give = (s, e) =>
            {
                if (!b.IsHandleCreated) return;
                var l = new LogFont();
                b.Font.ToLogFont(l);
                l.Quality = 4; // ANTIALIASED_QUALITY
                IntPtr f = CreateFontIndirectW(l), old = mine;
                if (f == IntPtr.Zero) return;
                SendMessageW(b.Handle, 0x30, f, (IntPtr)1); // WM_SETFONT
                mine = f;
                if (old != IntPtr.Zero) DeleteObject(old);
            };
            b.HandleCreated += give;
            b.FontChanged += give;
            b.Disposed += (s, e) => { if (mine != IntPtr.Zero) DeleteObject(mine); mine = IntPtr.Zero; };
        }

        public static Label Text(string t, int x, int y, float size, Color c, bool bold)
        {
            return new Words { Text = t, Location = new Point(x, y), AutoSize = true, ForeColor = c, BackColor = Color.Transparent, UseMnemonic = false,
                Font = bold ? Bold(size) : Body(size) };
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

        /// Text over several lines that wraps inside its box.
        public static Label Para(string t, int x, int y, int w, int h, float size, Color c)
        {
            var l = Line(x, y, w, h, size, c);
            l.AutoEllipsis = false;
            l.Text = t;
            return l;
        }

        public static RoundButton Btn(string t, int x, int y, int w, int h, bool strong)
        {
            return new RoundButton { Text = t, Location = new Point(x, y), Size = new Size(w, h), Strong = strong, Font = Bold(9.75f) };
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

        public static System.Drawing.Icon AppIcon(Size size)
        {
            using (var f = typeof(Look).Assembly.GetManifestResourceStream("PartySoundboard.ico"))
                return f == null ? SystemIcons.Application : new System.Drawing.Icon(f, size);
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
            InPixels(g, m =>
            {
                using (var p = Round(Whole(m, r), radius * scale))
                using (var b = new SolidBrush(c))
                    g.FillPath(b, p);
            });
        }

        /// A line between rows or columns: as thin as it is sharp on this screen. w or h is 1.
        public static void Thin(Graphics g, Color c, float x, float y, float w, float h)
        {
            InPixels(g, m =>
            {
                var r = Whole(m, new RectangleF(x, y, w, h));
                if (h == 1) r.Height = Thickness(1); else r.Width = Thickness(1);
                using (var b = new SolidBrush(c)) g.FillRectangle(b, r);
            });
        }

        /// Of a line, in whole pixels if it is more than one: 1 at 125% and 150%, 2 at 200%.
        static float Thickness(float units) { return scale == 1 ? units : Math.Max(1, (float)Math.Round(units * scale - .3f)); }

        /// A line around r; r is where the middle of the line goes.
        public static void Outline(Graphics g, Color c, float width, RectangleF r, float radius, bool dashed)
        {
            InPixels(g, m =>
            {
                // its outer edge goes on whole pixels
                float thick = Thickness(width);
                var middle = RectangleF.Inflate(Whole(m, RectangleF.Inflate(r, width / 2, width / 2)), -thick / 2, -thick / 2);
                using (var p = Round(middle, radius * scale))
                using (var pen = new Pen(c, thick))
                {
                    if (dashed) pen.DashPattern = new[] { 3 * width * scale / thick, 2.5f * width * scale / thick };
                    g.DrawPath(pen, p);
                }
            });
        }

        /// The ring that shows where the keyboard is. Only drawn after the keyboard was used, as Windows does.
        public static void Focus(Graphics g, Color c, RectangleF r, float radius) { Outline(g, c, 2, r, radius, false); }

        public const TextFormatFlags OneLine = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

        // the round pictures of people: their own picture, or else their first letter with a dark colour and a light one, the same for the same name everywhere
        static readonly int[][] Faces = { new[] { 0x13304D, 0x8CC4FF }, new[] { 0x3D1A33, 0xFF9ED6 }, new[] { 0x173A2A, 0x86E0B0 },
            new[] { 0x4A2A12, 0xFFB37A }, new[] { 0x3F3410, 0xF5D06B }, new[] { 0x2E1F4D, 0xC4A8FF } };

        public static void Face(Graphics g, string name, bool me, RectangleF r, Font f, Portrait picture = null)
        {
            if (picture != null) { picture.Paint(g, r); return; }
            Color bg, fg;
            if (me) { bg = AccWeak; fg = AccLight; }
            else
            {
                int h = 0;
                foreach (char c in name) h = unchecked(h * 31 + c);
                var pair = Faces[(h & 0x7fffffff) % Faces.Length];
                bg = Color.FromArgb(255, Color.FromArgb(pair[0]));
                fg = Color.FromArgb(255, Color.FromArgb(pair[1]));
            }
            using (var b = new SolidBrush(bg)) g.FillEllipse(b, r);
            string letter = name.Length > 0 ? char.ToUpper(name[0]).ToString() : "?";
            Look.Draw(g, letter, f, Rectangle.Round(r), fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        /// A small picture, drawn with lines on a grid of 24 by 24 and then made as large as size.
        public static void Icon(Graphics g, string which, Color c, float x, float y, float size)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(x, y);
            g.ScaleTransform(size / 24f, size / 24f);
            using (var p = new Pen(c, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var b = new SolidBrush(c))
            {
                switch (which)
                {
                    case "people":
                        g.DrawEllipse(p, 5.5f, 4.5f, 7, 7);
                        g.DrawBezier(p, 2.5f, 20, 3.1f, 16.4f, 5.7f, 14, 9, 14);
                        g.DrawBezier(p, 9, 14, 12.3f, 14, 14.9f, 16.4f, 15.5f, 20);
                        g.DrawArc(p, 11.67f, 4.5f, 7, 7, -76, 152);
                        g.DrawBezier(p, 18, 14.3f, 20, 15.1f, 21.2f, 17.2f, 21.5f, 20);
                        break;
                    case "keys":
                        using (var r = Round(new RectangleF(2.5f, 6, 19, 12), 2.5f)) g.DrawPath(p, r);
                        foreach (float dx in new[] { 6.5f, 10, 14, 17.5f }) g.FillEllipse(b, dx - 1.1f, 8.9f, 2.2f, 2.2f);
                        g.DrawLine(p, 7.5f, 14, 16.5f, 14);
                        break;
                    case "sliders":
                        g.DrawLine(p, 4, 6, 13, 6); g.DrawLine(p, 17, 6, 20, 6);
                        g.DrawLine(p, 4, 12, 7, 12); g.DrawLine(p, 11, 12, 20, 12);
                        g.DrawLine(p, 4, 18, 15, 18); g.DrawLine(p, 19, 18, 20, 18);
                        g.DrawEllipse(p, 13, 4, 4, 4); g.DrawEllipse(p, 7, 10, 4, 4); g.DrawEllipse(p, 15, 16, 4, 4);
                        break;
                    case "play":
                        g.FillPolygon(b, new[] { new PointF(6, 3.5f), new PointF(20.5f, 12), new PointF(6, 20.5f) });
                        break;
                    case "trash":
                        g.DrawLine(p, 4, 7, 20, 7);
                        g.DrawLines(p, new[] { new PointF(9, 7), new PointF(9, 4.5f), new PointF(15, 4.5f), new PointF(15, 7) });
                        g.DrawLines(p, new[] { new PointF(6, 7), new PointF(7, 20), new PointF(17, 20), new PointF(18, 7) });
                        g.DrawLine(p, 10, 11, 10, 16); g.DrawLine(p, 14, 11, 14, 16);
                        break;
                    case "reset":
                        g.DrawArc(p, 5, 5, 14, 14, -30, -290);
                        g.DrawLines(p, new[] { new PointF(18.6f, 3.6f), new PointF(18.1f, 8.5f), new PointF(13.2f, 8.1f) });
                        break;
                    case "plus":
                        g.DrawLine(p, 12, 5, 12, 19); g.DrawLine(p, 5, 12, 19, 12);
                        break;
                    case "folder":
                        g.DrawPolygon(p, new[] { new PointF(3, 6), new PointF(9.5f, 6), new PointF(11.5f, 8), new PointF(21, 8), new PointF(21, 19), new PointF(3, 19) });
                        break;
                    case "dot":
                        g.FillEllipse(b, 5, 5, 14, 14);
                        break;
                    case "square":
                        using (var r = Round(new RectangleF(5.5f, 5.5f, 13, 13), 2)) g.FillPath(b, r);
                        break;
                    case "check":
                        g.DrawLines(p, new[] { new PointF(5, 12.5f), new PointF(9.5f, 17), new PointF(19, 7) });
                        break;
                    case "cross":
                        g.DrawLine(p, 6, 6, 18, 18); g.DrawLine(p, 18, 6, 6, 18);
                        break;
                    case "upload":
                        g.DrawLine(p, 12, 15, 12, 4); g.DrawLines(p, new[] { new PointF(7.5f, 8.5f), new PointF(12, 4), new PointF(16.5f, 8.5f) });
                        g.DrawLines(p, new[] { new PointF(4, 15), new PointF(4, 20), new PointF(20, 20), new PointF(20, 15) });
                        break;
                    case "wave":
                        float[] h = { 1, 5, 10, 4, 13, 7, 3, 9, 1 };
                        for (int i = 0; i < h.Length; i++) g.DrawLine(p, 1 + i * 2.75f, 12 - h[i], 1 + i * 2.75f, 12 + h[i]);
                        break;
                }
            }
            g.Restore(state);
        }

        // ---- the window frame

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string list);
        [DllImport("user32.dll")]
        static extern bool SystemParametersInfoW(int what, int n, out int value, int save);

        /// False if Windows is set to show no animations (Settings, Accessibility, Visual effects).
        public static bool Moves
        {
            get
            {
                int on;
                return SystemInformation.UIEffectsEnabled && (!SystemParametersInfoW(0x1042, 0, out on, 0) || on != 0); // SPI_GETCLIENTAREAANIMATION
            }
        }

        /// A black title bar (Windows 10 1809 and later) with round corners on Windows 11. Older Windows keeps its usual frame.
        public static void Frame(Form f)
        {
            try
            {
                int on = 1;
                if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4); // 19: before Windows 10 2004
                int round = 2, border = Colorref(Color.FromArgb(38, 39, 43)), caption = Colorref(Bg), text = Colorref(Head);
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

    /// A label that is drawn like everything else.
    public class Words : Label
    {
        public override Size GetPreferredSize(Size room)
        {
            return AutoSize ? new Size((int)Math.Ceiling(Look.Need(Text, Font) * Look.Scale), (int)Math.Ceiling(Look.Pitch(Font) * Look.Scale)) : base.GetPreferredSize(room);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            int pitch = Look.Pitch(Font), inset = Look.Inset(Font), w = W - 2 * inset;
            var lines = Look.Wrap(Text, Font, w, Math.Max(1, H / pitch));
            bool middle = TextAlign == ContentAlignment.MiddleLeft || TextAlign == ContentAlignment.MiddleRight;
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter
                | (TextAlign == ContentAlignment.MiddleRight ? TextFormatFlags.Right : 0);
            int y = middle ? (H - lines.Count * pitch) / 2 : 0;
            foreach (string line in lines)
            {
                Look.Draw(g, line, Font, new Rectangle(inset, y, w, pitch), ForeColor, flags);
                y += pitch;
            }
        }
    }

    /// A button in the app's own look: round corners, and a look for hover, pressed, disabled and keyboard focus.
    public class RoundButton : Button
    {
        /// Plain: grey. Key: a key on a keyboard. Play, Clear, Reset: only a symbol. Warn: turns red under the mouse.
        /// Cell: only text, like a cell of a table, that is clickable.
        public enum Kinds { Plain, Key, Play, Clear, Reset, Warn, Cell }

        static ToolTip tip;
        static readonly Font small = Look.Body(9f);
        bool strong, over, down, empty, lit, clipped, secEdge;
        Kinds kind;
        string icon, note = "";

        public RoundButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Opaque, false);
            FlatStyle = FlatStyle.Flat;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent; // the corners show what is behind
            ForeColor = Look.Head;
        }

        /// Filled with the accent colour: the main thing to do.
        public bool Strong
        {
            get { return strong; }
            set { strong = value; ForeColor = Look.Head; Invalidate(); }
        }

        public Kinds Kind { get { return kind; } set { if (kind != value) { kind = value; Invalidate(); } } }

        /// Nothing chosen yet: a dashed outline instead of a filled button.
        public bool Empty { get { return empty; } set { if (empty != value) { empty = value; Invalidate(); } } }

        /// Outlined in the accent colour, e.g. while it waits for a key.
        public bool Lit { get { return lit; } set { if (lit != value) { lit = value; Invalidate(); } } }

        /// A key drawn with the second colour around it: Tab.
        public bool SecondEdge { get { return secEdge; } set { if (secEdge != value) { secEdge = value; Invalidate(); } } }

        /// A symbol before the text (a name for Look.Icon).
        public string Icon { get { return icon; } set { if (icon != value) { icon = value; Invalidate(); } } }

        /// Quieter text after the text: the file of a sound, or "always here" after Tab.
        public string Note { get { return note; } set { value = value ?? ""; if (note != value) { note = value; Invalidate(); } } }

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
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            if (kind == Kinds.Key) { PaintKey(g, W, H); return; }
            if (kind == Kinds.Play || kind == Kinds.Clear || kind == Kinds.Reset) { PaintSymbol(g, W, H); return; }

            var all = new RectangleF(0, 0, W, H);
            var r = new RectangleF(0.5f, 0.5f, W - 1, H - 1);
            bool on = Enabled;
            Color text = !on ? Look.Faint : strong ? Look.Ink : ForeColor;
            if (empty && !lit)
            {
                if (on && (over || down)) Look.Fill(g, Look.RowHover, r, Look.Radius);
                Look.Outline(g, over ? Look.Off : Look.Stroke, 1, r, Look.Radius, true);
                if (on) text = over ? Look.Soft : Look.Dim;
            }
            else if (kind == Kinds.Cell)
            {
                if (on && (over || down)) Look.Fill(g, down ? Look.Hover : Look.RowHover, all, Look.Radius);
                if (lit) Look.Outline(g, Look.Acc, 1.5f, r, Look.Radius, false);
            }
            else if (!on) Look.Fill(g, Look.Lip, all, Look.Radius);
            else if (strong) Look.Fill(g, down ? Look.AccDown : over ? Look.AccHover : Look.Acc, all, Look.Radius);
            else if (kind == Kinds.Warn)
            {
                Look.Fill(g, down ? Look.BadDown : over ? Look.BadFill : Look.Box, all, Look.Radius);
                if (over || down) text = Color.White;
            }
            else
            {
                Look.Fill(g, down ? Look.Down : over ? Look.Hover : Look.Box, all, Look.Radius);
                if (lit) Look.Outline(g, Look.Acc, 1.5f, r, Look.Radius, false);
            }

            // a symbol and the text, in the middle, or at the left for a cell
            bool left = TextAlign == ContentAlignment.MiddleLeft || kind == Kinds.Cell;
            int pad = left ? 10 : 8, iconW = icon != null ? 14 + 7 : 0;
            int textW = Look.Width(g, Text, Font);
            int noteW = note != "" ? Look.Width(g, note, small) + 8 : 0;
            int room = W - 2 * pad - iconW;
            int x = left ? pad : Math.Max(pad, (W - iconW - Math.Min(room, textW)) / 2);
            if (icon != null) { Look.Icon(g, icon, text, x, (H - 14) / 2f, 14); x += iconW; }
            int w = Math.Min(textW, room);
            clipped = textW > room;
            Look.Draw(g, Text, Font, new Rectangle(x, 0, w + 1, H), text, Look.OneLine | (AutoEllipsis ? 0 : TextFormatFlags.EndEllipsis));
            if (noteW > 0 && x + w + 8 < W - pad)
                Look.Draw(g, note, small, new Rectangle(x + w + 8, 0, W - pad - (x + w + 8), H), on ? Look.Dim : Look.Faint, Look.OneLine);

            if (Focused && ShowFocusCues) Look.Focus(g, strong ? Look.Head : Look.Acc, new RectangleF(1.5f, 1.5f, W - 3, H - 3), Look.Radius - 1);
        }

        /// A key: as wide as its name, black with an edge and a darker bottom, like a key cap.
        void PaintKey(Graphics g, int W, int H)
        {
            bool on = Enabled;
            int textW = Look.Width(g, Text, Font);
            float w = Math.Min(W - 1, Math.Max(40, textW + 14)), h = Math.Min(H - 2, 26), y = (H - h) / 2f;
            var chip = new RectangleF(0.5f, y + 0.5f, w - 1, h - 1);
            Color text = !on ? Look.Faint : ForeColor;
            if (empty && !lit)
            {
                if (on && (over || down)) Look.Fill(g, Look.RowHover, chip, 6);
                Look.Outline(g, over ? Look.Off : Look.Stroke, 1, chip, 6, true);
            }
            else
            {
                Look.Fill(g, Look.Bg, chip, 6);
                using (var p = Look.Round(chip, 6))
                using (var b = new SolidBrush(Look.Lip))
                {
                    g.SetClip(p);
                    g.FillRectangle(b, 0, chip.Bottom - (down ? 1 : 2.5f), w, 3);
                    g.ResetClip();
                }
                Color edge = lit ? Look.Acc : secEdge ? Look.Sec : over ? Look.Off : Look.Hover;
                Look.Outline(g, edge, lit ? 1.5f : 1, chip, 6, false);
            }
            Look.Draw(g, Text, Font, new Rectangle(0, (int)y + (down ? 1 : 0), (int)w, (int)h - 1), text,
                TextFormatFlags.HorizontalCenter | Look.OneLine);
            clipped = textW + 14 > W;
            if (note != "") Look.Draw(g, note, small, new Rectangle((int)w + 10, 0, W - (int)w - 10, H), Look.Dim, Look.OneLine);
            if (Focused && ShowFocusCues) Look.Focus(g, Look.Acc, RectangleF.Inflate(chip, 2.5f, 2.5f), 8);
        }

        /// ▶, a bin or ↺: only a symbol, with a round light under the mouse.
        void PaintSymbol(Graphics g, int W, int H)
        {
            bool on = Enabled, bad = kind == Kinds.Clear;
            var r = new RectangleF(0, 0, W, H);
            if (on && (over || down)) Look.Fill(g, bad ? Look.BadSoft : Look.RowHover, r, Look.Radius);
            Color c = !on ? Look.Faint : over && bad ? Look.Bad : over ? Look.Head : Look.Soft;
            float size = (kind == Kinds.Play ? 14 : 16) * (down ? .88f : 1);
            Look.Icon(g, kind == Kinds.Play ? "play" : bad ? "trash" : "reset", c, (W - size) / 2f, (H - size) / 2f, size);
            if (Focused && ShowFocusCues) Look.Focus(g, Look.Acc, new RectangleF(1.5f, 1.5f, W - 3, H - 3), Look.Radius - 1);
        }
    }

    /// An on/off switch with its name and a line about it, as a row of the settings. It is still a CheckBox, for the
    /// keyboard and screen readers, and the whole row can be clicked.
    public class Toggle : CheckBox
    {
        const int TrackW = 40, TrackH = 24;
        static readonly Font small = Look.Body(9f);
        readonly string note;
        bool over;

        public Toggle(string text, string note, int x, int y, int w, bool on)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Opaque, false);
            AutoSize = false;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent; // the card's round corners and lines show
            ForeColor = Look.Head;
            Font = Look.Body(9.75f);
            Text = text;
            this.note = note ?? "";
            AccessibleDescription = this.note;
            Checked = on;
            Location = new Point(x, y);
            Size = new Size(w, this.note == "" ? 40 : 56);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }

        public static void Switch(Graphics g, RectangleF track, bool on, bool over)
        {
            Color fill = on ? Look.GoodFill : Look.Off;
            if (over) fill = Look.Mix(fill, Color.White, .12);
            Look.Fill(g, fill, track, track.Height / 2);
            float k = track.Height - 6, kx = on ? track.Right - 3 - k : track.X + 3, ky = track.Y + 3;
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, kx, ky, k, k);
            float s = k * .62f;
            Look.Icon(g, on ? "check" : "cross", on ? Look.GoodFill : Look.Off, kx + (k - s) / 2, ky + (k - s) / 2, s);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaintBackground(e); // what is behind it
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            var track = new RectangleF(W - 12 - TrackW, (H - TrackH) / 2f, TrackW, TrackH);
            Switch(g, track, Checked, over);
            if (Focused && ShowFocusCues) Look.Focus(g, Look.Acc, RectangleF.Inflate(track, 3, 3), TrackH / 2f + 3);
            int textW = W - TrackW - 36;
            Color c = Enabled ? ForeColor : Look.Faint;
            if (note == "") { Look.Draw(g, Text, Font, new Rectangle(12, 0, textW, H), c, Look.OneLine); return; }
            Look.Draw(g, Text, Font, new Rectangle(12, 9, textW, 20), c, Look.OneLine);
            Look.Draw(g, note, small, new Rectangle(12, 29, textW, 18), Look.Dim, Look.OneLine);
        }
    }

    /// A text box that can show grey words while it is empty. (Windows' own way needs its newer look to be switched on, and
    /// draws them with other letters than the rest of the app.)
    public class HintBox : TextBox
    {
        static readonly Font letters = Look.Body(9.75f);
        string hint = "";
        public string Hint { set { hint = value ?? ""; Invalidate(); } }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); if (hint != "") Invalidate(); }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            bool print = m.Msg == 0x318; // WM_PRINTCLIENT: into a picture; 0xF is WM_PAINT
            if ((!print && m.Msg != 0xF) || hint == "" || TextLength > 0) return;
            using (var g = print ? Graphics.FromHdc(m.WParam) : CreateGraphics())
            using (var e = new PaintEventArgs(g, ClientRectangle))
            {
                int W, H;
                Look.Start(e, this, out W, out H);
                Look.Draw(g, hint, letters, new Rectangle(2, 0, W - 2, H), Look.Dim, Look.OneLine); // beside the cursor
            }
        }
    }

    /// A text box in a round black frame. The frame turns to the accent colour while one types in it.
    public class Field : Control
    {
        public readonly TextBox Box;
        Font letters = Look.Body(10.5f);
        bool over;

        public Field(int x, int y, int w, int h)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false); // the box inside takes the focus
            TabStop = false;
            Location = new Point(x, y);
            Size = new Size(w, h);
            Cursor = Cursors.IBeam;
            Box = new HintBox { BorderStyle = BorderStyle.None, BackColor = Look.Bg, ForeColor = Look.Head };
            Look.Smooth(Box);
            Suit();
            Box.GotFocus += (s, e) => Invalidate();
            Box.LostFocus += (s, e) => Invalidate();
            Box.MouseEnter += (s, e) => Hover(true);
            Box.MouseLeave += (s, e) => Hover(false);
            Controls.Add(Box);
        }

        /// The font of what is typed.
        public Font Letters { set { letters = value; Suit(); } }

        /// The text box goes into the middle of the frame.
        public void Suit()
        {
            Box.Font = Look.Sized(letters);
            Box.Width = Width - 2 * Look.Px(12);
            Box.Location = new Point(Look.Px(12), (Height - Box.Height) / 2);
        }

        /// Grey words that show while the box is empty.
        public string Hint { set { ((HintBox)Box).Hint = value; } }

        void Hover(bool on) { if (over != on) { over = on; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Hover(true); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(ClientRectangle.Contains(PointToClient(Cursor.Position))); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Box.Focus(); } // a click on the frame

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            Look.Fill(g, Look.Bg, new RectangleF(0, 0, W, H), Look.Radius);
            if (Box.Focused) Look.Outline(g, Look.Acc, 2, new RectangleF(1, 1, W - 2, H - 2), Look.Radius - .5f, false);
            else Look.Outline(g, over ? Look.Off : Look.Stroke, 1, new RectangleF(0.5f, 0.5f, W - 1, H - 1), Look.Radius, false);
        }
    }

    /// A box with round corners on the black: a title at its top left, perhaps a quieter line at its top right, and
    /// lines between its rows.
    public class Card : Panel
    {
        static readonly Font h2 = Look.Bold(10.5f), small = Look.Body(9f);
        string title, aside = "";
        public int TitleX = 12;
        /// Outlined with the second colour (the Tab card).
        public bool Outlined;
        /// Lines between rows: one pixel high each.
        public readonly List<Rectangle> Rules = new List<Rectangle>();

        public Card(int x, int y, int w, int h, string title)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Location = new Point(x, y);
            Size = new Size(w, h);
            BackColor = Look.Card;
            ForeColor = Look.Fg;
            this.title = title ?? "";
            if (this.title != "") AccessibleName = this.title;
        }

        public string Title { get { return title; } set { if (title != value) { title = value; Invalidate(); } } }
        public string Aside { get { return aside; } set { if (aside != value) { aside = value; Invalidate(new Rectangle(Width / 2, 0, Width / 2 + 1, Look.Px(32))); } } }

        public void Rule(int y) { Rules.Add(new Rectangle(12, y, Width - 24, 1)); }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var before = e.Graphics.Save();
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(Parent != null ? Parent.BackColor : Look.Bg);
            Look.Fill(g, BackColor, new RectangleF(0, 0, W, H), Look.CardRadius);
            if (Outlined) Look.Outline(g, Look.Sec, 1, new RectangleF(0.5f, 0.5f, W - 1, H - 1), Look.CardRadius, false);
            foreach (var r in Rules) Look.Thin(g, Look.Edge, r.X, r.Y, r.Width, r.Height);
            g.Restore(before); // what is drawn on it calls Start itself
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            if (title != "") Look.Draw(g, title, h2, new Rectangle(TitleX, 8, W - TitleX - 12, 22), Look.Head, Look.OneLine);
            if (aside != "") Look.Draw(g, aside, small, new Rectangle(W / 2, 9, W / 2 - 12, 20), Look.Dim, Look.OneLine | TextFormatFlags.Right);
            base.OnPaint(e); // what the window draws on it itself
        }
    }

    /// A line across with a few words in its middle: "or join a friend".
    public class Rule : Control
    {
        public Rule(string text, int x, int y, int w)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = text;
            Location = new Point(x, y);
            Size = new Size(w, 20);
            Font = Look.Body(9f);
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            int y = H / 2;
            if (Text == "") { Look.Thin(g, Look.Edge, 0, y, W, 1); return; }
            int tw = Look.Width(g, Text, Font) + 20;
            Look.Thin(g, Look.Edge, 0, y, (W - tw) / 2, 1);
            Look.Thin(g, Look.Edge, (W + tw) / 2, y, W - (W + tw) / 2, 1);
            Look.Draw(g, Text, Font, new Rectangle(0, 0, W, H), Look.Dim, Look.OneLine | TextFormatFlags.HorizontalCenter);
        }
    }

    /// The colour pairs in Settings: round, half the accent and half the second colour. One of a group, like option buttons.
    public class Swatch : RadioButton
    {
        public readonly Palette Palette;
        bool over;

        public Swatch(Palette p, int x, int y)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Palette = p;
            AutoSize = false;
            Text = p.Name;
            AccessibleName = p.Name + ", " + p.Note;
            Location = new Point(x, y);
            Size = new Size(32, 32);
            Cursor = Cursors.Hand;
            new ToolTip().SetToolTip(this, p.Name);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            float c = W / 2f, r = 11;
            using (var round = new GraphicsPath())
            {
                round.AddEllipse(c - r, c - r, 2 * r, 2 * r);
                g.SetClip(round);
                using (var a = new SolidBrush(Palette.Acc)) g.FillRectangle(a, c - r, c - r, 2 * r, 2 * r);
                using (var s = new SolidBrush(Palette.Sec)) g.FillPolygon(s, new[] { new PointF(c + r, c - r), new PointF(c + r, c + r), new PointF(c - r, c + r) });
                g.ResetClip();
            }
            if (Checked) using (var p = new Pen(Look.Head, 2)) g.DrawEllipse(p, c - r - 3.5f, c - r - 3.5f, 2 * r + 7, 2 * r + 7);
            else if (over) using (var p = new Pen(Look.Off, 1.5f)) g.DrawEllipse(p, c - r - 3.5f, c - r - 3.5f, 2 * r + 7, 2 * r + 7);
            if (Focused && ShowFocusCues) using (var p = new Pen(Look.Acc, 2)) g.DrawEllipse(p, 1, 1, W - 2, H - 2);
        }
    }

    /// The bar at the left: a button for each page, and at its foot the switch for the keys and who you are.
    public class Rail : Panel
    {
        public readonly List<RailButton> Pages = new List<RailButton>();
        static readonly Font letter = Look.Bold(10f);
        int chosen;
        string me = "";
        readonly ToolTip tip = new ToolTip();

        public Rail(int height)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Location = new Point(0, 0);
            Size = new Size(64, height);
            BackColor = Look.Bg;
            AccessibleName = "Pages";
            AccessibleRole = AccessibleRole.PageTabList;
        }

        public RailButton Add(string text, string icon)
        {
            var b = new RailButton(text, icon) { Location = new Point(6, 10 + 52 * Pages.Count) };
            b.MouseEnter += (s, e) => Invalidate();
            b.MouseLeave += (s, e) => Invalidate();
            Pages.Add(b);
            Controls.Add(b);
            return b;
        }

        public int Chosen
        {
            get { return chosen; }
            set
            {
                chosen = value;
                for (int i = 0; i < Pages.Count; i++) Pages[i].On = i == value;
                Invalidate();
            }
        }

        /// The name, for the round picture at the foot.
        public string Me
        {
            set
            {
                value = value ?? "";
                if (me == value) return;
                me = value;
                Tip();
                Invalidate(); // the picture at the foot
            }
        }

        Portrait face;
        /// Your own picture; null for the first letter of your name.
        public Portrait Face { set { face = value; Tip(); Invalidate(); } }

        /// Not over a picture: that shows up close then, with the name.
        void Tip() { tip.SetToolTip(this, face != null ? "" : me == "" ? "No name yet: set it in Settings" : me + ", that's you"); }

        /// Your picture is under the mouse: where it is; nothing when it no longer is.
        public event Action<Rectangle, string, Func<Portrait>> Over;
        Rectangle FaceAt { get { return new Rectangle(17, Look.Units(Height) - 44, 30, 30); } }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool still = e.Location == left; // Windows says so too when only something above it went away
            mouse = e.Location;
            if (Over == null || still) return;
            left = Nowhere;
            if (FaceAt.Contains(Look.Units(e.X), Look.Units(e.Y))) Over(FaceAt, me, () => face); else Over(Rectangle.Empty, "", null);
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mouse = Nowhere; if (Over != null) Over(Rectangle.Empty, "", null); }

        static readonly Point Nowhere = new Point(-1, -1);
        Point mouse = Nowhere, left = Nowhere;
        /// Another window is in front now: nothing shows here until the mouse really moves again.
        public void Forget() { if (mouse != Nowhere) left = mouse; mouse = Nowhere; }

        /// Draws your picture again if it moves and shows something else by now.
        public void Step(long then, long now) { if (face != null && face.Moved(then, now)) Invalidate(Look.Px(Rectangle.Inflate(FaceAt, 1, 1))); }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            Look.Thin(g, Look.Lip, W - 1, 0, 1, H);
            // a white mark at the edge: tall beside the page that is open, short beside the one under the mouse
            for (int i = 0; i < Pages.Count; i++)
            {
                var p = Pages[i];
                if (!p.On && !p.Over) continue;
                float h = p.On ? 32 : 12;
                Look.Fill(g, Look.Head, new RectangleF(-4, Look.At(p).Top + (Look.At(p).Height - h) / 2, 8, h), 4);
            }
            Look.Face(g, me == "" ? "?" : me, true, FaceAt, letter, face);
        }
    }

    /// One page in the rail: a symbol over its name.
    public class RailButton : Button
    {
        static readonly Font font = Look.Body(9f);
        readonly string icon;
        bool on, over, down, badge;

        public RailButton(string text, string icon)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
            Text = text;
            this.icon = icon;
            Size = new Size(52, 48);
            AccessibleRole = AccessibleRole.PageTab;
        }

        public bool On { get { return on; } set { if (on != value) { on = value; AccessibleDescription = value ? "open" : ""; Invalidate(); } } }
        public bool Over { get { return over; } }

        /// A dot on the symbol: something new waits on that page, like an update.
        public bool Badge { get { return badge; } set { if (badge != value) { badge = value; Invalidate(); } } }

        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { if (down) { down = false; Invalidate(); } base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            if (on || over) Look.Fill(g, on ? Look.AccSoft : Look.RailHover, new RectangleF(0, 0, W, H), 12);
            Color c = on || over ? Look.Head : Look.Soft;
            float s = down ? 17 : 18;
            Look.Icon(g, icon, c, (W - s) / 2f, 6 + (18 - s) / 2f, s);
            Look.Draw(g, Text, font, new Rectangle(0, 26, W, 18), c, Look.OneLine | TextFormatFlags.HorizontalCenter);
            if (badge)
            {
                using (var ring = new SolidBrush(on ? Look.AccSoft : over ? Look.RailHover : Look.Bg)) g.FillEllipse(ring, W / 2f + 4, 2, 12, 12);
                using (var dot = new SolidBrush(Look.GoodText)) g.FillEllipse(dot, W / 2f + 6, 4, 8, 8);
            }
            if (Focused && ShowFocusCues) Look.Focus(g, Look.Acc, new RectangleF(1, 1, W - 2, H - 2), 11);
        }
    }

    /// The switch in the rail: whether keys play sounds for everyone, always in reach, also in a game's middle.
    public class RailSwitch : CheckBox
    {
        static readonly Font font = Look.Body(9f);
        bool over;

        public RailSwitch(int x, int y, bool on)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = false;
            Location = new Point(x, y);
            Size = new Size(52, 48);
            Text = "Keys play sounds";
            AccessibleName = "Keys play sounds for everyone";
            Cursor = Cursors.Hand;
            Checked = on;
            new ToolTip().SetToolTip(this, "Keys play sounds for everyone");
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            if (over) Look.Fill(g, Look.RailHover, new RectangleF(0, 0, W, H), 12);
            var track = new RectangleF((W - 36) / 2f, 6, 36, 20);
            Toggle.Switch(g, track, Checked, over);
            if (Focused && ShowFocusCues) Look.Focus(g, Look.Acc, RectangleF.Inflate(track, 3, 3), 13);
            Look.Draw(g, Checked ? "Live" : "Off", font, new Rectangle(0, 28, W, 18), over ? Look.Head : Look.Soft, Look.OneLine | TextFormatFlags.HorizontalCenter);
        }
    }
}

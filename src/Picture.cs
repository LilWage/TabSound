// The round pictures of people: your own, cut out of a photo, and the ones friends have.
// What friends send is never opened as a picture file: it is 96 by 96 plain pixels, so there is nothing in it to read wrong.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PartySoundboard
{
    public static class Picture
    {
        public const int Side = 96, Size = Side * Side * 3; // blue, green and red, row by row from the top
        public const string Ext = "pic";                    // in a SoundRef; no sound can be called that
        const int MaxFile = 20 * 1024 * 1024, MaxPixels = 40 * 1000 * 1000;

        /// A friend's picture as something to fetch.
        public static SoundRef Ref(string hash) { return new SoundRef { Hash = hash, Ext = Ext, Size = Size, Title = "picture" }; }

        public static Bitmap ToBitmap(byte[] b)
        {
            if (b == null || b.Length != Size) throw new ArgumentException("not a picture");
            var pic = new Bitmap(Side, Side, PixelFormat.Format24bppRgb);
            var d = pic.LockBits(new Rectangle(0, 0, Side, Side), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try { for (int y = 0; y < Side; y++) Marshal.Copy(b, y * Side * 3, new IntPtr(d.Scan0.ToInt64() + y * d.Stride), Side * 3); }
            finally { pic.UnlockBits(d); }
            return pic;
        }

        public static byte[] ToBytes(Bitmap pic)
        {
            var b = new byte[Size];
            var d = pic.LockBits(new Rectangle(0, 0, Side, Side), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try { for (int y = 0; y < Side; y++) Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + y * d.Stride), b, y * Side * 3, Side * 3); }
            finally { pic.UnlockBits(d); }
            return b;
        }

        /// Nothing from outside the circle stays in it: the corners repeat the circle's edge, so it still looks right when it is drawn smaller.
        public static byte[] OnlyCircle(byte[] b)
        {
            const double mid = (Side - 1) / 2.0, edge = Side / 2.0 - 1;
            for (int y = 0; y < Side; y++)
                for (int x = 0; x < Side; x++)
                {
                    double dx = x - mid, dy = y - mid, far = Math.Sqrt(dx * dx + dy * dy);
                    if (far <= Side / 2.0) continue;
                    int source = (int)Math.Round(mid + dy * edge / far) * Side + (int)Math.Round(mid + dx * edge / far);
                    Array.Copy(b, source * 3, b, (y * Side + x) * 3, 3);
                }
            return b;
        }

        /// Part of a picture, drawn at another size.
        public static Bitmap Draw(Image source, RectangleF part, int w, int h)
        {
            var to = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(to))
            using (var a = new ImageAttributes())
            {
                g.Clear(Look.Box); // behind what is see-through
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                a.SetWrapMode(WrapMode.TileFlipXY); // or the edges get mixed with what is behind
                g.DrawImage(source, new[] { new PointF(0, 0), new PointF(w, 0), new PointF(0, h) }, part, GraphicsUnit.Pixel, a);
            }
            return to;
        }

        /// The person's own file, turned the right way up and no larger than needed. Null, and why, if it can't be used.
        public static Bitmap Open(string path, out string why)
        {
            why = null;
            try
            {
                if (new FileInfo(path).Length > MaxFile) { why = "That file is too large: up to 20 MB works."; return null; }
                using (var m = new MemoryStream(File.ReadAllBytes(path))) // the file itself stays free
                using (var full = Image.FromStream(m, false, false))      // only its first lines so far
                {
                    if (full is Metafile) throw new ArgumentException(); // a list of drawing commands, not a photo
                    if ((long)full.Width * full.Height > MaxPixels) { why = "That picture is too large: up to 40 megapixels work."; return null; }
                    double s = Math.Min(1, Math.Min(640.0 / Math.Min(full.Width, full.Height), 4096.0 / Math.Max(full.Width, full.Height)));
                    var pic = Draw(full, new RectangleF(0, 0, full.Width, full.Height), Math.Max(1, (int)Math.Round(full.Width * s)), Math.Max(1, (int)Math.Round(full.Height * s)));
                    pic.RotateFlip(Turn(full));
                    return pic;
                }
            }
            catch (UnauthorizedAccessException) { why = "That file can't be opened."; }
            catch (IOException) { why = "That file can't be opened."; }
            catch (Exception) { why = "That isn't a picture that can be read."; } // (GDI+ even says "out of memory" for that)
            return null;
        }

        /// How a phone was held is only a note in the photo.
        static RotateFlipType Turn(Image i)
        {
            const int id = 0x112;
            if (!i.PropertyIdList.Contains(id)) return RotateFlipType.RotateNoneFlipNone;
            byte[] v = i.GetPropertyItem(id).Value;
            switch (v == null || v.Length < 2 ? 1 : BitConverter.ToUInt16(v, 0))
            {
                case 2: return RotateFlipType.RotateNoneFlipX;
                case 3: return RotateFlipType.Rotate180FlipNone;
                case 4: return RotateFlipType.Rotate180FlipX;
                case 5: return RotateFlipType.Rotate90FlipX;
                case 6: return RotateFlipType.Rotate90FlipNone;
                case 7: return RotateFlipType.Rotate270FlipX;
                case 8: return RotateFlipType.Rotate270FlipNone;
                default: return RotateFlipType.RotateNoneFlipNone;
            }
        }
    }

    /// A picture that is ready to be drawn, at each size it was needed in.
    public class Portrait : IDisposable
    {
        readonly Bitmap full;
        readonly Dictionary<int, Bitmap> sizes = new Dictionary<int, Bitmap>();

        public Portrait(byte[] data) { full = Picture.ToBitmap(data); }

        Bitmap At(int size)
        {
            Bitmap b;
            if (!sizes.TryGetValue(size, out b)) sizes[size] = b = Picture.Draw(full, new RectangleF(0, 0, Picture.Side, Picture.Side), size, size);
            return b;
        }

        /// Round, with a thin line around it, so a dark picture doesn't get lost on the black.
        public void Paint(Graphics g, RectangleF r)
        {
            int size = Math.Max(1, (int)Math.Round(r.Width * Look.Scale)); // in pixels of the screen
            using (var b = new TextureBrush(At(size), WrapMode.TileFlipXY))
            {
                b.TranslateTransform(r.X, r.Y);
                b.ScaleTransform(r.Width / size, r.Height / size);
                g.FillEllipse(b, r);
            }
            using (var p = new Pen(Look.Stroke, 1)) g.DrawEllipse(p, r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1);
        }

        public void Dispose()
        {
            foreach (var b in sizes.Values) b.Dispose();
            sizes.Clear();
            full.Dispose();
        }
    }

    /// Where the pictures are kept: your own next to the settings, friends' in the folder "pictures".
    public class Album
    {
        const int Most = 64;
        readonly string own, folder;
        readonly Dictionary<string, Portrait> ready = new Dictionary<string, Portrait>();
        readonly HashSet<string> absent = new HashSet<string>(); // looked for already

        /// Your own picture; null, and "" as its hash, without one.
        public Portrait Mine { get; private set; }
        public string MyHash { get; private set; }
        volatile byte[] mine;
        public byte[] MyBytes { get { return mine; } }

        public Album(string where)
        {
            MyHash = "";
            own = Path.Combine(where, "picture.bin");
            folder = Path.Combine(where, "pictures");
            try { if (File.Exists(own)) Take(File.ReadAllBytes(own)); } catch (Exception) { } // then there is none
        }

        void Take(byte[] b)
        {
            var now = b == null ? null : new Portrait(b);
            if (Mine != null) Mine.Dispose();
            Mine = now;
            mine = b;
            MyHash = b == null ? "" : SoundFormat.Hash(b);
        }

        /// Another picture for yourself, or none. False if it couldn't be saved.
        public bool SetMine(byte[] b)
        {
            Take(b);
            try
            {
                if (b == null) File.Delete(own); else Write(own, b);
                return true;
            }
            catch (Exception) { return false; }
        }

        static void Write(string path, byte[] b)
        {
            string part = path + ".part"; // never half a file
            File.WriteAllBytes(part, b);
            if (File.Exists(path)) File.Replace(part, path, null); else File.Move(part, path);
        }

        string At(string hash) { return Path.Combine(folder, hash + ".bin"); }

        /// A friend's picture, if it is here.
        public Portrait Find(string hash)
        {
            Portrait p;
            if (!SoundRef.IsHash(hash) || absent.Contains(hash)) return null;
            if (ready.TryGetValue(hash, out p)) return p;
            try
            {
                byte[] b = File.Exists(At(hash)) ? File.ReadAllBytes(At(hash)) : null;
                if (b != null && b.Length == Picture.Size && SoundFormat.Hash(b) == hash) return Keep(hash, b);
            }
            catch (Exception) { }
            if (absent.Count > 1000) absent.Clear();
            absent.Add(hash);
            return null;
        }

        Portrait Keep(string hash, byte[] b)
        {
            if (ready.Count >= Most) { foreach (var old in ready.Values) old.Dispose(); ready.Clear(); }
            absent.Remove(hash);
            return ready[hash] = new Portrait(b);
        }

        /// One that has just arrived. It shows even if it can't be saved.
        public void Add(string hash, byte[] b)
        {
            if (!SoundRef.IsHash(hash) || b == null || b.Length != Picture.Size || ready.ContainsKey(hash)) return;
            Keep(hash, b);
            try
            {
                Directory.CreateDirectory(folder);
                Write(At(hash), b);
                foreach (var f in new DirectoryInfo(folder).GetFiles("*.bin").OrderByDescending(x => x.LastWriteTimeUtc).Skip(Most)) f.Delete();
            }
            catch (Exception) { }
        }
    }

    /// Your picture in Settings, or the first letter of your name. A click changes it.
    public class FaceButton : Button
    {
        readonly Font letter = Look.Bold(13f);
        readonly ToolTip tip = new ToolTip();
        bool over;
        string who = "";
        Portrait face;

        public FaceButton(int x, int y, int size)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Location = new Point(x, y);
            Size = new Size(size, size);
            Cursor = Cursors.Hand;
            Set("", null);
        }

        public void Set(string name, Portrait picture)
        {
            who = name;
            face = picture;
            AccessibleName = picture == null ? "Choose a picture of yourself" : "Change your picture";
            tip.SetToolTip(this, picture == null ? "Choose a picture" : "Change or remove your picture");
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            var r = new RectangleF(3, 3, W - 6, H - 6);
            Look.Face(g, who, true, r, letter, face);
            if (over) using (var b = new SolidBrush(Color.FromArgb(40, Color.White))) g.FillEllipse(b, r);
            // a small plus says that it can be clicked
            if (face == null || over)
            {
                var dot = new RectangleF(W - 17, H - 17, 16, 16);
                using (var b = new SolidBrush(BackColor)) g.FillEllipse(b, RectangleF.Inflate(dot, 1, 1));
                using (var b = new SolidBrush(Look.Acc)) g.FillEllipse(b, dot);
                Look.Icon(g, "plus", Look.Ink, dot.X + 3, dot.Y + 3, 10);
            }
            if (Focused && ShowFocusCues) using (var p = new Pen(Look.Acc, 2)) g.DrawEllipse(p, 1, 1, W - 2, H - 2);
        }
    }

    /// The photo with a round window in it: what is inside becomes the picture. It is moved with the mouse or the arrow keys.
    public class CropView : Control
    {
        readonly Bitmap photo;
        double zoom = 1, cx, cy; // the middle of the round window, in the photo
        bool drag;
        Point last;
        public event Action Moved;
        /// The mouse wheel: 1 closer, -1 further away.
        public event Action<int> Wheel;

        public CropView(Bitmap photo, int x, int y, int size)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            this.photo = photo;
            Location = new Point(x, y);
            Size = new Size(size, size);
            Cursor = Cursors.SizeAll;
            AccessibleName = "Your photo";
            AccessibleDescription = "The arrow keys move it.";
            cx = photo.Width / 2.0;
            cy = photo.Height / 2.0;
        }

        /// How much of the photo is seen, as the side of a square.
        double Seen { get { return Math.Min(photo.Width, photo.Height) / zoom; } }
        public RectangleF Part { get { double s = Seen; return new RectangleF((float)(cx - s / 2), (float)(cy - s / 2), (float)s, (float)s); } }

        /// From 1, as much as fits, to 4.
        public double Zoom { get { return zoom; } set { zoom = Math.Max(1, Math.Min(4, value)); MoveBy(0, 0); } }

        /// Moves the photo by that many pixels of the screen, as far as it goes.
        public void MoveBy(double dx, double dy)
        {
            double s = Seen, k = s / Width;
            cx = Math.Max(s / 2, Math.Min(photo.Width - s / 2, cx - dx * k));
            cy = Math.Max(s / 2, Math.Min(photo.Height - s / 2, cy - dy * k));
            Invalidate();
            if (Moved != null) Moved();
        }

        public byte[] Cut() { using (var b = Picture.Draw(photo, Part, Picture.Side, Picture.Side)) return Picture.OnlyCircle(Picture.ToBytes(b)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            drag = true;
            last = e.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!drag) return;
            MoveBy(e.X - last.X, e.Y - last.Y);
            last = e.Location;
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) drag = false; }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (Wheel != null) Wheel(Math.Sign(e.Delta)); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            // the round window goes where the arrow points
            int step = Look.Px(8);
            if (e.KeyCode == Keys.Left) MoveBy(step, 0);
            if (e.KeyCode == Keys.Right) MoveBy(-step, 0);
            if (e.KeyCode == Keys.Up) MoveBy(0, step);
            if (e.KeyCode == Keys.Down) MoveBy(0, -step);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int W, H;
            var g = Look.Start(e, this, out W, out H);
            g.Clear(BackColor);
            g.InterpolationMode = drag ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBilinear;
            g.DrawImage(photo, new RectangleF(0, 0, W, H), Part, GraphicsUnit.Pixel);
            var r = new RectangleF(1, 1, W - 2, H - 2);
            using (var around = new GraphicsPath())
            using (var dark = new SolidBrush(Color.FromArgb(170, Look.Card)))
            {
                around.AddRectangle(new RectangleF(-1, -1, W + 2, H + 2));
                around.AddEllipse(r); // a hole in it
                g.FillPath(dark, around);
            }
            using (var p = new Pen(Focused ? Look.Acc : Look.Head, 2)) g.DrawEllipse(p, r);
        }
    }

    /// Choosing the part of a photo: over the page Settings while it is open.
    public class Cropper : Panel
    {
        static readonly Font body = Look.Body(9.75f);
        readonly CropView view;
        readonly Slider zoom;
        readonly Bitmap photo;
        readonly string name;
        Portrait now;
        public event Action<byte[]> Used;
        public event Action Cancelled;
        public CropView View { get { return view; } }

        /// The photo is thrown away with it.
        public Cropper(Bitmap photo, string name, Rectangle where)
        {
            this.photo = photo;
            this.name = name;
            Bounds = where;
            BackColor = Look.Bg;
            AccessibleName = "Your picture";
            const int side = 360, x = 16 + side + 28, w = 300;
            var card = new Card(16, 60, Width - 32, side + 32, "") { AccessibleName = "Your picture" };
            view = new CropView(photo, 16, 16, side) { TabIndex = 0 };
            card.Controls.Add(view);
            card.Controls.Add(Look.Text("Your picture", x - 2, 16, 13.5f, Look.Head, true));
            card.Controls.Add(Look.Para("Drag the photo, or use the arrow keys. Friends in your room get only what is in the circle.", x, 50, w, 40, 9.75f, Look.Dim));
            card.Controls.Add(Look.Text("Zoom", x - 1, 112, 9.75f, Look.Fg, true));
            zoom = new Slider { Location = new Point(x - 10, 134), Size = new Size(w + 20, 32), Accent = Look.Acc, Line = Look.Down, AccessibleName = "Zoom", TabIndex = 1 };
            zoom.Changed += () => view.Zoom = 1 + 3 * zoom.Value / 100.0;
            view.Wheel += n => zoom.Value += 5 * n;
            card.Controls.Add(zoom);
            card.Controls.Add(Look.Text("In the room", x - 1, 186, 9.75f, Look.Fg, true));
            card.Paint += (s, e) =>
            {
                // as in the list of people, and larger
                var g = e.Graphics;
                Look.Fill(g, Look.Bg, new RectangleF(x, 212, w, 48), Look.Radius);
                Look.Face(g, this.name, true, new RectangleF(x + 12, 225, 22, 22), body, now);
                Look.Draw(g, this.name, body, new Rectangle(x + 42, 212, w - 110, 48), Look.Fg, Look.OneLine);
                Look.Face(g, this.name, true, new RectangleF(x + w - 46, 219, 34, 34), body, now);
            };
            var use = Look.Btn("Use it", x, 340, 140, 36, true);
            use.TabIndex = 2;
            use.Click += (s, e) => Use();
            card.Controls.Add(use);
            var no = Look.Btn("Cancel", x + 150, 340, 110, 36, false);
            no.TabIndex = 3;
            no.Click += (s, e) => Cancel();
            card.Controls.Add(no);
            Controls.Add(card);
            view.Moved += () => { Preview(); card.Invalidate(Look.Px(new Rectangle(x, 212, w, 48))); };
            Preview();
        }

        void Preview()
        {
            if (now != null) now.Dispose();
            now = new Portrait(view.Cut());
        }

        public void Use() { if (Used != null) Used(view.Cut()); }
        public void Cancel() { if (Cancelled != null) Cancelled(); }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (k == Keys.Escape) { Cancel(); return true; }
            if (k == Keys.Enter && view.Focused) { Use(); return true; }
            return base.ProcessCmdKey(ref m, k);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            if (now != null) now.Dispose();
            photo.Dispose();
        }
    }
}

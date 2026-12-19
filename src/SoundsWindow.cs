// "Sounds": Tab and ten more keys with a sound each. All rows are always there, so nothing scrolls or moves.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PartySoundboard
{
    /// Colours and controls that all windows share.
    public static class Look
    {
        public static readonly Color Bg = Color.FromArgb(19, 21, 26), Box = Color.FromArgb(31, 35, 43), Edge = Color.FromArgb(55, 61, 72), Fg = Color.FromArgb(232, 235, 240),
            Dim = Color.FromArgb(138, 147, 160), Acc = Color.FromArgb(53, 208, 186), Ink = Color.FromArgb(5, 20, 17), Bad = Color.FromArgb(255, 120, 110);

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

        public static Button Btn(string t, int x, int y, int w, int h, bool strong)
        {
            var b = new Button { Text = t, Location = new Point(x, y), Size = new Size(w, h), FlatStyle = FlatStyle.Flat, UseMnemonic = false,
                BackColor = strong ? Acc : Box, ForeColor = strong ? Ink : Fg, Cursor = Cursors.Hand,
                Font = new Font(strong ? "Segoe UI Semibold" : "Segoe UI", 9.5f) };
            b.FlatAppearance.BorderColor = strong ? Acc : Edge;
            return b;
        }

        public static void Strong(Button b, bool strong)
        {
            b.BackColor = strong ? Acc : Box;
            b.ForeColor = strong ? Ink : Fg;
            b.FlatAppearance.BorderColor = strong ? Acc : Edge;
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
    }

    /// One key with a sound.
    public class Binding
    {
        public Combo Key;
        public SoundFile Sound;
        public string Missing = ""; // a file name from the settings that isn't in the folder any more
        public string Alone = "";   // Tab only: a file from an older version that friends can't have, like a very large one
    }

    public class SoundsWindow : Form
    {
        public const int Rows = 10, TabRow = Rows; // Tab is at the top, the others follow
        const int RowTop = 62, RowStep = 34, RowHeight = 30;

        readonly Binding[] keys;
        readonly Binding tab;
        readonly Library library;
        readonly Button[] btnKey = new Button[Rows + 1], btnSound = new Button[Rows + 1], btnPlay = new Button[Rows + 1], btnClear = new Button[Rows + 1];
        readonly Label lblStatus;
        readonly Button btnAgain;
        int capturing = -1;

        public event Action Changed;             // keys or sounds: save and tell friends
        public event Action<Binding> Try;        // play it just here
        public event Action AskAgain;            // forget every "No"

        const string Hint = "Click a key or a sound to change it, or drop files here.";

        Binding At(int i) { return i == TabRow ? tab : keys[i]; }

        public SoundsWindow(Binding tab, Binding[] keys, Library library)
        {
            this.tab = tab;
            this.keys = keys;
            this.library = library;
            Text = "Sounds";
            ClientSize = new Size(440, 506);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Look.Bg;
            ForeColor = Look.Fg;
            Font = new Font("Segoe UI", 9.5f);
            Icon = Look.AppIcon(SystemInformation.SmallIconSize);
            DoubleBuffered = true;
            KeyPreview = true;
            AllowDrop = true;

            Controls.Add(Look.Text("Friends get each sound after they accept it once.", 16, 12, 9.5f, Look.Dim, false));
            Controls.Add(Look.Text("Key", 16, 40, 9f, Look.Dim, false));
            Controls.Add(Look.Text("Sound", 184, 40, 9f, Look.Dim, false));
            for (int n = 0; n <= Rows; n++)
            {
                int i = n, y = RowTop + (i == TabRow ? 0 : i + 1) * RowStep;
                btnKey[i] = Look.Btn("", 16, y, 160, RowHeight, false);
                btnKey[i].AutoEllipsis = true;
                btnKey[i].Click += (s, e) => { if (i == TabRow) { StopCapture(Hint, false); Say("Tab always has this row. Other keys go below.", false); } else if (capturing == i) StopCapture(Hint, false); else WaitForKey(i); };
                btnSound[i] = Look.Btn("", 184, y, 164, RowHeight, false);
                btnSound[i].TextAlign = ContentAlignment.MiddleLeft;
                btnSound[i].AutoEllipsis = true;
                btnSound[i].Click += (s, e) => Choose(i);
                btnPlay[i] = Look.Btn("▶", 356, y, 30, RowHeight, false);
                btnPlay[i].Click += (s, e) => { StopCapture(Hint, false); if (Try != null) Try(At(i)); };
                btnClear[i] = Look.Btn("✕", 394, y, 30, RowHeight, false);
                btnClear[i].Click += (s, e) => Clear(i);
                foreach (var b in new[] { btnKey[i], btnSound[i], btnPlay[i], btnClear[i] }) { b.TabStop = false; Controls.Add(b); }
            }
            lblStatus = Look.Line(16, 442, 408, 20, 9.5f, Look.Dim);
            Controls.Add(lblStatus);
            var folder = Look.Btn("Open the folder", 16, 468, 200, 28, false);
            folder.Click += (s, e) => OpenFolder();
            folder.TabStop = false;
            Controls.Add(folder);
            btnAgain = Look.Btn("Ask again about refused ones", 224, 468, 200, 28, false);
            btnAgain.Click += (s, e) => { if (AskAgain != null) AskAgain(); Say("Friends' sounds you said No to are offered again.", false); };
            btnAgain.TabStop = false;
            Controls.Add(btnAgain);

            DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) Drop(files, RowAt(PointToClient(new Point(e.X, e.Y)).Y));
            };
            Deactivate += (s, e) => StopCapture(Hint, false);
            Say(Hint, false);
            ShowRows();
        }

        int RowAt(int y)
        {
            int i = (y - RowTop) / RowStep;
            return y < RowTop || i > Rows ? -1 : i == 0 ? TabRow : i - 1;
        }

        void Say(string s, bool bad)
        {
            lblStatus.ForeColor = bad ? Look.Bad : s == Hint ? Look.Dim : Look.Acc;
            lblStatus.Text = s;
        }

        static void Set(Button b, string text, Color c) { if (b.Text != text) b.Text = text; if (b.ForeColor != c) b.ForeColor = c; }

        public void ShowRows()
        {
            for (int i = 0; i < Rows; i++)
            {
                var k = keys[i];
                bool now = capturing == i;
                Set(btnKey[i], now ? "Press keys…" : k.Key.IsNone ? "Set key" : k.Key.Name, now ? Look.Acc : k.Key.IsNone ? Look.Dim : Look.Fg);
                btnKey[i].FlatAppearance.BorderColor = now ? Look.Acc : Look.Edge;
                Set(btnSound[i], k.Sound != null ? k.Sound.Ref.Title : k.Missing != "" ? "File is gone: choose again" : "Choose a sound…", k.Sound != null ? Look.Fg : k.Missing != "" ? Look.Bad : Look.Dim);
                btnPlay[i].Enabled = k.Sound != null;
                btnClear[i].Enabled = k.Sound != null || !k.Key.IsNone || k.Missing != "";
            }
            bool usual = tab.Sound != null && tab.Sound.Ref.Hash == Sound.DefaultHash, any = tab.Sound != null || tab.Alone != "";
            Set(btnKey[TabRow], "Tab", Look.Fg);
            Set(btnSound[TabRow], usual ? "scoreboard (default)" : tab.Sound != null ? tab.Sound.Ref.Title : tab.Alone != "" ? tab.Alone + " (only you)" : "File is gone: choose again", any ? Look.Fg : Look.Bad);
            btnPlay[TabRow].Enabled = any;
            btnClear[TabRow].Enabled = !usual; // back to the default
        }

        void Done()
        {
            ShowRows();
            if (Changed != null) Changed();
        }

        // ---- keys

        public void WaitForKey(int i)
        {
            capturing = i;
            Say("Press a key with Ctrl, Shift or Alt. F-keys work alone. Esc stops.", false);
            ShowRows();
            ActiveControl = null;
        }

        void StopCapture(string say, bool bad)
        {
            if (capturing < 0) return;
            capturing = -1;
            Say(say, bad);
            ShowRows();
        }

        protected override bool ProcessCmdKey(ref Message m, Keys keyData)
        {
            if (capturing < 0) return base.ProcessCmdKey(ref m, keyData);
            int vk = (int)(keyData & Keys.KeyCode);
            if (vk == 0x1B) { StopCapture(Hint, false); return true; }
            if (Trigger.ModifierOf(vk) != 0) return true; // the other key is still to come
            bool extended = ((long)m.LParam & 0x1000000) != 0;
            int mods = ((keyData & Keys.Control) != 0 ? Combo.Ctrl : 0) | ((keyData & Keys.Shift) != 0 ? Combo.Shift : 0) | ((keyData & Keys.Alt) != 0 ? Combo.Alt : 0);
            SetKey(capturing, new Combo(mods, Combo.Pad(vk, extended)));
            return true;
        }

        /// Takes the key, or says why not and keeps waiting for another.
        public bool SetKey(int i, Combo c)
        {
            string why = c.Problem();
            for (int k = 0; k < Rows && why == null; k++)
                if (k != i && keys[k].Key.Equals(c)) why = c.Name + " is already used" + (keys[k].Sound != null ? " for " + keys[k].Sound.Ref.Title : " in another row") + ".";
            if (why != null) { Say(why, true); return false; }
            capturing = -1;
            keys[i].Key = c;
            if (c.IsTyping) Say(c.Name + " is set. It also plays when you type it, like in a chat.", false);
            else Say(keys[i].Sound != null ? c.Name + " plays " + keys[i].Sound.Ref.Title + "." : c.Name + " is set. Now choose a sound for it.", false);
            Done();
            return true;
        }

        // ---- sounds

        void Choose(int i)
        {
            StopCapture(Hint, false);
            using (var d = new OpenFileDialog { Title = "Choose a sound", Filter = Converter.Filter, InitialDirectory = At(i).Sound != null && Directory.Exists(library.Folder) ? library.Folder : "" })
                if (d.ShowDialog(this) == DialogResult.OK) SetSound(i, d.FileName);
        }

        public bool SetSound(int i, string path)
        {
            SoundFile s;
            Cursor.Current = Cursors.WaitCursor; // a long one takes a moment to convert
            try { s = library.Add(path); }
            catch (InvalidDataException ex) { Say(ex.Message, true); return false; }
            catch (Exception) { Say("That file couldn't be copied. Is the disk full or write-protected?", true); return false; }
            Put(i, s);
            if (i == TabRow) { Say("Tab plays " + s.Ref.Title + "." + (s.Ref.Hash == Sound.DefaultHash ? "" : " Friends are asked once to accept it."), false); Done(); return true; }
            Say(keys[i].Key.IsNone ? s.Ref.Title + " is in. Now press its key." : keys[i].Key.Name + " plays " + s.Ref.Title + ".", false);
            Done();
            if (keys[i].Key.IsNone && Visible) { WaitForKey(i); Say("Now press the key for " + s.Ref.Title + ", like Ctrl+1.", false); }
            return true;
        }

        void Put(int i, SoundFile s) { var k = At(i); k.Sound = s; k.Missing = k.Alone = ""; }

        /// Files dropped on the window: the first one goes where it was dropped, the others into free rows.
        public void Drop(string[] files, int row)
        {
            StopCapture(Hint, false);
            int done = 0, left = 0;
            string error = null;
            Cursor.Current = Cursors.WaitCursor;
            foreach (string f in files)
            {
                int i = done == 0 && row >= 0 ? row : Array.FindIndex(keys, k => k.Sound == null && k.Missing == "");
                if (i < 0) { left++; continue; }
                try { Put(i, library.Add(f)); done++; }
                catch (InvalidDataException ex) { error = ex.Message; }
                catch (Exception) { error = "A file couldn't be copied."; }
            }
            if (done > 0) Done();
            if (error != null) Say(error, true);
            else if (left > 0) Say("All " + Rows + " rows are full. " + left + " left out.", true);
            else if (done > 0)
            {
                int i = Array.FindIndex(keys, k => k.Sound != null && k.Key.IsNone);
                if (i < 0) Say(done == 1 ? "Added." : done + " sounds added.", false);
                else if (Visible) { WaitForKey(i); Say("Now press the key for " + keys[i].Sound.Ref.Title + ", like Ctrl+1.", false); }
            }
        }

        public void Clear(int i)
        {
            StopCapture(Hint, false);
            if (i == TabRow)
            {
                try { Put(i, library.Default()); Say("Tab plays the default sound again.", false); }
                catch { Say("The default sound couldn't be saved. Is the disk full?", true); }
                Done();
                return;
            }
            keys[i].Key = new Combo();
            keys[i].Sound = null;
            keys[i].Missing = "";
            Say(Hint, false);
            Done();
        }

        void OpenFolder()
        {
            StopCapture(Hint, false);
            try
            {
                Directory.CreateDirectory(library.Folder);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + library.Folder + "\"");
            }
            catch { Say("The folder couldn't be opened.", true); }
        }

        public bool CanAskAgain { set { btnAgain.Enabled = value; } }
        public string StatusText { get { return lblStatus.Text; } }
        public bool IsCapturing { get { return capturing >= 0; } }

        /// Beside the main window, wherever there is room for all of it.
        public void ShowNextTo(Form main)
        {
            if (!Visible)
            {
                var area = Screen.FromControl(main).WorkingArea;
                Look.Fit(this, area.Height);
                int x = main.Right + 8;
                if (x + Width > area.Right) x = main.Left - Width - 8;
                if (x < area.Left) x = Math.Max(area.Left, Math.Min(main.Left + 40, area.Right - Width));
                Location = new Point(x, Math.Max(area.Top, Math.Min(main.Top, area.Bottom - Height)));
                Show(main);
            }
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopCapture(Hint, false);
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); if (Owner != null) Owner.Activate(); }
            base.OnFormClosing(e);
        }
    }
}

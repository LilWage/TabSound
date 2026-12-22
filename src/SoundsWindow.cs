// "Sounds": Tab and ten more keys with a sound each. All rows are always there, so nothing scrolls or moves. It is a page
// of the main window (a form inside it), beside cards for recording, about what files work and about refused sounds.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PartySoundboard
{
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
        const int RowTop = 58, RowStep = 34, RowHeight = 30;

        readonly Binding[] keys;
        readonly Binding tab;
        readonly Library library;
        readonly RoundButton[] btnKey = new RoundButton[Rows + 1], btnSound = new RoundButton[Rows + 1], btnPlay = new RoundButton[Rows + 1], btnClear = new RoundButton[Rows + 1];
        readonly Label lblStatus, lblRefused;
        readonly Button btnAgain;
        readonly Card card, cardRecord;
        readonly TextBox txtRecord;
        readonly RoundButton btnRecord;
        readonly Meter meter;
        readonly Recorder recorder = new Recorder();
        readonly Timer recording = new Timer { Interval = 50 };
        int capturing = -1;

        public event Action Changed;             // keys or sounds: save and tell friends
        public event Action<Binding> Try;        // play it just here
        public event Action AskAgain;            // forget every "No"
        public event Action Wanted;              // to be shown: the main window opens this page
        public event Action Back;                // closed: the main window goes back to the room

        const string Hint = "Click a key or a sound to change it, or drop files here.";

        Binding At(int i) { return i == TabRow ? tab : keys[i]; }

        public SoundsWindow(Binding tab, Binding[] keys, Library library)
        {
            this.tab = tab;
            this.keys = keys;
            this.library = library;
            Text = "Sounds";
            TopLevel = false;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            Size = new Size(844, 472);
            BackColor = Look.Bg;
            ForeColor = Look.Fg;
            Font = Look.Body(9.75f);
            DoubleBuffered = true;
            KeyPreview = true;
            AllowDrop = true;

            card = new Card(0, 0, 580, 472, "Your keys") { AccessibleName = "Your keys" };
            // a label's text begins 3 after the label itself
            card.Controls.Add(Look.Text("Key", 9, 36, 9f, Look.Dim, false));
            card.Controls.Add(Look.Text("Sound", 175, 36, 9f, Look.Dim, false));
            for (int n = 0; n <= Rows; n++)
            {
                int i = n, y = RowTop + (i == TabRow ? 0 : i + 1) * RowStep;
                card.Rule(y - 3);
                btnKey[i] = Look.Btn("", 12, y, 152, RowHeight, false);
                btnKey[i].Kind = RoundButton.Kinds.Key;
                btnKey[i].Font = Look.Mono(8.25f, true);
                btnKey[i].AutoEllipsis = true;
                btnKey[i].Click += (s, e) => { if (i == TabRow) { StopCapture(Hint, false); Say("Tab always has this row. Other keys go below.", false); } else if (capturing == i) StopCapture(Hint, false); else WaitForKey(i); };
                btnSound[i] = Look.Btn("", 168, y, 326, RowHeight, false);
                btnSound[i].Kind = RoundButton.Kinds.Cell;
                btnSound[i].Font = Look.Body(9.75f);
                btnSound[i].TextAlign = ContentAlignment.MiddleLeft;
                btnSound[i].AutoEllipsis = true;
                btnSound[i].Click += (s, e) => Choose(i);
                btnPlay[i] = Look.Btn("▶", 500, y, 32, RowHeight, false);
                btnPlay[i].Kind = RoundButton.Kinds.Play;
                btnPlay[i].Click += (s, e) => { StopCapture(Hint, false); if (Try != null) Try(At(i)); };
                btnClear[i] = Look.Btn("✕", 536, y, 32, RowHeight, false);
                btnClear[i].Kind = i == TabRow ? RoundButton.Kinds.Reset : RoundButton.Kinds.Clear;
                btnClear[i].Click += (s, e) => Clear(i);
                // the keyboard goes through the rows as they are seen: Tab first, then left to right
                int seen = (i == TabRow ? 0 : i + 1) * 4, col = 0;
                foreach (var b in new[] { btnKey[i], btnSound[i], btnPlay[i], btnClear[i] }) { b.TabIndex = seen + col++; card.Controls.Add(b); }
            }
            card.Rule(RowTop + (Rows + 1) * RowStep - 3);
            lblStatus = Look.Line(9, 440, 562, 20, 9.75f, Look.Dim);
            card.Controls.Add(lblStatus);
            Controls.Add(card);

            // the microphone: what it records goes into the first free row
            cardRecord = new Card(590, 0, 254, 136, "Record a sound");
            var name = new Field(12, 36, 230, 32) { Hint = "Name it, if you like" };
            txtRecord = name.Box;
            txtRecord.AccessibleName = "Name of the recording";
            txtRecord.MaxLength = 24;
            txtRecord.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; btnRecord.PerformClick(); } };
            cardRecord.Controls.Add(name);
            meter = new Meter(12, 78, 230);
            cardRecord.Controls.Add(meter);
            btnRecord = Look.Btn("", 12, 92, 230, 32, false);
            btnRecord.Click += (s, e) => { if (recorder.On) Finish(); else Record(); };
            cardRecord.Controls.Add(btnRecord);
            Controls.Add(cardRecord);
            recording.Tick += (s, e) =>
            {
                recorder.Take();
                if (recorder.Lost || recorder.Seconds >= Recorder.MaxSeconds) Finish(); else ShowRecording();
            };
            VisibleChanged += (s, e) => { if (!Visible) StopRecording(); }; // (Windows only says so when this page itself is hidden: see StopRecording)
            ShowRecording();

            // what works, and the folder the copies go to
            var works = new Card(590, 146, 254, 176, "What works");
            works.Controls.Add(Look.Para("mp3, wav, ogg, m4a, flac, wma, and the sound of a video like mp4. Up to about two minutes.", 9, 36, 236, 54, 9.75f, Look.Fg));
            works.Controls.Add(Look.Para("A copy goes into the sounds folder, so the original can be moved or deleted.", 9, 90, 236, 32, 9f, Look.Dim));
            var folder = Look.Btn("Open the folder", 12, 132, 230, 32, false);
            folder.Icon = "folder";
            folder.Click += (s, e) => OpenFolder();
            folder.TabIndex = (Rows + 1) * 4;
            works.Controls.Add(folder);
            Controls.Add(works);

            // friends' sounds that were refused
            var refused = new Card(590, 332, 254, 140, "Sounds you said No to");
            lblRefused = Look.Para("", 9, 36, 236, 56, 9.75f, Look.Fg);
            refused.Controls.Add(lblRefused);
            btnAgain = Look.Btn("Ask again", 12, 96, 230, 32, false);
            btnAgain.AccessibleName = "Ask again about refused ones";
            btnAgain.Click += (s, e) => { if (AskAgain != null) AskAgain(); Say("Friends' sounds you said No to are offered again.", false); CanAskAgain = false; };
            btnAgain.TabIndex = (Rows + 1) * 4 + 1;
            refused.Controls.Add(btnAgain);
            Controls.Add(refused);
            CanAskAgain = false;

            DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) Drop(files, RowAt(PointToClient(new Point(e.X, e.Y)).Y));
            };
            Deactivate += (s, e) => StopCapture(Hint, false);
            Leave += (s, e) => StopCapture(Hint, false);
            Say(Hint, false);
            ShowRows();
        }

        int RowAt(int y)
        {
            y = Look.Units(y);
            int i = (y - RowTop) / RowStep;
            return y < RowTop || i > Rows ? -1 : i == 0 ? TabRow : i - 1;
        }

        void Say(string s, bool bad)
        {
            lblStatus.ForeColor = bad ? Look.Bad : s == Hint ? Look.Dim : Look.AccLight;
            lblStatus.Text = s;
        }

        static void Set(Button b, string text, Color c) { if (b.Text != text) b.Text = text; if (b.ForeColor != c) b.ForeColor = c; }

        public void ShowRows()
        {
            for (int i = 0; i < Rows; i++)
            {
                var k = keys[i];
                bool now = capturing == i;
                Set(btnKey[i], now ? "Press keys…" : k.Key.IsNone ? "Set key" : k.Key.Name, now ? Look.AccLight : k.Key.IsNone ? Look.Dim : Look.Head);
                btnKey[i].Lit = now;
                btnKey[i].Empty = k.Key.IsNone;
                Set(btnSound[i], k.Sound != null ? k.Sound.Ref.Title : k.Missing != "" ? "File is gone: choose again" : "Choose a sound…", k.Sound != null ? Look.Head : k.Missing != "" ? Look.Bad : Look.Dim);
                btnSound[i].Note = k.Sound != null ? SoundFormat.SizeText(k.Sound.Ref.Size) : k.Missing != "" ? k.Missing : "";
                btnSound[i].Empty = k.Sound == null && k.Missing == "";
                btnPlay[i].Enabled = k.Sound != null;
                btnClear[i].Enabled = k.Sound != null || !k.Key.IsNone || k.Missing != "";
                Describe(i, k.Key.IsNone ? "row " + (i + 2) : k.Key.Name);
            }
            bool usual = tab.Sound != null && tab.Sound.Ref.Hash == Sound.DefaultHash, any = tab.Sound != null || tab.Alone != "";
            Set(btnKey[TabRow], "Tab", Look.Head);
            btnKey[TabRow].SecondEdge = true;
            btnKey[TabRow].Note = "always here";
            Set(btnSound[TabRow], usual ? "scoreboard (default)" : tab.Sound != null ? tab.Sound.Ref.Title : tab.Alone != "" ? tab.Alone + " (only you)" : "File is gone: choose again", any ? Look.Head : Look.Bad);
            btnSound[TabRow].Note = tab.Sound != null && !usual ? SoundFormat.SizeText(tab.Sound.Ref.Size) : "";
            int used = 1 + keys.Count(k => !k.Key.IsNone || k.Sound != null || k.Missing != "");
            card.Aside = used + " of " + (Rows + 1) + " used";
            btnPlay[TabRow].Enabled = any;
            btnClear[TabRow].Enabled = !usual; // back to the default
            Describe(TabRow, "Tab");
        }

        /// What a screen reader says for the buttons of a row, which show only a symbol or a name.
        void Describe(int i, string key)
        {
            string play = "Play the sound of " + key + " only for you", clear = i == TabRow ? "Give Tab its default sound back" : "Empty the row of " + key;
            if (btnPlay[i].AccessibleName != play) btnPlay[i].AccessibleName = play;
            if (btnClear[i].AccessibleName != clear) btnClear[i].AccessibleName = clear;
            string sound = "Sound for " + key + ": " + btnSound[i].Text;
            if (btnSound[i].AccessibleName != sound) btnSound[i].AccessibleName = sound;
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
            if (!TopLevel && CanFocus) Focus(); // the keys come here, not to a button
        }

        /// The next row without a key waits for one.
        public void AddKey()
        {
            int i = Array.FindIndex(keys, k => k.Key.IsNone && k.Sound == null && k.Missing == "");
            if (i < 0) i = Array.FindIndex(keys, k => k.Key.IsNone);
            if (i < 0) { StopCapture(Hint, false); Say("All " + Rows + " rows have a key. Empty one with its bin first.", true); return; }
            WaitForKey(i);
        }

        /// Stops waiting for a key, e.g. when another page is opened.
        public void Stop() { StopCapture(Hint, false); }

        void StopCapture(string say, bool bad)
        {
            if (capturing < 0) return;
            capturing = -1;
            Say(say, bad);
            ShowRows();
        }

        protected override bool ProcessCmdKey(ref Message m, Keys keyData)
        {
            if (recorder.On && capturing < 0 && keyData == Keys.Escape) { Discard(); return true; }
            if (capturing < 0 && keyData == Keys.Escape && TopLevel) { Close(); return true; } // it only hides
            if (capturing < 0) return base.ProcessCmdKey(ref m, keyData);
            return TakeKey(ref m, keyData);
        }

        /// While a row waits for a key: takes it, or says why not.
        public bool TakeKey(ref Message m, Keys keyData)
        {
            if (capturing < 0) return false;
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
            Placed(i, s);
            return true;
        }

        /// A new sound for a row: says so, and waits for its key if it has none yet.
        void Placed(int i, SoundFile s)
        {
            Put(i, s);
            if (i == TabRow) { Say("Tab plays " + s.Ref.Title + "." + (s.Ref.Hash == Sound.DefaultHash ? "" : " Friends are asked once to accept it."), false); Done(); return; }
            Say(keys[i].Key.IsNone ? s.Ref.Title + " is in. Now press its key." : keys[i].Key.Name + " plays " + s.Ref.Title + ".", false);
            Done();
            if (keys[i].Key.IsNone && Visible) { WaitForKey(i); Say("Now press the key for " + s.Ref.Title + ", like Ctrl+1.", false); }
        }

        int FreeRow() { return Array.FindIndex(keys, k => k.Sound == null && k.Missing == ""); }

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
                int i = done == 0 && row >= 0 ? row : FreeRow();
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

        // ---- recording

        void Record()
        {
            StopCapture(Hint, false);
            if (FreeRow() < 0) { Say("All " + Rows + " rows have a sound. Empty one with its bin first.", true); return; }
            string why = recorder.Start();
            if (why != null) { Say(why, true); return; }
            recording.Start();
            ShowRecording();
            Say("Recording. Click Stop when you're done, or press Esc to throw it away.", false);
        }

        void ShowRecording()
        {
            bool on = recorder.On;
            string text = on ? "Stop" : "Record";
            if (btnRecord.Text != text)
            {
                btnRecord.Text = text;
                btnRecord.Icon = on ? "square" : "dot";
                btnRecord.Strong = on;
                btnRecord.AccessibleName = on ? "Stop recording" : "Record with the microphone";
            }
            int s = (int)recorder.Seconds;
            cardRecord.Aside = on ? s / 60 + ":" + (s % 60).ToString("00") : "";
            meter.Level = recorder.Level;
        }

        void Finish()
        {
            if (!recorder.On) return;
            recording.Stop();
            short[] all = recorder.Stop();
            ShowRecording();
            Recorded(all);
        }

        /// The microphone is never open without being seen: the main window calls this when it shows another page or
        /// hides. What was recorded is thrown away, so nothing gets onto a key unnoticed. True if there was something.
        public bool StopRecording()
        {
            if (!recorder.On) return false;
            Discard();
            return true;
        }

        public bool IsRecording { get { return recorder.On; } }

        void Discard()
        {
            recording.Stop();
            recorder.Stop();
            ShowRecording();
            Say("The recording was thrown away.", false);
        }

        /// Keeps what was recorded, without the quiet at its ends, and puts it into the first free row.
        public bool Recorded(short[] all)
        {
            short[] heard = Recorder.Trim(all);
            if (heard.Length == 0) { Say("Nothing was heard. Check the microphone in Windows' sound and privacy settings.", true); return false; }
            SoundFile s;
            Cursor.Current = Cursors.WaitCursor; // a long one takes a moment to convert
            try { s = library.AddRecorded(new Pcm { Rate = Recorder.Rate, Channels = 1, Samples = heard }, txtRecord.Text); }
            catch (InvalidDataException ex) { Say(ex.Message, true); return false; }
            catch (Exception) { Say("The recording couldn't be saved. Is the disk full or write-protected?", true); return false; }
            txtRecord.Text = "";
            int i = FreeRow();
            if (i < 0) Say("All " + Rows + " rows are full now. The recording is in the sounds folder.", true);
            else Placed(i, s);
            return true;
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

        public bool CanAskAgain
        {
            set
            {
                btnAgain.Enabled = value;
                lblRefused.Text = value ? "Friends' sounds you said No to stay away until you ask again." : "None. When you say No to a friend's sound, it stays away until you ask again here.";
                lblRefused.ForeColor = value ? Look.Fg : Look.Dim;
            }
        }
        public string StatusText { get { return lblStatus.Text; } }
        public bool IsCapturing { get { return capturing >= 0; } }

        /// Beside the main window, wherever there is room for all of it.
        public void ShowNextTo(Form main)
        {
            if (!TopLevel) { if (Wanted != null) Wanted(); return; }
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

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (TopLevel) Look.Frame(this);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { recording.Dispose(); recorder.Dispose(); }
            base.Dispose(disposing);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopCapture(Hint, false);
            if (!TopLevel && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; if (Back != null) Back(); }
            else if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); if (Owner != null) Owner.Activate(); }
            base.OnFormClosing(e);
        }
    }
}

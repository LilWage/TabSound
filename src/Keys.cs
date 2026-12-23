// Keys: which ones are watched, and noticing them while a game has the focus.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace PartySoundboard
{
    /// A key with Ctrl, Shift or Alt, like Ctrl+1.
    public struct Combo : IEquatable<Combo>
    {
        public const int Ctrl = 1, Shift = 2, Alt = 4, Win = 8; // Win is never part of one
        public readonly int Mods, Vk;

        public Combo(int mods, int vk) { Mods = mods; Vk = vk; }

        public static readonly Combo Tab = new Combo(0, 0x09);
        public bool IsNone { get { return Vk == 0; } }
        public bool Equals(Combo o) { return Mods == o.Mods && Vk == o.Vk; }
        public override bool Equals(object o) { return o is Combo && Equals((Combo)o); }
        public override int GetHashCode() { return Mods * 1000 + Vk; }

        public string Save() { return IsNone ? "" : Mods + "." + Vk; }

        public static Combo Load(string s)
        {
            string[] p = (s ?? "").Split('.');
            int m, k;
            if (p.Length != 2 || !int.TryParse(p[0], out m) || !int.TryParse(p[1], out k)) return new Combo();
            var c = new Combo(m, k);
            return m < 0 || m > 7 || k < 1 || k > 254 || c.Problem() != null ? new Combo() : c;
        }

        /// What was pressed in one of our own windows.
        public static Combo From(ref System.Windows.Forms.Message m, System.Windows.Forms.Keys k)
        {
            bool extended = ((long)m.LParam & 0x1000000) != 0;
            int mods = ((k & System.Windows.Forms.Keys.Control) != 0 ? Ctrl : 0) | ((k & System.Windows.Forms.Keys.Shift) != 0 ? Shift : 0) | ((k & System.Windows.Forms.Keys.Alt) != 0 ? Alt : 0);
            return new Combo(mods, Pad((int)(k & System.Windows.Forms.Keys.KeyCode), extended));
        }

        /// Why it can't be used; null if it can.
        public string Problem()
        {
            if (Vk == 0 || Trigger.ModifierOf(Vk) != 0) return "Press a key together with Ctrl, Shift or Alt.";
            if ((Mods & Win) != 0) return "The Windows key can't be used.";
            if (Vk == 0x1B) return "Esc can't be used.";
            if (Vk == 0x09) return "Tab has its own row, at the top.";
            bool function = Vk >= 0x70 && Vk <= 0x87, pad = Vk >= 0x60 && Vk <= 0x6F;
            if (Mods == 0 && !function && !pad) return "Hold Ctrl, Shift or Alt as well, or it plays while you type.";
            if (Mods == Alt && Vk == 0x73) return "Alt+F4 closes windows.";
            if (Mods == Ctrl && (Vk == 'C' || Vk == 'V' || Vk == 'X' || Vk == 'Z' || Vk == 'A')) return Name + " is for copy and paste. Pick another.";
            if ((Mods & (Ctrl | Alt)) == (Ctrl | Alt) && Vk == 0x2E) return "Windows needs Ctrl+Alt+Del itself.";
            return null;
        }

        /// Shift with a letter, digit or sign: allowed, but it is also ordinary typing.
        public bool IsTyping { get { return Mods == Shift && (Vk == 0x20 || (Vk >= 0x30 && Vk <= 0x5A) || Vk >= 0xBA); } }

        public string Name
        {
            get
            {
                if (IsNone) return "";
                return ((Mods & Ctrl) != 0 ? "Ctrl+" : "") + ((Mods & Shift) != 0 ? "Shift+" : "") + ((Mods & Alt) != 0 ? "Alt+" : "") + KeyName(Vk);
            }
        }

        [DllImport("user32.dll")]
        static extern uint MapVirtualKeyW(uint code, uint type);

        static string KeyName(int vk)
        {
            if (vk >= 0x30 && vk <= 0x39 || vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            if (vk >= 0x60 && vk <= 0x69) return "Num " + (vk - 0x60);
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            switch (vk)
            {
                case 0x08: return "Bksp";
                case 0x09: return "Tab";
                case 0x0D: return "Enter";
                case 0x13: return "Pause";
                case 0x14: return "Caps";
                case 0x20: return "Space";
                case 0x21: return "PgUp";
                case 0x22: return "PgDn";
                case 0x23: return "End";
                case 0x24: return "Home";
                case 0x25: return "Left";
                case 0x26: return "Up";
                case 0x27: return "Right";
                case 0x28: return "Down";
                case 0x2C: return "Print";
                case 0x2D: return "Ins";
                case 0x2E: return "Del";
                case 0x6A: return "Num *";
                case 0x6B: return "Num +";
                case 0x6D: return "Num -";
                case 0x6E: return "Num .";
                case 0x6F: return "Num /";
                case 0x90: return "NumLock";
                case 0x91: return "Scroll";
            }
            uint c = MapVirtualKeyW((uint)vk, 2) & 0x7FFF; // the character on this keyboard
            return c > 32 ? char.ToUpperInvariant((char)c).ToString() : "Key " + vk;
        }

        /// The number pad sends other keys while Shift is held or NumLock is off: the same key either way.
        public static int Pad(int vk, bool extended)
        {
            if (extended) return vk;
            switch (vk)
            {
                case 0x2D: return 0x60; // Ins
                case 0x23: return 0x61; // End
                case 0x28: return 0x62; // Down
                case 0x22: return 0x63; // PgDn
                case 0x25: return 0x64; // Left
                case 0x0C: return 0x65; // Clear
                case 0x27: return 0x66; // Right
                case 0x24: return 0x67; // Home
                case 0x26: return 0x68; // Up
                case 0x21: return 0x69; // PgUp
                case 0x2E: return 0x6E; // Del
                default: return vk;
            }
        }
    }

    /// Decides when a key press counts. Keys that aren't on the list are dropped at once.
    public class Trigger
    {
        readonly Dictionary<int, DateTime> down = new Dictionary<int, DateTime>();
        readonly Dictionary<int, DateTime> held = new Dictionary<int, DateTime>();
        readonly Dictionary<Combo, DateTime> last = new Dictionary<Combo, DateTime>();
        HashSet<Combo> watched = new HashSet<Combo>(new[] { Combo.Tab });
        DateTime lastAny = DateTime.MinValue;
        public double Cooldown = 0.8, Between = 0.45; // the same one again; another one (friends' PCs skip faster ones)

        public static int ModifierOf(int vk)
        {
            switch (vk)
            {
                case 0x10: case 0xA0: case 0xA1: return Combo.Shift;
                case 0x11: case 0xA2: case 0xA3: return Combo.Ctrl;
                case 0x12: case 0xA4: case 0xA5: return Combo.Alt;
                case 0x5B: case 0x5C: return Combo.Win;
                default: return 0;
            }
        }

        public void Watch(IEnumerable<Combo> combos) { watched = new HashSet<Combo>(combos.Where(c => !c.IsNone)); }

        /// The combination that was just pressed, or none. `mods`: what is held right now, see RawKeys.Held.
        public Combo Press(int vk, bool up, int mods, DateTime now)
        {
            if (ModifierOf(vk) != 0)
            {
                if (up) held.Remove(vk); else held[vk] = now;
                return new Combo();
            }
            if (!watched.Any(c => c.Vk == vk)) return new Combo();
            if (up) { down.Remove(vk); return new Combo(); }
            // held down: Windows repeats it. (A "let go" can be missed, e.g. on the lock screen: forgotten after 3 s.)
            DateTime since;
            bool repeat = down.TryGetValue(vk, out since) && (now - since).TotalSeconds < 3;
            down[vk] = now;
            if (repeat) return new Combo();
            // Presses arrive in order, so this is right even if we are late and Alt was let go since.
            // (After 3 s a missed "let go" is forgotten.)
            foreach (var h in held) if ((now - h.Value).TotalSeconds < 3) mods |= ModifierOf(h.Key);
            var c2 = new Combo(mods, vk);
            DateTime t;
            if (!watched.Contains(c2) || (now - lastAny).TotalSeconds < Between || (last.TryGetValue(c2, out t) && (now - t).TotalSeconds < Cooldown)) return new Combo();
            last[c2] = lastAny = now;
            return c2;
        }
    }

    /// Keyboard through Raw Input: sees the keys while a game has the focus, without taking them from the game.
    public static class RawKeys
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RAWINPUTDEVICE { public ushort UsagePage; public ushort Usage; public uint Flags; public IntPtr Target; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
        [DllImport("user32.dll")]
        static extern uint GetRawInputData(IntPtr h, uint command, byte[] data, ref uint size, uint headerSize);
        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr h, out uint process);

        /// Is one of our own windows in front, also a "choose a file" one?
        public static bool OursInFront()
        {
            uint id;
            GetWindowThreadProcessId(GetForegroundWindow(), out id);
            return id == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        public static readonly int Header = IntPtr.Size == 8 ? 24 : 16;

        public static bool Register(IntPtr hwnd)
        {
            var d = new[] { new RAWINPUTDEVICE { UsagePage = 1, Usage = 6, Flags = 0x00000100 /* even in the background */, Target = hwnd } };
            return RegisterRawInputDevices(d, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
        }

        public static bool Read(IntPtr lParam, out int vk, out bool up)
        {
            vk = 0; up = false;
            uint size = 0, hs = (uint)Header;
            GetRawInputData(lParam, 0x10000003, null, ref size, hs);
            if (size == 0 || size > 4096) return false;
            var buf = new byte[size];
            if (GetRawInputData(lParam, 0x10000003, buf, ref size, hs) != size) return false;
            return Parse(buf, out vk, out up);
        }

        public static bool Parse(byte[] buf, out int vk, out bool up)
        {
            vk = 0; up = false;
            if (buf.Length < Header + 16 || BitConverter.ToUInt32(buf, 0) != 1) return false; // 1 = keyboard
            ushort flags = BitConverter.ToUInt16(buf, Header + 2);
            vk = BitConverter.ToUInt16(buf, Header + 6);
            up = (flags & 1) != 0;
            bool extended = (flags & 2) != 0;
            if (vk == 0xFF || (vk == 0x10 && extended)) return false; // not real: keyboards send these around the number pad
            vk = Combo.Pad(vk, extended);
            return true;
        }

        /// Ctrl, Shift, Alt and the Windows key, as they are at this moment.
        public static int Held()
        {
            int m = 0;
            foreach (int k in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C })
                if ((GetAsyncKeyState(k) & 0x8000) != 0) m |= Trigger.ModifierOf(k);
            return m;
        }
    }
}

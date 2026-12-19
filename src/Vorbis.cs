// Decodes Ogg Vorbis (most .ogg files that aren't voice messages), which Windows can't.
// After the "Vorbis I specification" by the Xiph.Org Foundation; the names are the ones used there.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PartySoundboard
{
    public class Vorbis
    {
        class EndOfPacket : Exception { }

        /// Reads bits, the lowest first.
        class Bits
        {
            readonly byte[] b;
            int at;
            public Bits(byte[] b) { this.b = b; }

            public int Read(int n)
            {
                int v = 0;
                if (at + n > b.Length * 8) { at = b.Length * 8; throw new EndOfPacket(); }
                for (int i = 0; i < n; i++, at++) v |= ((b[at >> 3] >> (at & 7)) & 1) << i;
                return v;
            }

            public bool Bit() { return Read(1) != 0; }
        }

        static InvalidDataException Bad() { return new InvalidDataException("That ogg file is damaged."); }
        static int ILog(int x) { int n = 0; while (x > 0) { n++; x >>= 1; } return n; }

        class Codebook
        {
            public int Dimensions, Entries;
            int[] left, right; // the tree: >= 0 another node, < 0 the entry ~x
            int only = -1;     // a book with a single entry
            float[] values;

            public Codebook(Bits r)
            {
                if (r.Read(24) != 0x564342) throw Bad();
                Dimensions = r.Read(16);
                Entries = r.Read(24);
                if (Dimensions == 0 || Entries > 200000) throw Bad();
                var len = new byte[Entries];
                if (!r.Bit())
                {
                    bool sparse = r.Bit();
                    for (int i = 0; i < Entries; i++) if (!sparse || r.Bit()) len[i] = (byte)(r.Read(5) + 1);
                }
                else
                {
                    int n = r.Read(5) + 1;
                    for (int i = 0; i < Entries; n++)
                    {
                        int count = r.Read(ILog(Entries - i));
                        if (i + count > Entries || n > 32) throw Bad();
                        for (int k = 0; k < count; k++) len[i++] = (byte)n;
                    }
                }
                Tree(len);
                int type = r.Read(4);
                if (type > 2) throw Bad();
                if (type == 0) return;
                double min = Float32(r.Read(16) | r.Read(16) << 16), delta = Float32(r.Read(16) | r.Read(16) << 16);
                int bits = r.Read(4) + 1;
                bool sequence = r.Bit();
                int lookups = type == 1 ? Lookup1(Entries, Dimensions) : Entries * Dimensions;
                if ((long)Entries * Dimensions > 4000000) throw Bad();
                var m = new int[lookups];
                for (int i = 0; i < lookups; i++) m[i] = r.Read(bits);
                values = new float[Entries * Dimensions];
                for (int e = 0; e < Entries; e++)
                {
                    double last = 0;
                    long div = 1;
                    for (int d = 0; d < Dimensions; d++)
                    {
                        double v = m[type == 1 ? (int)(e / div % lookups) : e * Dimensions + d] * delta + min + last;
                        if (sequence) last = v;
                        values[e * Dimensions + d] = (float)v;
                        if (div <= Entries) div *= lookups;
                    }
                }
            }

            static double Float32(int x)
            {
                double m = x & 0x1FFFFF;
                if (x < 0) m = -m;
                return m * Math.Pow(2, ((x & 0x7FE00000) >> 21) - 788);
            }

            static int Lookup1(int entries, int dim)
            {
                int n = 0;
                while (true)
                {
                    double p = 1;
                    for (int i = 0; i < dim && p <= entries; i++) p *= n + 1;
                    if (p > entries) return n;
                    n++;
                }
            }

            /// Every entry gets the lowest free code of its length.
            void Tree(byte[] len)
            {
                int used = len.Count(x => x > 0);
                if (used == 1) { only = Array.FindIndex(len, x => x > 0); return; }
                var l = new List<int> { 0 };
                var r = new List<int> { 0 }; // 0: nothing there yet (the root is never below another node)
                var full = new List<bool> { false };
                for (int e = 0; e < len.Length; e++)
                    if (len[e] > 0 && !Place(0, len[e], e, l, r, full)) throw Bad();
                left = l.ToArray();
                right = r.ToArray();
            }

            static bool Place(int node, int depth, int e, List<int> l, List<int> r, List<bool> full)
            {
                if (full[node]) return false;
                for (int side = 0; side < 2; side++)
                {
                    var s = side == 0 ? l : r;
                    if (depth == 1)
                    {
                        if (s[node] != 0) continue;
                        s[node] = ~e;
                    }
                    else
                    {
                        if (s[node] < 0) continue;
                        if (s[node] == 0) { l.Add(0); r.Add(0); full.Add(false); s[node] = l.Count - 1; }
                        if (!Place(s[node], depth - 1, e, l, r, full)) continue;
                    }
                    full[node] = Full(l[node], full) && Full(r[node], full);
                    return true;
                }
                return false;
            }

            static bool Full(int x, List<bool> full) { return x < 0 || (x > 0 && full[x]); }

            public int Scalar(Bits b)
            {
                if (only >= 0) { b.Read(1); return only; }
                if (left == null) throw Bad();
                int n = 0;
                do
                {
                    n = b.Bit() ? right[n] : left[n];
                    if (n == 0) throw Bad();
                } while (n > 0);
                return ~n;
            }

            public bool HasValues { get { return values != null; } }
            public float Value(int entry, int d) { return values[entry * Dimensions + d]; }
        }

        class Floor
        {
            int type0Rate, type0Bark, type0Order, type0Bits, type0Offset;
            int[] type0Books;
            bool zero;
            int[] classOf, dims, subs, master, x, sorted, lowNb, highNb;
            int[][] subBook;
            int mult;

            public Floor(Bits r, int books)
            {
                int type = r.Read(16);
                if (type > 1) throw Bad();
                if (type == 0)
                {
                    zero = true;
                    type0Order = r.Read(8); type0Rate = r.Read(16); type0Bark = r.Read(16); type0Bits = r.Read(6); type0Offset = r.Read(8);
                    type0Books = new int[r.Read(4) + 1];
                    for (int i = 0; i < type0Books.Length; i++) if ((type0Books[i] = r.Read(8)) >= books) throw Bad();
                    if (type0Order == 0 || type0Rate == 0 || type0Bark == 0) throw Bad();
                    return;
                }
                classOf = new int[r.Read(5)];
                for (int i = 0; i < classOf.Length; i++) classOf[i] = r.Read(4);
                int n = classOf.Length == 0 ? 0 : classOf.Max() + 1;
                dims = new int[n]; subs = new int[n]; master = new int[n]; subBook = new int[n][];
                for (int c = 0; c < n; c++)
                {
                    dims[c] = r.Read(3) + 1;
                    subs[c] = r.Read(2);
                    if (subs[c] > 0 && (master[c] = r.Read(8)) >= books) throw Bad();
                    subBook[c] = new int[1 << subs[c]];
                    for (int k = 0; k < subBook[c].Length; k++) if ((subBook[c][k] = r.Read(8) - 1) >= books) throw Bad();
                }
                mult = r.Read(2) + 1;
                int bits = r.Read(4);
                var xs = new List<int> { 0, 1 << bits };
                foreach (int c in classOf) for (int k = 0; k < dims[c]; k++) xs.Add(r.Read(bits));
                x = xs.ToArray();
                if (x.Length > 65 || x.Distinct().Count() != x.Length) throw Bad();
                sorted = Enumerable.Range(0, x.Length).OrderBy(i => x[i]).ToArray();
                lowNb = new int[x.Length];
                highNb = new int[x.Length];
                for (int i = 2; i < x.Length; i++)
                {
                    int lo = 0, hi = 1;
                    for (int j = 0; j < i; j++)
                    {
                        if (x[j] < x[i] && x[j] > x[lo]) lo = j;
                        if (x[j] > x[i] && x[j] < x[hi]) hi = j;
                    }
                    lowNb[i] = lo;
                    highNb[i] = hi;
                }
            }

            static int Line(int x0, int y0, int x1, int y1, int at)
            {
                int dy = y1 - y0, off = Math.Abs(dy) * (at - x0) / (x1 - x0);
                return dy < 0 ? y0 - off : y0 + off;
            }

            /// The curve for n frequencies, or null if this channel is silent here.
            public float[] Read(Bits r, Codebook[] books, int n)
            {
                try { return zero ? Read0(r, books, n) : Read1(r, books, n); }
                catch (EndOfPacket) { return null; }
            }

            float[] Read1(Bits r, Codebook[] books, int n)
            {
                if (!r.Bit()) return null;
                int range = new[] { 256, 128, 86, 64 }[mult - 1], bits = ILog(range - 1);
                var y = new int[x.Length];
                y[0] = r.Read(bits);
                y[1] = r.Read(bits);
                int at = 2;
                foreach (int c in classOf)
                {
                    int val = subs[c] > 0 ? books[master[c]].Scalar(r) : 0;
                    for (int k = 0; k < dims[c]; k++)
                    {
                        int book = subBook[c][val & ((1 << subs[c]) - 1)];
                        val >>= subs[c];
                        y[at++] = book >= 0 ? books[book].Scalar(r) : 0;
                    }
                }
                var used = new bool[x.Length];
                used[0] = used[1] = true;
                for (int i = 2; i < x.Length; i++)
                {
                    int lo = lowNb[i], hi = highNb[i], guess = Line(x[lo], y[lo], x[hi], y[hi], x[i]), val = y[i], high = range - guess, low = guess, room = 2 * Math.Min(high, low);
                    if (val == 0) { y[i] = guess; continue; }
                    used[lo] = used[hi] = used[i] = true;
                    if (val >= room) y[i] = high > low ? val - low + guess : guess - val + high - 1;
                    else y[i] = (val & 1) != 0 ? guess - (val + 1) / 2 : guess + val / 2;
                    y[i] = Math.Max(0, Math.Min(range - 1, y[i]));
                }
                var o = new float[n];
                int lx = 0, ly = y[0] * mult;
                foreach (int i in sorted.Skip(1))
                {
                    if (!used[i]) continue;
                    int hx = x[i], hy = y[i] * mult;
                    // the spec's line, drawn in whole steps
                    int dy = hy - ly, adx = hx - lx, whole = dy / adx, rest = Math.Abs(dy) - Math.Abs(whole * adx), err = 0, v = ly, sign = dy < 0 ? -1 : 1;
                    for (int k = lx; k < hx && k < n; k++)
                    {
                        o[k] = Decibel[Math.Max(0, Math.Min(255, v))];
                        err += rest;
                        v += whole;
                        if (err >= adx) { err -= adx; v += sign; }
                    }
                    lx = hx;
                    ly = hy;
                }
                for (int k = lx; k < n; k++) o[k] = Decibel[Math.Max(0, Math.Min(255, ly))];
                return o;
            }

            float[] Read0(Bits r, Codebook[] books, int n)
            {
                int amp = r.Read(type0Bits);
                if (amp == 0) return null;
                int b = r.Read(ILog(type0Books.Length));
                if (b >= type0Books.Length) throw Bad();
                var book = books[type0Books[b]];
                if (!book.HasValues) throw Bad();
                var c = new List<double>();
                double last = 0;
                while (c.Count < type0Order)
                {
                    int e = book.Scalar(r);
                    for (int d = 0; d < book.Dimensions; d++) c.Add(book.Value(e, d) + last);
                    last = c[c.Count - 1];
                }
                var o = new float[n];
                Func<double, double> bark = f => 13.1 * Math.Atan(.00074 * f) + 2.24 * Math.Atan(.0000000185 * f * f) + .0001 * f;
                double top = bark(type0Rate / 2.0);
                int before = -1;
                for (int i = 0; i < n; i++)
                {
                    int map = Math.Min(type0Bark - 1, (int)Math.Floor(bark(type0Rate * (double)i / (2 * n)) * type0Bark / top));
                    if (map == before) { o[i] = o[i - 1]; continue; }
                    before = map;
                    double w = 2 * Math.Cos(Math.PI * map / type0Bark), p = 1, q = 1;
                    for (int j = 0; j < type0Order; j++) { double f = 2 * Math.Cos(c[j]) - w; if ((j & 1) != 0) p *= f; else q *= f; }
                    if ((type0Order & 1) != 0) { p = p * p * (4 - w * w) / 4; q = q * q / 4; }
                    else { p = p * p * (2 - w) / 4; q = q * q * (2 + w) / 4; }
                    o[i] = (float)Math.Exp(.11512925 * ((double)amp * type0Offset / (((1L << type0Bits) - 1) * Math.Sqrt(p + q)) - type0Offset));
                }
                return o;
            }
        }

        static readonly float[] Decibel = MakeDecibel();
        /// The spec's table: 256 steps from -140 dB (in effect) to 0 dB.
        static float[] MakeDecibel()
        {
            var t = new float[256];
            for (int i = 0; i < 256; i++) t[i] = (float)(1.0649863e-07 * Math.Exp(i * Math.Log(1 / 1.0649863e-07) / 255));
            return t;
        }

        class Residue
        {
            readonly int type, begin, end, size, classes, classBook;
            readonly int[][] books;

            public Residue(Bits r, int count)
            {
                type = r.Read(16);
                if (type > 2) throw Bad();
                begin = r.Read(24); end = r.Read(24); size = r.Read(24) + 1; classes = r.Read(6) + 1; classBook = r.Read(8);
                if (classBook >= count) throw Bad();
                var cascade = new int[classes];
                for (int i = 0; i < classes; i++) { int low = r.Read(3); cascade[i] = low | (r.Bit() ? r.Read(5) << 3 : 0); }
                books = new int[classes][];
                for (int i = 0; i < classes; i++)
                {
                    books[i] = new int[8];
                    for (int k = 0; k < 8; k++) if ((books[i][k] = (cascade[i] >> k & 1) != 0 ? r.Read(8) : -1) >= count) throw Bad();
                }
            }

            public void Read(Bits r, Codebook[] all, float[][] v, bool[] skip, int n)
            {
                if (skip.All(x => x)) return;
                if (type != 2) { Part(r, all, v, skip, n); return; }
                // all channels woven into one
                int c = v.Length;
                var one = new float[n * c];
                Part(r, all, new[] { one }, new bool[1], n * c);
                for (int k = 0; k < c; k++) for (int i = 0; i < n; i++) v[k][i] = one[i * c + k];
            }

            void Part(Bits r, Codebook[] all, float[][] v, bool[] skip, int n)
            {
                int from = Math.Min(begin, n), parts = (Math.Min(end, n) - from) / size;
                if (parts <= 0) return;
                var cb = all[classBook];
                var cls = new int[v.Length, parts + cb.Dimensions];
                try
                {
                    for (int pass = 0; pass < 8; pass++)
                        for (int p = 0; p < parts;)
                        {
                            if (pass == 0)
                                for (int c = 0; c < v.Length; c++)
                                {
                                    if (skip[c]) continue;
                                    int x = cb.Scalar(r);
                                    for (int i = cb.Dimensions - 1; i >= 0; i--) { cls[c, p + i] = x % classes; x /= classes; }
                                }
                            for (int i = 0; i < cb.Dimensions && p < parts; i++, p++)
                                for (int c = 0; c < v.Length; c++)
                                {
                                    if (skip[c]) continue;
                                    int b = books[cls[c, p]][pass];
                                    if (b >= 0) One(r, all[b], v[c], from + p * size);
                                }
                        }
                }
                catch (EndOfPacket) { } // allowed: the rest is zero
            }

            void One(Bits r, Codebook b, float[] v, int at)
            {
                if (!b.HasValues) throw Bad();
                if (type == 0)
                {
                    int step = size / b.Dimensions;
                    for (int i = 0; i < step; i++) { int e = b.Scalar(r); for (int d = 0; d < b.Dimensions; d++) v[at + i + d * step] += b.Value(e, d); }
                }
                else
                    for (int i = 0; i < size;) { int e = b.Scalar(r); for (int d = 0; d < b.Dimensions && i < size; d++) v[at + i++] += b.Value(e, d); }
            }
        }

        class Mapping
        {
            public int[] Mux, Floors, Residues, Magnitude, Angle;

            public Mapping(Bits r, int channels, int floors, int residues)
            {
                if (r.Read(16) != 0) throw Bad();
                int subs = r.Bit() ? r.Read(4) + 1 : 1, steps = r.Bit() ? r.Read(8) + 1 : 0, bits = ILog(channels - 1);
                Magnitude = new int[steps];
                Angle = new int[steps];
                for (int i = 0; i < steps; i++)
                {
                    Magnitude[i] = r.Read(bits);
                    Angle[i] = r.Read(bits);
                    if (Magnitude[i] == Angle[i] || Magnitude[i] >= channels || Angle[i] >= channels) throw Bad();
                }
                if (r.Read(2) != 0) throw Bad();
                Mux = new int[channels];
                if (subs > 1) for (int i = 0; i < channels; i++) if ((Mux[i] = r.Read(4)) >= subs) throw Bad();
                Floors = new int[subs];
                Residues = new int[subs];
                for (int i = 0; i < subs; i++)
                {
                    r.Read(8);
                    if ((Floors[i] = r.Read(8)) >= floors || (Residues[i] = r.Read(8)) >= residues) throw Bad();
                }
            }
        }

        /// From n/2 frequencies to n samples, through an FFT of n/4 points.
        public class Mdct
        {
            readonly int n;
            readonly double[] cos, sin, wc, ws;

            public Mdct(int n)
            {
                this.n = n;
                int q = n / 4;
                cos = new double[q]; sin = new double[q]; wc = new double[q / 2 + 1]; ws = new double[q / 2 + 1];
                for (int k = 0; k < q; k++) { double a = 2 * Math.PI * (k + 0.125) / n; cos[k] = Math.Cos(a); sin[k] = Math.Sin(a); }
                for (int k = 0; k <= q / 2; k++) { wc[k] = Math.Cos(2 * Math.PI * k / q); ws[k] = -Math.Sin(2 * Math.PI * k / q); }
            }

            public float[] Inverse(float[] f)
            {
                int h = n / 2, q = n / 4;
                double[] re = new double[q], im = new double[q];
                for (int k = 0; k < q; k++)
                {
                    double a = f[2 * k], b = f[h - 1 - 2 * k];
                    re[k] = a * cos[k] + b * sin[k];
                    im[k] = b * cos[k] - a * sin[k];
                }
                Fft(re, im);
                // y = the middle half of the result, the outer quarters mirror it
                var y = new double[h];
                for (int k = 0; k < q; k++)
                {
                    y[2 * k] = re[k] * cos[k] + im[k] * sin[k];
                    y[h - 1 - 2 * k] = re[k] * sin[k] - im[k] * cos[k];
                }
                var o = new float[n];
                for (int i = 0; i < q; i++)
                {
                    o[i] = (float)y[q + i];
                    o[q + i] = (float)-y[h - 1 - i];
                    o[h + i] = (float)-y[q - 1 - i];
                    o[h + q + i] = (float)-y[i];
                }
                return o;
            }

            void Fft(double[] re, double[] im)
            {
                int m = re.Length;
                for (int i = 1, j = 0; i < m; i++)
                {
                    int bit = m >> 1;
                    for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                    j ^= bit;
                    if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
                }
                for (int len = 2; len <= m; len <<= 1)
                    for (int i = 0, step = m / len; i < m; i += len)
                        for (int k = 0; k < len / 2; k++)
                        {
                            int a = i + k, b = a + len / 2;
                            double c = wc[k * step], s = ws[k * step], x = re[b] * c - im[b] * s, y = re[b] * s + im[b] * c;
                            re[b] = re[a] - x; im[b] = im[a] - y;
                            re[a] += x; im[a] += y;
                        }
            }
        }

        readonly int channels, rate, small, large;
        readonly Codebook[] books;
        readonly Floor[] floors;
        readonly Residue[] residues;
        readonly Mapping[] maps;
        readonly bool[] modeLarge;
        readonly int[] modeMap;
        readonly Mdct mdctSmall, mdctLarge;
        float[][] tail; // the second half of the block before, with its window
        int tailSize;

        Vorbis(Ogg o)
        {
            var r = new Bits(o.Packets[0]);
            r.Read(24); r.Read(32 - 8); r.Read(8); // "\x01vorbis"
            if (r.Read(16) != 0 || r.Read(16) != 0) throw Bad();
            channels = r.Read(8);
            rate = r.Read(31); r.Read(1);
            for (int i = 0; i < 6; i++) r.Read(16);
            small = 1 << r.Read(4);
            large = 1 << r.Read(4);
            if (channels < 1 || channels > 8 || rate < 1000 || rate > 400000 || small < 64 || large > 8192 || small > large) throw Bad();

            r = new Bits(o.Packets[2]);
            if (r.Read(8) != 5) throw Bad();
            for (int i = 0; i < 3; i++) r.Read(16);
            books = new Codebook[r.Read(8) + 1];
            for (int i = 0; i < books.Length; i++) books[i] = new Codebook(r);
            for (int i = r.Read(6); i >= 0; i--) if (r.Read(16) != 0) throw Bad();
            floors = new Floor[r.Read(6) + 1];
            for (int i = 0; i < floors.Length; i++) floors[i] = new Floor(r, books.Length);
            residues = new Residue[r.Read(6) + 1];
            for (int i = 0; i < residues.Length; i++) residues[i] = new Residue(r, books.Length);
            maps = new Mapping[r.Read(6) + 1];
            for (int i = 0; i < maps.Length; i++) maps[i] = new Mapping(r, channels, floors.Length, residues.Length);
            int modes = r.Read(6) + 1;
            modeLarge = new bool[modes];
            modeMap = new int[modes];
            for (int i = 0; i < modes; i++)
            {
                modeLarge[i] = r.Bit();
                if (r.Read(16) != 0 || r.Read(16) != 0 || (modeMap[i] = r.Read(8)) >= maps.Length) throw Bad();
            }
            mdctSmall = new Mdct(small);
            mdctLarge = new Mdct(large);
        }

        static double Slope(int i, int n) { double s = Math.Sin(Math.PI / 2 * (i + 0.5) / n); return Math.Sin(Math.PI / 2 * s * s); }

        /// The samples one packet finishes, woven together; null if it only starts something.
        float[] Packet(byte[] p)
        {
            var r = new Bits(p);
            if (r.Bit()) return null;
            int mode = r.Read(ILog(modeLarge.Length - 1));
            if (mode >= modeLarge.Length) return null;
            bool big = modeLarge[mode], before = true, after = true;
            if (big) { before = r.Bit(); after = r.Bit(); }
            int n = big ? large : small, h = n / 2;
            var map = maps[modeMap[mode]];

            var curve = new float[channels][];
            var silent = new bool[channels];
            for (int c = 0; c < channels; c++) silent[c] = (curve[c] = floors[map.Floors[map.Mux[c]]].Read(r, books, h)) == null;
            for (int i = 0; i < map.Magnitude.Length; i++)
                if (!silent[map.Magnitude[i]] || !silent[map.Angle[i]]) silent[map.Magnitude[i]] = silent[map.Angle[i]] = false;

            var v = new float[channels][];
            for (int c = 0; c < channels; c++) v[c] = new float[h];
            for (int s = 0; s < map.Floors.Length; s++)
            {
                var mine = Enumerable.Range(0, channels).Where(c => map.Mux[c] == s).ToArray();
                if (mine.Length > 0) residues[map.Residues[s]].Read(r, books, mine.Select(c => v[c]).ToArray(), mine.Select(c => silent[c]).ToArray(), h);
            }
            for (int i = map.Magnitude.Length - 1; i >= 0; i--)
            {
                float[] m = v[map.Magnitude[i]], a = v[map.Angle[i]];
                for (int k = 0; k < h; k++)
                {
                    float x = m[k], y = a[k];
                    if (x > 0) { if (y > 0) a[k] = x - y; else { a[k] = x; m[k] = x + y; } }
                    else if (y > 0) a[k] = x + y;
                    else { a[k] = x; m[k] = x - y; }
                }
            }

            // the slopes fit the neighbours: a long block next to a short one has short slopes
            int ls = (big && !before ? small : n) / 2, rs = (big && !after ? small : n) / 2, lFrom = n / 4 - ls / 2, rFrom = n * 3 / 4 - rs / 2;
            var next = new float[channels][];
            float[] done = null;
            if (tail != null) done = new float[(tailSize / 4 + n / 4) * channels];
            for (int c = 0; c < channels; c++)
            {
                if (curve[c] == null) Array.Clear(v[c], 0, h);
                else for (int k = 0; k < h; k++) v[c][k] *= curve[c][k];
                var t = (big ? mdctLarge : mdctSmall).Inverse(v[c]);
                for (int i = 0; i < lFrom; i++) t[i] = 0;
                for (int i = 0; i < ls; i++) t[lFrom + i] *= (float)Slope(i, ls);
                for (int i = 0; i < rs; i++) t[rFrom + i] *= (float)Slope(rs - 1 - i, rs);
                for (int i = rFrom + rs; i < n; i++) t[i] = 0;
                if (done != null)
                {
                    // the middle of the block before meets the middle of this one
                    int count = done.Length / channels, shift = tailSize / 4 - n / 4;
                    for (int i = 0; i < count; i++)
                    {
                        float x = i < tail[c].Length ? tail[c][i] : 0;
                        int k = i - shift;
                        if (k >= 0 && k < h) x += t[k];
                        done[i * channels + c] = x;
                    }
                }
                next[c] = t.Skip(h).ToArray();
            }
            tail = next;
            tailSize = n;
            return done;
        }

        public static Pcm Decode(Ogg o)
        {
            Vorbis d;
            try { d = new Vorbis(o); }
            catch (EndOfPacket) { throw Bad(); }
            if (o.LastGranule > 0) Converter.NotTooLong(o.LastGranule / (double)d.rate);
            var all = new List<short>();
            foreach (var p in o.Packets.Skip(3))
            {
                float[] x = null;
                try { if (p.Length > 0) x = d.Packet(p); }
                catch (EndOfPacket) { }
                if (x == null) continue;
                foreach (float f in x) all.Add(Converter.Short(f * 32767.0));
                Converter.NotTooLong(all.Count / (double)(d.rate * d.channels));
            }
            long end = o.LastGranule * d.channels;
            if (end > 0 && end < all.Count) all.RemoveRange((int)end, all.Count - (int)end);
            return Converter.Simple(new Pcm { Rate = d.rate, Channels = d.channels, Samples = all.ToArray() });
        }
    }
}

using System;
using System.IO;
using System.IO.Compression;

namespace VRoidFallGuys.Core
{
    /// <summary>
    /// The alpha channel of a PNG, decoded without Unity so it can run off the main thread.
    /// Anything without usable alpha (JPEG, RGB PNG, exotic bit depths) comes back as null, meaning opaque.
    /// </summary>
    internal sealed class AlphaMap
    {
        public int Width, Height;
        byte[] _a;
        // min/max pyramid: level n covers (8 << n) pixel blocks
        byte[][] _min, _max;
        int[] _lw;

        const int Block = 8;

        public static AlphaMap FromImage(byte[] file)
        {
            try { return Decode(file); }
            catch (Exception e) when (e is InvalidDataException || e is IndexOutOfRangeException || e is ArgumentException || e is EndOfStreamException) { return null; }
        }

        static AlphaMap Decode(byte[] f)
        {
            if (f.Length < 33 || f[0] != 0x89 || f[1] != (byte)'P') return null;
            int w = Be(f, 16), h = Be(f, 20), depth = f[24], colour = f[25], interlace = f[28];
            if (depth != 8 || interlace != 0 || w <= 0 || h <= 0 || (long)w * h > 16384L * 16384L) return null;
            int channels = colour switch { 6 => 4, 4 => 2, 3 => 1, _ => 0 };
            if (channels == 0) return null;

            byte[] palette = null;
            using var packed = new MemoryStream();
            for (int at = 8; at + 12 <= f.Length;)
            {
                int length = Be(f, at);
                if (length < 0 || at + 12 + (long)length > f.Length) return null;
                if (Is(f, at + 4, "IDAT")) packed.Write(f, at + 8, length);
                else if (Is(f, at + 4, "tRNS")) { palette = new byte[length]; Array.Copy(f, at + 8, palette, 0, length); }
                else if (Is(f, at + 4, "IEND")) break;
                at += 12 + length;
            }
            if (colour == 3 && palette == null) return null;

            packed.Position = 2; // zlib header
            using var inflate = new DeflateStream(packed, CompressionMode.Decompress);
            int stride = w * channels;
            var prev = new byte[stride];
            var row = new byte[stride];
            var alpha = new byte[w * h];
            bool any = false;
            for (int y = 0; y < h; y++)
            {
                int filter = inflate.ReadByte();
                int got = 0;
                while (got < stride)
                {
                    int n = inflate.Read(row, got, stride - got);
                    if (n <= 0) throw new EndOfStreamException();
                    got += n;
                }
                for (int i = 0; i < stride; i++)
                {
                    int left = i >= channels ? row[i - channels] : 0, up = prev[i], ul = i >= channels ? prev[i - channels] : 0;
                    int add = filter switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) >> 1, 4 => Paeth(left, up, ul), _ => throw new InvalidDataException() };
                    row[i] = (byte)(row[i] + add);
                }
                for (int x = 0; x < w; x++)
                {
                    byte a = colour == 3 ? (row[x] < palette.Length ? palette[row[x]] : (byte)255) : row[x * channels + channels - 1];
                    alpha[y * w + x] = a;
                    any |= a != 255;
                }
                (prev, row) = (row, prev);
            }
            if (!any) return null;
            var map = new AlphaMap { Width = w, Height = h, _a = alpha };
            map.BuildPyramid();
            return map;
        }

        static int Paeth(int a, int b, int c)
        {
            int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }

        static int Be(byte[] f, int at) => (f[at] << 24) | (f[at + 1] << 16) | (f[at + 2] << 8) | f[at + 3];

        static bool Is(byte[] f, int at, string tag) => f[at] == tag[0] && f[at + 1] == tag[1] && f[at + 2] == tag[2] && f[at + 3] == tag[3];

        void BuildPyramid()
        {
            int levels = 1;
            while ((Block << (levels - 1)) < Math.Max(Width, Height)) levels++;
            _min = new byte[levels][]; _max = new byte[levels][]; _lw = new int[levels];
            for (int l = 0; l < levels; l++)
            {
                int size = Block << l, lw = (Width + size - 1) / size, lh = (Height + size - 1) / size;
                var lo = new byte[lw * lh]; var hi = new byte[lw * lh];
                Array.Fill(lo, (byte)255);
                if (l == 0)
                {
                    for (int y = 0; y < Height; y++)
                        for (int x = 0; x < Width; x++)
                        {
                            int c = (y / Block) * lw + x / Block;
                            byte a = _a[y * Width + x];
                            if (a < lo[c]) lo[c] = a;
                            if (a > hi[c]) hi[c] = a;
                        }
                }
                else
                {
                    int pw = _lw[l - 1], ph = _min[l - 1].Length / pw;
                    for (int y = 0; y < ph; y++)
                        for (int x = 0; x < pw; x++)
                        {
                            int c = (y / 2) * lw + x / 2, p = y * pw + x;
                            if (_min[l - 1][p] < lo[c]) lo[c] = _min[l - 1][p];
                            if (_max[l - 1][p] > hi[c]) hi[c] = _max[l - 1][p];
                        }
                }
                _min[l] = lo; _max[l] = hi; _lw[l] = lw;
            }
        }

        /// <summary>Bilinear alpha in 0..1. v runs downwards (glTF convention), and coordinates wrap.</summary>
        public float Sample(float u, float v)
        {
            float x = (u - MathF.Floor(u)) * Width - 0.5f, y = (v - MathF.Floor(v)) * Height - 0.5f;
            int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
            float fx = x - x0, fy = y - y0;
            float a = At(x0, y0) * (1 - fx) + At(x0 + 1, y0) * fx;
            float b = At(x0, y0 + 1) * (1 - fx) + At(x0 + 1, y0 + 1) * fx;
            return (a * (1 - fy) + b * fy) / 255f;
        }

        byte At(int x, int y) => _a[((y % Height + Height) % Height) * Width + (x % Width + Width) % Width];

        /// <summary>Conservative alpha range (0..1) over a uv box.</summary>
        public void Range(float u0, float v0, float u1, float v1, out float min, out float max)
        {
            float bu = MathF.Floor(u0), bv = MathF.Floor(v0);
            u0 -= bu; u1 -= bu; v0 -= bv; v1 -= bv;
            if (u1 > 1f) { u0 = 0; u1 = 1; }
            if (v1 > 1f) { v0 = 0; v1 = 1; }
            int x0 = Clamp((int)(u0 * Width) - 1, Width), x1 = Clamp((int)(u1 * Width) + 1, Width);
            int y0 = Clamp((int)(v0 * Height) - 1, Height), y1 = Clamp((int)(v1 * Height) + 1, Height);
            int span = Math.Max(x1 - x0, y1 - y0), l = 0;
            while (l < _min.Length - 1 && (Block << l) < span) l++;
            int lo = 255, hi = 0, size = Block << l;
            for (int y = y0 / size; y <= y1 / size; y++)
                for (int x = x0 / size; x <= x1 / size; x++)
                {
                    int c = y * _lw[l] + x;
                    lo = Math.Min(lo, _min[l][c]); hi = Math.Max(hi, _max[l][c]);
                }
            min = lo / 255f; max = hi / 255f;
        }

        static int Clamp(int v, int size) => v < 0 ? 0 : v >= size ? size - 1 : v;
    }
}

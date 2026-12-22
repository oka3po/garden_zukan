using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace GardenZukan
{
    /// <summary>
    /// 小さな QR コード（バイトモード・誤り訂正 L・型番 1〜5、106 バイトまで）。
    /// スマホでアドレスを読み取るためだけなので、ライブラリを足さずに自分で作る
    /// </summary>
    public static class Qr
    {
        static readonly int[] DataCodewords = { 0, 19, 34, 55, 80, 108 };
        static readonly int[] EcCodewords = { 0, 7, 10, 15, 20, 26 };

        /// <summary>QR コードの白黒（true が黒）。長すぎるときは null</summary>
        public static bool[,] Encode(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var ver = 1;
            while (ver <= 5 && DataCodewords[ver] < bytes.Length + 2) ver++;
            if (ver > 5) return null;

            // データ: モード 0100、文字数 8 ビット、データ、終端、パディング
            var bits = new List<bool>();
            void Put(int v, int n) { for (var i = n - 1; i >= 0; i--) bits.Add(((v >> i) & 1) != 0); }
            Put(4, 4);
            Put(bytes.Length, 8);
            foreach (var b in bytes) Put(b, 8);
            var capacity = DataCodewords[ver] * 8;
            Put(0, Math.Min(4, capacity - bits.Count));
            while (bits.Count % 8 != 0) bits.Add(false);
            var data = new List<byte>();
            for (var i = 0; i < bits.Count; i += 8)
            {
                var v = 0;
                for (var j = 0; j < 8; j++) v = (v << 1) | (bits[i + j] ? 1 : 0);
                data.Add((byte)v);
            }
            for (var pad = 0xEC; data.Count < DataCodewords[ver]; pad ^= 0xEC ^ 0x11) data.Add((byte)pad);
            var all = new List<byte>(data);
            all.AddRange(ReedSolomon(data.ToArray(), EcCodewords[ver]));

            var size = 17 + 4 * ver;
            bool[,] best = null;
            var bestPenalty = int.MaxValue;
            for (var mask = 0; mask < 8; mask++)
            {
                var m = Build(size, ver, all.ToArray(), mask);
                var p = Penalty(m, size);
                if (p < bestPenalty) { bestPenalty = p; best = m; }
            }
            return best;
        }

        static bool[,] Build(int size, int ver, byte[] codewords, int mask)
        {
            var mod = new bool[size, size];   // [y, x]
            var fn = new bool[size, size];
            void Set(int x, int y, bool dark) { mod[y, x] = dark; fn[y, x] = true; }

            for (var i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
            foreach (var (cx, cy) in new[] { (3, 3), (size - 4, 3), (3, size - 4) })
                for (var dy = -4; dy <= 4; dy++)
                    for (var dx = -4; dx <= 4; dx++)
                    {
                        int x = cx + dx, y = cy + dy;
                        if (x < 0 || y < 0 || x >= size || y >= size) continue;
                        var d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        Set(x, y, d != 2 && d != 4);
                    }
            if (ver >= 2)
            {
                var c = size - 7;
                for (var dy = -2; dy <= 2; dy++)
                    for (var dx = -2; dx <= 2; dx++)
                        Set(c + dx, c + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }
            DrawFormat(Set, size, mask);   // 場所を確保（あとで同じものを描く）

            // データを右下からジグザグに置く
            var i2 = 0;
            for (var right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (var vert = 0; vert < size; vert++)
                    for (var j = 0; j < 2; j++)
                    {
                        var x = right - j;
                        var upward = ((right + 1) & 2) == 0;
                        var y = upward ? size - 1 - vert : vert;
                        if (fn[y, x]) continue;
                        var dark = i2 < codewords.Length * 8 && ((codewords[i2 >> 3] >> (7 - (i2 & 7))) & 1) != 0;
                        i2++;
                        if (MaskBit(mask, x, y)) dark = !dark;
                        mod[y, x] = dark;
                    }
            }
            return mod;
        }

        static bool MaskBit(int mask, int x, int y)
        {
            switch (mask)
            {
                case 0: return (x + y) % 2 == 0;
                case 1: return y % 2 == 0;
                case 2: return x % 3 == 0;
                case 3: return (x + y) % 3 == 0;
                case 4: return (x / 3 + y / 2) % 2 == 0;
                case 5: return x * y % 2 + x * y % 3 == 0;
                case 6: return (x * y % 2 + x * y % 3) % 2 == 0;
                default: return ((x + y) % 2 + x * y % 3) % 2 == 0;
            }
        }

        static void DrawFormat(Action<int, int, bool> set, int size, int mask)
        {
            var data = (1 << 3) | mask;   // 誤り訂正 L = 01
            var rem = data;
            for (var i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            var bits = ((data << 10) | rem) ^ 0x5412;
            bool B(int i) => ((bits >> i) & 1) != 0;
            for (var i = 0; i <= 5; i++) set(8, i, B(i));
            set(8, 7, B(6));
            set(8, 8, B(7));
            set(7, 8, B(8));
            for (var i = 9; i < 15; i++) set(14 - i, 8, B(i));
            for (var i = 0; i < 8; i++) set(size - 1 - i, 8, B(i));
            for (var i = 8; i < 15; i++) set(8, size - 15 + i, B(i));
            set(8, size - 8, true);
        }

        static byte[] ReedSolomon(byte[] data, int degree)
        {
            // 生成多項式 (x - α^0)(x - α^1)…
            var gen = new byte[degree];
            gen[degree - 1] = 1;
            byte root = 1;
            for (var i = 0; i < degree; i++)
            {
                for (var j = 0; j < degree; j++)
                {
                    gen[j] = Mul(gen[j], root);
                    if (j + 1 < degree) gen[j] ^= gen[j + 1];
                }
                root = Mul(root, 2);
            }
            var res = new byte[degree];
            foreach (var b in data)
            {
                var factor = (byte)(b ^ res[0]);
                Array.Copy(res, 1, res, 0, degree - 1);
                res[degree - 1] = 0;
                for (var i = 0; i < degree; i++) res[i] ^= Mul(gen[i], factor);
            }
            return res;
        }

        static byte Mul(byte x, byte y)
        {
            var z = 0;
            for (var i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }

        static int Penalty(bool[,] m, int size)
        {
            var p = 0;
            // 同じ色が 5 つ以上続く
            for (var y = 0; y < size; y++)
                for (int x = 0, run = 0; x < size; x++)
                {
                    run = x > 0 && m[y, x] == m[y, x - 1] ? run + 1 : 1;
                    if (run == 5) p += 3; else if (run > 5) p++;
                }
            for (var x = 0; x < size; x++)
                for (int y = 0, run = 0; y < size; y++)
                {
                    run = y > 0 && m[y, x] == m[y - 1, x] ? run + 1 : 1;
                    if (run == 5) p += 3; else if (run > 5) p++;
                }
            // 2×2 の同じ色
            for (var y = 0; y < size - 1; y++)
                for (var x = 0; x < size - 1; x++)
                    if (m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) p += 3;
            // 黒の割合
            var dark = 0;
            foreach (var b in m) if (b) dark++;
            p += Math.Abs(dark * 20 - size * size * 10) / (size * size) * 10;
            return p;
        }

        /// <summary>QR コードの画像（まわりに余白 4 マス）</summary>
        public static Bitmap Image(string text, int scale = 8)
        {
            var m = Encode(text);
            if (m == null) return null;
            var n = m.GetLength(0);
            var bmp = new Bitmap((n + 8) * scale, (n + 8) * scale);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                for (var y = 0; y < n; y++)
                    for (var x = 0; x < n; x++)
                        if (m[y, x]) g.FillRectangle(Brushes.Black, (x + 4) * scale, (y + 4) * scale, scale, scale);
            }
            return bmp;
        }
    }
}

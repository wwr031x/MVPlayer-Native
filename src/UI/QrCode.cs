using System;
using System.Collections.Generic;
using System.Text;

namespace MVPlayerNative.UI
{
    /// <summary>
    /// 极简 QR 编码器：byte 模式 + 纠错等级 M，版本 1..10。
    /// 纯手写不引第三方库（这个项目只能用 csc 单文件编译）。
    /// </summary>
    internal static class Qr
    {
        // 版本 1..10，纠错 M：每块 ECC 码字数 / 块数 / 总码字数（ISO/IEC 18004 表 9）
        // 注意版本 5 是 24 不是 26 —— 写错会让 84 字节左右的串（网易云二维码正好落在这里）
        // 整体分块错位，生成的码完全扫不出来。
        private static readonly int[] EccPerBlock = { 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 };
        private static readonly int[] Blocks = { 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 };
        private static readonly int[] TotalCw = { 26, 44, 70, 100, 134, 172, 196, 242, 292, 346 };

        private static readonly int[][] AlignPos =
        {
            new int[0],
            new[] { 6, 18 },
            new[] { 6, 22 },
            new[] { 6, 26 },
            new[] { 6, 30 },
            new[] { 6, 34 },
            new[] { 6, 22, 38 },
            new[] { 6, 24, 42 },
            new[] { 6, 26, 46 },
            new[] { 6, 28, 50 },
        };

        /// <summary>把文本编码成 QR 模块矩阵：返回 null 表示太长放不下。</summary>
        public static bool[,] Encode(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            byte[] data = Encoding.UTF8.GetBytes(text);

            int ver = 0, dataCw = 0;
            for (int v = 1; v <= 10; v++)
            {
                int total = TotalCw[v - 1];
                int dc = total - EccPerBlock[v - 1] * Blocks[v - 1];
                int ccBits = v <= 9 ? 8 : 16;
                int capBits = dc * 8 - 4 - ccBits;
                if (data.Length * 8 <= capBits)
                {
                    ver = v; dataCw = dc; break;
                }
            }
            if (ver == 0) return null;

            // ---- 1. 位流：模式(0100) + 长度 + 数据 ----
            var bits = new List<bool>();
            AppendVal(bits, 4, 4);                      // byte mode
            AppendVal(bits, ver <= 9 ? 8 : 16, data.Length);
            foreach (byte b in data) AppendVal(bits, 8, b);

            int capacityBits = dataCw * 8;
            if (bits.Count > capacityBits) return null;
            AppendVal(bits, 4, 0);                      // 终止符（不足 4 位就补满）
            while (bits.Count % 8 != 0) bits.Add(false);
            while (bits.Count < capacityBits)
            {
                AppendVal(bits, 8, 0xEC);
                if (bits.Count >= capacityBits) break;
                AppendVal(bits, 8, 0x11);
            }

            var codewords = new byte[bits.Count / 8];
            for (int i = 0; i < codewords.Length; i++)
            {
                int b = 0;
                for (int k = 0; k < 8; k++) b = (b << 1) | (bits[i * 8 + k] ? 1 : 0);
                codewords[i] = (byte)b;
            }

            // ---- 2. 分块 + RS 纠错 ----
            int nb = Blocks[ver - 1];
            int eccLen = EccPerBlock[ver - 1];
            int shortLen = dataCw / nb;
            int longBlocks = dataCw % nb;               // 标准：短块在前，多余的码字补在最后 longBlocks 块上
            var dataBlocks = new List<byte[]>();
            var eccBlocks = new List<byte[]>();
            int off = 0;
            for (int i = 0; i < nb; i++)
            {
                int len = shortLen + (i >= nb - longBlocks ? 1 : 0);
                var blk = new byte[len];
                Array.Copy(codewords, off, blk, 0, len);
                off += len;
                dataBlocks.Add(blk);
                eccBlocks.Add(RsEcc(blk, eccLen));
            }

            // ---- 3. 交织 ----
            var final = new List<byte>();
            int maxData = shortLen + (longBlocks > 0 ? 1 : 0);
            for (int i = 0; i < maxData; i++)
                foreach (var blk in dataBlocks)
                    if (i < blk.Length) final.Add(blk[i]);
            for (int i = 0; i < eccLen; i++)
                foreach (var blk in eccBlocks)
                    final.Add(blk[i]);

            // ---- 4. 矩阵 ----
            int size = 17 + 4 * ver;
            var mod = new bool[size, size];     // true = 深色
            var fixedMod = new bool[size, size];

            DrawFinder(mod, fixedMod, 0, 0, size);
            DrawFinder(mod, fixedMod, size - 7, 0, size);
            DrawFinder(mod, fixedMod, 0, size - 7, size);

            // timing 图案必须先画。对齐图案要盖在它上面 —— 顺序反了的话，
            // 落在 timing 线上的对齐图案会被 SetFixed 写掉中心几个模块，
            // ver 7-10 的中心含 6 与 22/24/26/28，正好踩中，扫码器直接读不出。
            for (int i = 8; i < size - 8; i++)
            {
                bool dark = (i % 2 == 0);
                SetFixed(mod, fixedMod, i, 6, dark);
                SetFixed(mod, fixedMod, 6, i, dark);
            }

            // 校正图案：按标准只跳过左上/右上/左下三个角，其余全部画（并覆盖 timing）。
            // 不能用 fixedMod[cy,cx] 判断，那样会连 timing 线上的合法位置一起跳过。
            int[] ap = AlignPos[ver - 1];
            int apLast = ap.Length - 1;
            for (int i = 0; i < ap.Length; i++)
                for (int j = 0; j < ap.Length; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == apLast) || (i == apLast && j == 0)) continue;
                    DrawAlign(mod, fixedMod, ap[i], ap[j], size);
                }

            // 版本信息（v >= 7）
            if (ver >= 7) DrawVersion(mod, fixedMod, ver, size);

            // 预留格式信息区（先占位，掩码选完后回填）
            ReserveFormat(mod, fixedMod, size);

            // 数据填充（之字形，跳过第 6 列）
            int bitIdx = 0;
            int totalBits = final.Count * 8;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int v = 0; v < size; v++)
                {
                    for (int k = 0; k < 2; k++)
                    {
                        int x = right - k;
                        int y = ((right + 1) & 2) == 0 ? size - 1 - v : v;
                        if (fixedMod[y, x]) continue;
                        if (bitIdx < totalBits)
                        {
                            int cw = final[bitIdx >> 3];
                            mod[y, x] = ((cw >> (7 - (bitIdx & 7))) & 1) != 0;
                            bitIdx++;
                        }
                    }
                }
            }

            // ---- 5. 选掩码 ----
            int bestMask = 0;
            int bestScore = int.MaxValue;
            var best = new bool[size, size];
            for (int m = 0; m < 8; m++)
            {
                var tmp = (bool[,])mod.Clone();
                ApplyMask(tmp, fixedMod, m, size);
                WriteFormat(tmp, fixedMod, m, size);
                int score = Penalty(tmp, size);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestMask = m;
                    best = tmp;
                }
            }

            return best;
        }

        // ================= 基础工具 =================

        private static void AppendVal(List<bool> bits, int len, int val)
        {
            for (int i = len - 1; i >= 0; i--) bits.Add(((val >> i) & 1) != 0);
        }

        private static void SetFixed(bool[,] mod, bool[,] fx, int x, int y, bool dark)
        {
            if (x < 0 || y < 0 || y >= mod.GetLength(0) || x >= mod.GetLength(1)) return;
            mod[y, x] = dark;
            fx[y, x] = true;
        }

        private static void DrawFinder(bool[,] mod, bool[,] fx, int x, int y, int size)
        {
            for (int dy = -1; dy <= 7; dy++)
                for (int dx = -1; dx <= 7; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= size || ny >= size) continue;
                    bool dark = (dx >= 0 && dx <= 6 && (dy == 0 || dy == 6)) ||
                                (dy >= 0 && dy <= 6 && (dx == 0 || dx == 6)) ||
                                (dx >= 2 && dx <= 4 && dy >= 2 && dy <= 4);
                    SetFixed(mod, fx, nx, ny, dark);
                }
        }

        private static void DrawAlign(bool[,] mod, bool[,] fx, int cx, int cy, int size)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int nx = cx + dx, ny = cy + dy;
                    if (nx < 0 || ny < 0 || nx >= size || ny >= size) continue;
                    bool dark = Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1;
                    SetFixed(mod, fx, nx, ny, dark);
                }
        }

        private static void DrawVersion(bool[,] mod, bool[,] fx, int ver, int size)
        {
            int rem = ver;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int bits = (ver << 12) | rem;

            for (int i = 0; i < 18; i++)
            {
                bool bit = ((bits >> i) & 1) != 0;
                int a = size - 11 + (i % 3);
                int b = i / 3;
                SetFixed(mod, fx, a, b, bit);
                SetFixed(mod, fx, b, a, bit);
            }
        }

        private static void ReserveFormat(bool[,] mod, bool[,] fx, int size)
        {
            for (int i = 0; i <= 8; i++)
            {
                if (i == 6) continue;
                SetFixed(mod, fx, 8, i, false);
                SetFixed(mod, fx, i, 8, false);
            }
            for (int i = 0; i < 8; i++)
            {
                SetFixed(mod, fx, size - 1 - i, 8, false);
                SetFixed(mod, fx, 8, size - 15 + 8 + i, false);
            }
            SetFixed(mod, fx, 8, size - 8, true);   // dark module
        }

        private static void WriteFormat(bool[,] mod, bool[,] fx, int mask, int size)
        {
            // 纠错等级 M = 00
            int data = (0 << 3) | mask;
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;

            // 第一份：围绕左上定位图案（x=8 / y=8 两条）
            for (int i = 0; i <= 5; i++) mod[i, 8] = Bit(bits, i);
            mod[7, 8] = Bit(bits, 6);
            mod[8, 8] = Bit(bits, 7);
            mod[8, 7] = Bit(bits, 8);
            for (int i = 9; i < 15; i++) mod[8, 14 - i] = Bit(bits, i);

            // 第二份：右上横排 + 左下竖排
            for (int i = 0; i < 8; i++) mod[8, size - 1 - i] = Bit(bits, i);
            for (int i = 8; i < 15; i++) mod[size - 15 + i, 8] = Bit(bits, i);
            mod[size - 8, 8] = true;
        }

        private static bool Bit(int v, int i) { return ((v >> i) & 1) != 0; }

        private static void ApplyMask(bool[,] mod, bool[,] fx, int mask, int size)
        {
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    if (fx[y, x]) continue;
                    bool inv;
                    switch (mask)
                    {
                        case 0: inv = (x + y) % 2 == 0; break;
                        case 1: inv = y % 2 == 0; break;
                        case 2: inv = x % 3 == 0; break;
                        case 3: inv = (x + y) % 3 == 0; break;
                        case 4: inv = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: inv = (x * y) % 2 + (x * y) % 3 == 0; break;
                        case 6: inv = ((x * y) % 2 + (x * y) % 3) % 2 == 0; break;
                        default: inv = ((x + y) % 2 + (x * y) % 3) % 2 == 0; break;
                    }
                    if (inv) mod[y, x] = !mod[y, x];
                }
        }

        private static int Penalty(bool[,] m, int size)
        {
            int score = 0;

            // 规则 1：连续同色 >= 5
            for (int r = 0; r < 2; r++)
                for (int i = 0; i < size; i++)
                {
                    int run = 1;
                    for (int j = 1; j < size; j++)
                    {
                        bool a = r == 0 ? m[i, j] : m[j, i];
                        bool b = r == 0 ? m[i, j - 1] : m[j - 1, i];
                        if (a == b) { run++; if (run == 5) score += 3; else if (run > 5) score++; }
                        else run = 1;
                    }
                }

            // 规则 2：2x2 同色块
            for (int y = 0; y < size - 1; y++)
                for (int x = 0; x < size - 1; x++)
                {
                    bool c = m[y, x];
                    if (c == m[y, x + 1] && c == m[y + 1, x] && c == m[y + 1, x + 1]) score += 3;
                }

            // 规则 3：1:1:3:1:1 图案（深白深深深白深 + 四白，双向都算）
            for (int r = 0; r < 2; r++)
                for (int i = 0; i < size; i++)
                    for (int j = 0; j <= size - 11; j++)
                    {
                        bool fwd = true, bwd = true;
                        for (int k = 0; k < 11; k++)
                        {
                            bool v = r == 0 ? m[i, j + k] : m[j + k, i];
                            // 1011101 0000
                            bool wantF = k == 0 || k == 2 || k == 3 || k == 4 || k == 6;
                            bool wantB = k == 4 || k == 6 || k == 7 || k == 8 || k == 10;
                            if (v != wantF) fwd = false;
                            if (v != wantB) bwd = false;
                        }
                        if (fwd) score += 40;
                        if (bwd) score += 40;
                    }

            // 规则 4：深色比例
            int dark = 0;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++) if (m[y, x]) dark++;
            int total = size * size;
            int pct = dark * 100 / total;
            int dev = Math.Abs(pct - 50) / 5;
            score += dev * 10;

            return score;
        }

        // ================= Reed-Solomon =================

        private static readonly byte[] ExpTable = new byte[512];
        private static readonly byte[] LogTable = new byte[256];
        private static bool _rsInit;

        private static void RsInit()
        {
            if (_rsInit) return;
            int x = 1;
            for (int i = 0; i < 255; i++)
            {
                ExpTable[i] = (byte)x;
                LogTable[x] = (byte)i;
                x <<= 1;
                if ((x & 0x100) != 0) x ^= 0x11D;
            }
            for (int i = 255; i < 512; i++) ExpTable[i] = ExpTable[i - 255];
            _rsInit = true;
        }

        private static byte GfMul(byte a, byte b)
        {
            if (a == 0 || b == 0) return 0;
            return ExpTable[LogTable[a] + LogTable[b]];
        }

        public static byte[] RsEcc(byte[] data, int eccLen)
        {
            RsInit();
            var gen = new byte[eccLen];
            gen[eccLen - 1] = 1;
            byte root = 1;
            for (int i = 0; i < eccLen; i++)
            {
                for (int j = 0; j < eccLen; j++)
                {
                    gen[j] = GfMul(gen[j], root);
                    if (j + 1 < eccLen) gen[j] ^= gen[j + 1];
                }
                root = GfMul(root, 2);
            }

            var rem = new byte[eccLen];
            foreach (byte d in data)
            {
                byte factor = (byte)(d ^ rem[0]);
                for (int i = 0; i < eccLen - 1; i++) rem[i] = rem[i + 1];
                rem[eccLen - 1] = 0;
                for (int i = 0; i < eccLen; i++) rem[i] ^= GfMul(gen[i], factor);
            }
            return rem;
        }
    }
}

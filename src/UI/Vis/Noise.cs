using System;

namespace MVPlayerNative.UI
{
    /// <summary>
    /// 2D/3D Simplex 噪声（Gustavson 版）。
    /// VisCover / VisBars 靠它给平面上加一层缓慢流动的起伏，
    /// 让静止的封面地形看起来「像活的」。纯函数、无状态、可并发调用。
    /// </summary>
    internal static class Noise
    {
        private static readonly int[] Perm = new int[512];
        private static readonly int[] Grad3 =
        {
            1,1,0, -1,1,0, 1,-1,0, -1,-1,0,
            1,0,1, -1,0,1, 1,0,-1, -1,0,-1,
            0,1,1, 0,-1,1, 0,1,-1, 0,-1,-1
        };

        static Noise()
        {
            // 固定种子，保证每次运行的地形一样（不然用户会觉得画面"随机跳"）
            int[] p = new int[256];
            for (int i = 0; i < 256; i++) p[i] = i;
            var rnd = new Random(1337);
            for (int i = 255; i > 0; i--)
            {
                int j = rnd.Next(i + 1);
                int tmp = p[i]; p[i] = p[j]; p[j] = tmp;
            }
            for (int i = 0; i < 512; i++) Perm[i] = p[i & 255];
        }

        private static float Dot3(int gi, float x, float y, float z)
        {
            int o = gi * 3;
            return Grad3[o] * x + Grad3[o + 1] * y + Grad3[o + 2] * z;
        }

        /// <summary>3D Simplex 噪声，输出约 [-1, 1]。</summary>
        public static float Snoise(float x, float y, float z)
        {
            const float F3 = 0.3333333f;
            const float G3 = 0.1666667f;

            float s = (x + y + z) * F3;
            int i = (int)Math.Floor(x + s);
            int j = (int)Math.Floor(y + s);
            int k = (int)Math.Floor(z + s);
            float t = (i + j + k) * G3;
            float x0 = x - (i - t);
            float y0 = y - (j - t);
            float z0 = z - (k - t);

            int i1, j1, k1, i2, j2, k2;
            if (x0 >= y0)
            {
                if (y0 >= z0) { i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 1; k2 = 0; }
                else if (x0 >= z0) { i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 0; k2 = 1; }
                else { i1 = 0; j1 = 0; k1 = 1; i2 = 1; j2 = 0; k2 = 1; }
            }
            else
            {
                if (y0 < z0) { i1 = 0; j1 = 0; k1 = 1; i2 = 0; j2 = 1; k2 = 1; }
                else if (x0 < z0) { i1 = 0; j1 = 1; k1 = 0; i2 = 0; j2 = 1; k2 = 1; }
                else { i1 = 0; j1 = 1; k1 = 0; i2 = 1; j2 = 1; k2 = 0; }
            }

            float x1 = x0 - i1 + G3, y1 = y0 - j1 + G3, z1 = z0 - k1 + G3;
            float x2 = x0 - i2 + 2f * G3, y2 = y0 - j2 + 2f * G3, z2 = z0 - k2 + 2f * G3;
            float x3 = x0 - 1f + 3f * G3, y3 = y0 - 1f + 3f * G3, z3 = z0 - 1f + 3f * G3;

            int ii = i & 255, jj = j & 255, kk = k & 255;
            float n0 = 0f, n1 = 0f, n2 = 0f, n3 = 0f;
            float tt;

            tt = 0.6f - x0 * x0 - y0 * y0 - z0 * z0;
            if (tt > 0f) { tt *= tt; n0 = tt * tt * Dot3(Perm[ii + Perm[jj + Perm[kk]]] % 12, x0, y0, z0); }

            tt = 0.6f - x1 * x1 - y1 * y1 - z1 * z1;
            if (tt > 0f) { tt *= tt; n1 = tt * tt * Dot3(Perm[ii + i1 + Perm[jj + j1 + Perm[kk + k1]]] % 12, x1, y1, z1); }

            tt = 0.6f - x2 * x2 - y2 * y2 - z2 * z2;
            if (tt > 0f) { tt *= tt; n2 = tt * tt * Dot3(Perm[ii + i2 + Perm[jj + j2 + Perm[kk + k2]]] % 12, x2, y2, z2); }

            tt = 0.6f - x3 * x3 - y3 * y3 - z3 * z3;
            if (tt > 0f) { tt *= tt; n3 = tt * tt * Dot3(Perm[ii + 1 + Perm[jj + 1 + Perm[kk + 1]]] % 12, x3, y3, z3); }

            return 32f * (n0 + n1 + n2 + n3);
        }

        /// <summary>2D 版本（z 固定为 0.5，但相位不同避免和真正的 3D 切片重复）。</summary>
        public static float Snoise(float x, float y)
        {
            return Snoise(x, y, 0.5f);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.MuseViz
{
    // 镜台（Folia diorama 风格）：点云几何体 + 3D 空间穿行的巨幅歌词 + 跟随歌词的电影运镜。
    // 参考 Folia diorama 的关键特征与参数：
    //   · 每句歌词是一张立在弯曲走廊上的 3D 平面，单行不折行，固定按 72% 画面宽自动缩放；
    //   · 镜头按每句分配的 shot（推近 / 拉远 / 环绕 / 横移 / 升降 / 摆动）平滑阻尼跟随；
    //   · 当前句逐字点亮，正在唱的字带辉光与「灵魂出窍」上浮残影；
    //   · 点云几何体（立方体 / 圆柱 / 圆环 / 三角晶体）由发光点阵构成，随节拍呼吸与辉光；
    //   · 邻句按 -1:30% / -2:10% / +1:34% / +2:16% / +3:6% 透明度在远处淡入淡出；
    //   · 深蓝夜空背景 + 极淡的大号几何符号 + 漂浮微尘。
    public sealed partial class MuseVizPlugin
    {
        private const float DioStep = 8f;
        private const float DioHero = 5.2f;
        private const float DioFontWorld = 0.62f;
        private const float DioTargetWidth = 0.74f;
        private const float DioMinFit = 0.28f;
        private const float DioFogNear = 12f;
        private const float DioFogFar = 30f;
        private const float DioShapeInStart = 20f;
        private const float DioShapeInEnd = 27f;
        private const float DioShapeOutStart = 4.2f;
        private const float DioShapeOutEnd = 2.8f;
        private const float DioTextOutStart = 2.0f;
        private const float DioTextOutEnd = 0.9f;

        private Song _dioSongRef;
        private float _dioLastTime = -1f;
        private int _dioAnchorIndex = -2;
        private float _dioLineChangedAt = -10f;
        private int _dioShotType;
        private float _dioCamX, _dioCamY, _dioCamZ;
        private float _dioCamYaw, _dioCamPitch, _dioCamRoll;

        private string _dioSoulChar = "";
        private float _dioSoulLocalX, _dioSoulEm, _dioSoulStart = -10f;
        private int _dioCurLine = -1, _dioCurCharIdx = -1;
        private string _dioCurCharText = "";
        private float _dioCurCharX, _dioCurEm;

        private Bitmap _dioBackdrop;
        private int _dioBackdropW = -1, _dioBackdropH = -1, _dioBackdropKey = -1, _dioBackdropBucket = -1;
        private int _dioFitW = -1, _dioFitH = -1;
        private readonly Dictionary<int, string> _dioFitTexts = new Dictionary<int, string>();
        private readonly Dictionary<int, float> _dioFits = new Dictionary<int, float>();
        private static float[][] _dioShapePts;
        private readonly PointF[] _dioTri = new PointF[3];
        private readonly PointF[] _dioQuad = new PointF[4];

        private struct DioItem
        {
            public int Index;
            public string Text;
            public Font Font;
            public float Sx, Sy, Dz, Rot, ScaleX, Alpha;
            public Color Col;
        }

        private struct DioCluster
        {
            public float Sx, Sy, Dz, Rad, Alpha, Fade;
            public bool Visible;
        }

        private void ResetDioramaCaches()
        {
            if (_dioBackdrop != null) { try { _dioBackdrop.Dispose(); } catch { } _dioBackdrop = null; }
            _dioBackdropW = -1;
            _dioBackdropH = -1;
            _dioBackdropKey = -1;
            _dioBackdropBucket = -1;
            _dioFitW = -1;
            _dioFitH = -1;
            _dioFitTexts.Clear();
            _dioFits.Clear();
            _dioLastTime = -1f;
        }

        private static void EnsureDioShapes()
        {
            if (_dioShapePts != null) return;
            var shapes = new List<float[]>();

            // 0：点云立方体（六个面 5×5 点阵）
            {
                var l = new List<float>();
                for (int face = 0; face < 6; face++)
                    for (int i = 0; i < 5; i++)
                        for (int j = 0; j < 5; j++)
                        {
                            float u = i / 4f * 2f - 1f;
                            float v = j / 4f * 2f - 1f;
                            switch (face)
                            {
                                case 0: l.Add(1f); l.Add(u); l.Add(v); break;
                                case 1: l.Add(-1f); l.Add(u); l.Add(v); break;
                                case 2: l.Add(u); l.Add(1f); l.Add(v); break;
                                case 3: l.Add(u); l.Add(-1f); l.Add(v); break;
                                case 4: l.Add(u); l.Add(v); l.Add(1f); break;
                                default: l.Add(u); l.Add(v); l.Add(-1f); break;
                            }
                        }
                shapes.Add(l.ToArray());
            }

            // 1：点云圆柱体
            {
                var l = new List<float>();
                for (int ring = 0; ring < 7; ring++)
                {
                    float y = ring / 6f * 1.8f - 0.9f;
                    for (int seg = 0; seg < 12; seg++)
                    {
                        float a = seg / 12f * 6.283185f;
                        l.Add((float)Math.Cos(a) * 0.82f);
                        l.Add(y);
                        l.Add((float)Math.Sin(a) * 0.82f);
                    }
                }
                shapes.Add(l.ToArray());
            }

            // 2：点云圆环
            {
                var l = new List<float>();
                for (int i = 0; i < 16; i++)
                {
                    float u = i / 16f * 6.283185f;
                    for (int j = 0; j < 5; j++)
                    {
                        float v = j / 5f * 6.283185f;
                        float rr = 0.84f + 0.27f * (float)Math.Cos(v);
                        l.Add((float)Math.Cos(u) * rr);
                        l.Add((float)Math.Sin(v) * 0.27f);
                        l.Add((float)Math.Sin(u) * rr);
                    }
                }
                shapes.Add(l.ToArray());
            }

            // 3：三角晶体（三棱柱点阵）
            {
                var l = new List<float>();
                float[] cx = { 0f, -0.866f, 0.866f };
                float[] cz = { 1f, -0.5f, -0.5f };
                for (int s = 0; s < 3; s++)
                {
                    int s2 = (s + 1) % 3;
                    for (int i = 0; i < 5; i++)
                    {
                        float u = i / 4f;
                        float x = Lerp(cx[s], cx[s2], u) * 0.9f;
                        float z = Lerp(cz[s], cz[s2], u) * 0.9f;
                        for (int k = 0; k < 3; k++)
                        {
                            l.Add(x);
                            l.Add(-0.62f + k * 0.62f);
                            l.Add(z);
                        }
                    }
                    for (int end = 0; end < 2; end++)
                    {
                        float y = end == 0 ? 0.62f : -0.62f;
                        for (int i = 0; i < 5; i++)
                        {
                            float u = i / 4f;
                            l.Add(Lerp(cx[s], cx[s2], u) * 0.9f);
                            l.Add(y);
                            l.Add(Lerp(cz[s], cz[s2], u) * 0.9f);
                        }
                    }
                }
                shapes.Add(l.ToArray());
            }
            _dioShapePts = shapes.ToArray();
        }

        private void DioLineCenter(int index, out float x, out float y, out float z, out float roll, out float yaw)
        {
            float i = index;
            x = (float)Math.Sin(i * 0.55f) * 4.8f + (float)Math.Sin(i * 0.21f + 0.7f) * 2.0f;
            y = (float)Math.Cos(i * 0.41f + 0.3f) * 1.35f + (float)Math.Cos(i * 0.17f + 1.1f) * 0.6f;
            y += i * 1.6f; // 歌词沿一条向右上方抬升的走廊排列，远近句在画面里自然错开不黏在一起
            z = i * DioStep;
            x += (H01(index * 13 + 1) - 0.5f) * 3.0f;
            y += (H01(index * 17 + 3) - 0.5f) * 1.8f;
            roll = (H01(index * 19 + 5) - 0.5f) * 0.34f;
            yaw = (H01(index * 23 + 7) - 0.5f) * 0.24f;
        }

        private void DioToView(float wx, float wy, float wz, out float vx, out float vy, out float vz)
        {
            float dx = wx - _dioCamX;
            float dy = wy - _dioCamY;
            float dz = wz - _dioCamZ;
            float cy = (float)Math.Cos(_dioCamYaw), sy = (float)Math.Sin(_dioCamYaw);
            float x1 = dx * cy - dz * sy;
            float z1 = dx * sy + dz * cy;
            float cp = (float)Math.Cos(_dioCamPitch), sp = (float)Math.Sin(_dioCamPitch);
            vy = dy * cp - z1 * sp;
            vz = dy * sp + z1 * cp;
            vx = x1;
        }

        private void DioProjectView(float vx, float vy, float vz, int w, int h, float focal,
            out float sx, out float sy)
        {
            sx = w * 0.5f + vx * focal / vz;
            sy = h * 0.5f - vy * focal / vz;
            if (_dioCamRoll != 0f)
            {
                float cx = w * 0.5f, cy = h * 0.5f;
                float rx = sx - cx, ry = sy - cy;
                float cr = (float)Math.Cos(_dioCamRoll), sr = (float)Math.Sin(_dioCamRoll);
                sx = cx + rx * cr - ry * sr;
                sy = cy + rx * sr + ry * cr;
            }
        }

        private bool DioProjectWorld(float wx, float wy, float wz, int w, int h, float focal,
            out float sx, out float sy, out float vz)
        {
            float vx, vy;
            DioToView(wx, wy, wz, out vx, out vy, out vz);
            if (vz <= 0.2f) { sx = sy = 0f; return false; }
            DioProjectView(vx, vy, vz, w, h, focal, out sx, out sy);
            return true;
        }

        private static int PickDioShot(int index)
        {
            return (int)(H01(index * 31 + 7) * 6f) % 6;
        }

        private float DioTextLife(float dz)
        {
            float near = dz <= DioTextOutEnd ? 0f :
                (dz >= DioTextOutStart ? 1f : (dz - DioTextOutEnd) / (DioTextOutStart - DioTextOutEnd));
            float far = Clamp01((DioFogFar + 0.5f - dz) / 6f);
            return near * far;
        }

        private void ComputeDioCameraTarget(float now, out float camX, out float camY, out float camZ,
            out float yaw, out float pitch, out float roll)
        {
            int active = Math.Max(0, _dioAnchorIndex);
            float lx, ly, lz, lroll, lyaw;
            DioLineCenter(active, out lx, out ly, out lz, out lroll, out lyaw);
            float elapsed = Math.Max(0f, now - _dioLineChangedAt);
            float p = Clamp01(elapsed / 3.0f);
            float e = Ease(p);
            float compX = (H01(active * 29 + 3) - 0.5f) * 0.9f;
            float compY = 0.40f + (H01(active * 37 + 5) - 0.5f) * 0.16f;
            float distMul = 1f, offX = 0f, offY = 0f;
            yaw = 0f; pitch = 0f; roll = 0f;
            switch (_dioShotType)
            {
                case 0: // push-in
                    distMul = Lerp(1.22f, 0.90f, e);
                    offX = Lerp(-0.22f, 0.14f, e);
                    break;
                case 1: // pull-back
                    distMul = Lerp(0.94f, 1.26f, e);
                    offY = Lerp(0.08f, -0.06f, e);
                    break;
                case 2: // orbit
                    yaw = (float)Math.Sin(elapsed * 0.55f) * 0.22f + (H01(active * 43 + 2) - 0.5f) * 0.28f;
                    distMul = 0.98f;
                    roll = (float)Math.Sin(elapsed * 0.55f) * 0.008f;
                    break;
                case 3: // track
                    offX = Lerp(-0.9f, 0.9f, e);
                    offY = 0.08f;
                    yaw = Lerp(-0.04f, 0.04f, e);
                    break;
                case 4: // crane
                    offY = Lerp(-0.72f, 0.9f, e);
                    distMul = 1.08f;
                    pitch = Lerp(0.045f, -0.05f, e);
                    break;
                default: // pendulum
                    yaw = (float)Math.Sin(elapsed * 1.05f + H01(active * 47 + 9) * 3f) * 0.16f;
                    offX = (float)Math.Cos(elapsed * 0.9f) * 0.42f;
                    distMul = 1.05f;
                    roll = (float)Math.Sin(elapsed * 1.05f) * 0.012f;
                    break;
            }
            float dist = DioHero * distMul;
            if (_dioShotType == 2 || _dioShotType == 5)
            {
                camX = lx + compX - (float)Math.Sin(yaw) * dist;
                camZ = lz - (float)Math.Cos(yaw) * dist;
            }
            else
            {
                camX = lx + compX + offX;
                camZ = lz - dist;
            }
            camY = ly + compY + offY;
        }

        private void SnapDioCamera(VizFrame f)
        {
            float yaw, pitch, roll;
            ComputeDioCameraTarget(f.Time, out _dioCamX, out _dioCamY, out _dioCamZ, out yaw, out pitch, out roll);
            _dioCamYaw = yaw;
            _dioCamPitch = pitch;
            _dioCamRoll = roll;
        }

        private void UpdateDioramaCamera(VizFrame f)
        {
            Song song = null;
            try { song = Host.NowPlaying; } catch { }
            int active = _displayIndex >= 0 ? _displayIndex : 0;
            bool songChanged = !object.ReferenceEquals(song, _dioSongRef);
            if (songChanged)
            {
                _dioSongRef = song;
                _dioAnchorIndex = active;
                _dioShotType = PickDioShot(active);
                _dioLineChangedAt = f.Time;
                _dioLastTime = f.Time;
                _dioFitTexts.Clear();
                _dioFits.Clear();
                _dioSoulChar = "";
                _dioCurLine = -1;
                _dioCurCharIdx = -1;
                _dioCurCharText = "";
                SnapDioCamera(f);
                return;
            }
            if (_dioAnchorIndex < 0)
            {
                _dioAnchorIndex = active;
                _dioShotType = PickDioShot(active);
                _dioLineChangedAt = f.Time;
                SnapDioCamera(f);
                return;
            }
            if (active != _dioAnchorIndex)
            {
                int jump = Math.Abs(active - _dioAnchorIndex);
                _dioAnchorIndex = active;
                _dioShotType = PickDioShot(active);
                _dioLineChangedAt = f.Time;
                _dioSoulChar = "";
                _dioCurLine = -1;
                _dioCurCharIdx = -1;
                _dioCurCharText = "";
                if (jump > 3)
                {
                    SnapDioCamera(f);
                    return;
                }
            }
            float dt = _dioLastTime < 0f ? 1f / 30f : f.Time - _dioLastTime;
            if (dt <= 0f) dt = 1f / 30f;
            if (dt > 0.1f) dt = 0.1f;
            _dioLastTime = f.Time;

            float camX, camY, camZ, yaw, pitch, roll;
            ComputeDioCameraTarget(f.Time, out camX, out camY, out camZ, out yaw, out pitch, out roll);
            float kp = 1f - (float)Math.Exp(-dt * 5.2f);
            float kr = 1f - (float)Math.Exp(-dt * 3.4f);
            _dioCamX += (camX - _dioCamX) * kp;
            _dioCamY += (camY - _dioCamY) * kp;
            _dioCamZ += (camZ - _dioCamZ) * kp;
            _dioCamYaw += (yaw - _dioCamYaw) * kr;
            _dioCamPitch += (pitch - _dioCamPitch) * kr;
            _dioCamRoll += (roll - _dioCamRoll) * kr;
        }

        private void PaintDioBackdrop(Graphics g, int w, int h, VizFrame f, Color accent)
        {
            int qr = QuantChannel(accent.R, 8), qg = QuantChannel(accent.G, 8), qb = QuantChannel(accent.B, 8);
            int key = (qr << 16) | (qg << 8) | qb;
            int bucket = (int)(Clamp01(f.Energy) * 4f);
            if (bucket > 3) bucket = 3;
            if (_dioBackdrop == null || _dioBackdropW != w || _dioBackdropH != h ||
                _dioBackdropKey != key || _dioBackdropBucket != bucket)
            {
                if (_dioBackdrop != null) { try { _dioBackdrop.Dispose(); } catch { } _dioBackdrop = null; }
                _dioBackdropW = w;
                _dioBackdropH = h;
                _dioBackdropKey = key;
                _dioBackdropBucket = bucket;
                Color accentQ = Color.FromArgb(qr, qg, qb);
                float e = (bucket + 0.5f) / 4f;
                Color top = Mix(Color.FromArgb(10, 15, 33), accentQ, 0.055f + e * 0.02f);
                Color bottom = Mix(Color.FromArgb(4, 7, 17), accentQ, 0.02f);
                int[] px = new int[w * h];
                float invW = w > 1 ? 1f / (w - 1) : 0f;
                float invH = h > 1 ? 1f / (h - 1) : 0f;
                for (int y = 0; y < h; y++)
                {
                    float ty = y * invH;
                    float r = Lerp(top.R, bottom.R, ty);
                    float g0 = Lerp(top.G, bottom.G, ty);
                    float b = Lerp(top.B, bottom.B, ty);
                    float dy = (ty - 0.52f) / 0.56f;
                    float dy2 = dy * dy;
                    int off = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        float dx = ((x * invW) - 0.50f) / 0.50f;
                        float d = (float)Math.Sqrt(dx * dx + dy2);
                        float keep = 1f - Clamp01((d - 0.46f) / 0.64f) * 48f / 255f;
                        int ir = (int)(r * keep);
                        int ig = (int)(g0 * keep);
                        int ib = (int)(b * keep);
                        px[off + x] = (255 << 24) | (ir << 16) | (ig << 8) | ib;
                    }
                }
                AddGlowSoftware(px, w, h, w * 0.50f, h * 0.56f, Math.Min(w, h) * 0.62f,
                    accentQ, 13 + (int)(e * 9f));
                _dioBackdrop = CreateAtmosphereBitmap(px, w, h);
            }
            g.DrawImageUnscaled(_dioBackdrop, 0, 0);
        }

        private void PaintDioBackgroundSymbols(Graphics g, int w, int h, VizFrame f, Color accent)
        {
            float drift = f.Time * 0.035f;
            for (int i = 0; i < 11; i++)
            {
                int kind = i % 5;
                float bx = (0.06f + 0.88f * H01(i * 43 + 2)) * w;
                float by = (0.10f + 0.80f * H01(i * 59 + 5)) * h;
                float sz = Math.Min(w, h) * (0.075f + 0.075f * H01(i * 71 + 3));
                bx += (float)Math.Sin(drift + i * 1.7f) * 16f - _dioCamYaw * w * 0.22f - _dioCamX * 3.2f;
                by += (float)Math.Cos(drift * 0.8f + i) * 9f + _dioCamPitch * h * 0.35f - _dioCamY * 5f;
                int alpha = 9 + (int)(H01(i * 83 + 7) * 8f);
                Color baseCol = i % 3 == 0 ? accent : Color.FromArgb(168, 194, 248);
                Pen pen = PenOf(WithAlpha(baseCol, alpha), 1.4f);
                switch (kind)
                {
                    case 0:
                        g.DrawLine(pen, bx - sz, by, bx + sz, by);
                        g.DrawLine(pen, bx, by - sz, bx, by + sz);
                        break;
                    case 1:
                        float dd = sz * 0.72f;
                        g.DrawLine(pen, bx - dd, by - dd, bx + dd, by + dd);
                        g.DrawLine(pen, bx - dd, by + dd, bx + dd, by - dd);
                        break;
                    case 2:
                        g.DrawEllipse(pen, bx - sz * 0.82f, by - sz * 0.82f, sz * 1.64f, sz * 1.64f);
                        break;
                    case 3:
                        _dioTri[0] = new PointF(bx, by - sz * 0.85f);
                        _dioTri[1] = new PointF(bx + sz * 0.8f, by + sz * 0.65f);
                        _dioTri[2] = new PointF(bx - sz * 0.8f, by + sz * 0.65f);
                        g.DrawPolygon(pen, _dioTri);
                        break;
                    default:
                        float sd = sz * 0.56f;
                        _dioQuad[0] = new PointF(bx, by - sd);
                        _dioQuad[1] = new PointF(bx + sd, by);
                        _dioQuad[2] = new PointF(bx, by + sd);
                        _dioQuad[3] = new PointF(bx - sd, by);
                        g.FillPolygon(BrushOf(WithAlpha(baseCol, alpha + 2)), _dioQuad);
                        break;
                }
            }
        }

        private void PaintDioMotes(Graphics g, int w, int h, VizFrame f, Color accent, float focal, int active)
        {
            float[] clx = new float[4], cly = new float[4], clz = new float[4];
            int[] baseLines = new int[4];
            for (int k = 0; k < 4; k++)
            {
                baseLines[k] = Math.Max(0, active + k - 1);
                float rr, ryaw;
                DioLineCenter(baseLines[k], out clx[k], out cly[k], out clz[k], out rr, out ryaw);
            }
            Color moteCol = Mix(Color.FromArgb(186, 212, 255), accent, 0.22f);
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            for (int i = 0; i < 96; i++)
            {
                int slot = i % 4;
                float ang = H01(i * 53 + 1) * 6.283185f + f.Time * 0.022f;
                float rad = 1.3f + H01(i * 67 + 3) * 6.2f;
                float yy = (H01(i * 79 + 5) - 0.5f) * 5.0f;
                float zz = (H01(i * 89 + 7) - 0.5f) * 7.0f;
                float wx = clx[slot] + (float)Math.Cos(ang) * rad;
                float wy = cly[slot] + yy;
                float wz = clz[slot] + (float)Math.Sin(ang) * rad * 0.8f + zz;
                float sx, sy, vz;
                if (!DioProjectWorld(wx, wy, wz, w, h, focal, out sx, out sy, out vz)) continue;
                if (vz < 1.2f || vz > DioFogFar) continue;
                if (sx < -4f || sx > w + 4f || sy < -4f || sy > h + 4f) continue;
                float fog = Clamp01(1f - (vz - 6f) / 22f);
                int alpha = (int)((20f + 58f * fog) * (0.75f + 0.38f * Clamp01(_beatEnv)));
                int qa = ((alpha + 7) / 16) * 16;
                if (qa < 16) qa = 16;
                if (qa > 112) qa = 112;
                float ps = focal / vz * 0.017f * (1f + 0.30f * Clamp01(_beatEnv));
                if (ps < 1.2f) ps = 1.2f;
                if (ps > 2.8f) ps = 2.8f;
                g.FillEllipse(BrushOf(WithAlpha(moteCol, qa)), sx - ps * 0.5f, sy - ps * 0.5f, ps, ps);
            }
            g.SmoothingMode = old;
        }

        private void PaintDioClouds(Graphics g, int w, int h, VizFrame f, Color accent, int active, float focal)
        {
            EnsureDioShapes();
            float beat = Clamp01(_beatEnv);
            float pulse = 1f + 0.065f * beat + 0.05f * Clamp01(f.Bass);
            float energy = Clamp01(f.Energy);
            Color haloCol = Mix(accent, Color.White, 0.58f);
            Color pointCol = Mix(Color.FromArgb(234, 242, 255), accent, 0.18f);
            DioCluster[] clusters = new DioCluster[10];
            int clusterCount = 0;

            for (int lineOff = -1; lineOff <= 2; lineOff++)
            {
                int idx = active + lineOff;
                if (idx < 0) continue;
                float lx, ly, lz, lroll, lyaw;
                DioLineCenter(idx, out lx, out ly, out lz, out lroll, out lyaw);
                for (int c = 0; c < 2; c++)
                {
                    int seed = idx * 97 + c * 31 + 5;
                    float side = ((idx + c) & 1) == 0 ? -1f : 1f;
                    float offX = side * (3.45f + H01(seed * 3 + 1) * 1.6f);
                    float ySign = H01(seed * 5 + 2) < 0.5f ? 1f : -1f;
                    float offY = ySign * (0.95f + H01(seed * 7 + 3) * 0.75f);
                    float offZ = 0.55f + H01(seed * 11 + 4) * 1.6f;
                    float scale = 0.37f + H01(seed * 13 + 6) * 0.25f;
                    float spin = 0.16f + H01(seed * 17 + 7) * 0.30f;
                    float phase = H01(seed * 19 + 8) * 6.283185f;
                    float tilt = (H01(seed * 23 + 9) - 0.5f) * 0.75f;
                    int shape = (int)(H01(seed * 29 + 10) * 4f) % 4;

                    float cwx = lx + offX + (float)Math.Sin(f.Time * 0.37f + phase) * 0.12f;
                    float cwy = ly + offY + (float)Math.Cos(f.Time * 0.31f + phase) * 0.10f;
                    float cwz = lz + offZ;
                    float vx, vy, vz;
                    DioToView(cwx, cwy, cwz, out vx, out vy, out vz);
                    if (vz < DioShapeOutEnd + 0.3f || vz > DioShapeInEnd + 0.5f) continue;

                    float farLife = vz >= DioShapeInEnd ? 0f :
                        (vz <= DioShapeInStart ? 1f : (DioShapeInEnd - vz) / (DioShapeInEnd - DioShapeInStart));
                    float nearLife = vz <= DioShapeOutEnd ? 0f :
                        (vz >= DioShapeOutStart ? 1f : (vz - DioShapeOutEnd) / (DioShapeOutStart - DioShapeOutEnd));
                    float fog = Clamp01((vz - DioFogNear) / (DioFogFar - DioFogNear));
                    float life = farLife * nearLife * (1f - fog * 0.78f);
                    if (life < 0.025f) continue;

                    float sx, sy;
                    DioProjectView(vx, vy, vz, w, h, focal, out sx, out sy);
                    float rad = focal / vz * scale * 0.84f * pulse;
                    if (rad < 6f) continue;
                    if (rad > 86f) rad = 86f;
                    if (sx < -rad * 2f || sx > w + rad * 2f || sy < -rad * 2f || sy > h + rad * 2f) continue;

                    clusters[clusterCount].Sx = sx;
                    clusters[clusterCount].Sy = sy;
                    clusters[clusterCount].Dz = vz;
                    clusters[clusterCount].Rad = rad;
                    clusters[clusterCount].Alpha = life;
                    clusters[clusterCount].Fade = 1f;
                    clusters[clusterCount].Visible = true;
                    clusterCount++;
                    if (clusterCount >= clusters.Length) break;

                    // 点云先画（在辉光前），亮核与柔光在点云之后补上。
                    float[] pts = _dioShapePts[shape];
                    float ca = (float)Math.Cos(phase + f.Time * spin);
                    float sa = (float)Math.Sin(phase + f.Time * spin);
                    float ct = (float)Math.Cos(tilt), st = (float)Math.Sin(tilt);
                    float dotPx = focal / vz * 0.032f * (1f + 0.24f * beat + 0.10f * energy);
                    if (dotPx < 1.4f) dotPx = 1.4f;
                    if (dotPx > 4.6f) dotPx = 4.6f;
                    int pa = (int)((172f + 52f * beat) * life);
                    int qa = ((pa + 15) / 16) * 16;
                    if (qa < 16) qa = 16;
                    if (qa > 240) qa = 240;
                    SolidBrush ptBrush = BrushOf(WithAlpha(pointCol, qa));
                    float px, py;
                    for (int p = 0; p + 2 < pts.Length; p += 3)
                    {
                        float jit = H01((p / 3) * 131 + shape * 977 + idx * 37 + 11);
                        if (jit < 0.07f) continue;
                        float x = pts[p] * scale * pulse;
                        float y = pts[p + 1] * scale * pulse;
                        float z = pts[p + 2] * scale * pulse;
                        float x1 = x * ca + z * sa;
                        float z1 = -x * sa + z * ca;
                        float y2 = y * ct - z1 * st;
                        float z2 = y * st + z1 * ct;
                        // 世界点 = 簇锚点 + 旋转后的局部点；投影时直接加在相机视图坐标上，
                        // 相机朝向与簇锚点一致。
                        float vx2, vy2, vz2;
                        float qx = cwx + x1, qy = cwy + y2, qz = cwz + z2;
                        DioToView(qx, qy, qz, out vx2, out vy2, out vz2);
                        if (vz2 <= 0.4f) continue;
                        DioProjectView(vx2, vy2, vz2, w, h, focal, out px, out py);
                        if (px < -6f || px > w + 6f || py < -6f || py > h + 6f) continue;
                        float dsz = dotPx * (0.72f + 0.56f * jit);
                        g.FillEllipse(ptBrush, px - dsz * 0.5f, py - dsz * 0.5f, dsz, dsz);
                    }

                    // 点云柔光 + 白色亮核（Folia 镜台标志性的点云发光团）。
                    int haloA = (int)((32f + 48f * beat + 18f * energy) * life);
                    Glow(g, sx + rad * 0.16f, sy + rad * 0.04f, rad * 1.12f, haloCol, haloA);
                    int coreA = (int)((50f + 64f * beat + 24f * energy) * life);
                    Glow(g, sx + rad * 0.20f, sy, rad * 0.60f, Color.White, coreA);
                }
            }
        }

        private float EnsureDioFit(Graphics g, int index, string text, int w, int h, float focal)
        {
            if (w != _dioFitW || h != _dioFitH)
            {
                _dioFitW = w;
                _dioFitH = h;
                _dioFitTexts.Clear();
                _dioFits.Clear();
            }
            string old;
            float fit;
            if (_dioFitTexts.TryGetValue(index, out old) && old == text && _dioFits.TryGetValue(index, out fit))
                return fit;
            float basePx = DioFontWorld * focal / DioHero;
            float w100 = TW(g, text, F(100f, FontStyle.Bold));
            float widthHero = w100 * (basePx / 100f);
            fit = Math.Min(1f, (w * DioTargetWidth) / Math.Max(1f, widthHero));
            if (fit < DioMinFit) fit = DioMinFit;
            if (_dioFits.Count >= 64)
            {
                _dioFitTexts.Clear();
                _dioFits.Clear();
            }
            _dioFitTexts[index] = text;
            _dioFits[index] = fit;
            return fit;
        }

        private static float DioNeighborOpacity(int offset)
        {
            switch (offset)
            {
                case -1: return 0.30f;
                case -2: return 0.10f;
                case 1: return 0.34f;
                case 2: return 0.16f;
                case 3: return 0.06f;
                default: return 0f;
            }
        }

        private void PaintDioNeighbors(Graphics g, int w, int h, VizFrame f, Color accent, Color bgCol,
            int active, float focal)
        {
            if (_lyrics == null) return;
            DioItem[] items = new DioItem[8];
            int count = 0;
            int first = Math.Max(0, active - 2);
            int last = Math.Min(_lyrics.Count - 1, active + 3);
            Color primary = Mix(Color.FromArgb(228, 238, 255), f.LyricColor, 0.24f);
            for (int index = first; index <= last; index++)
            {
                if (index == active) continue;
                float opacity = DioNeighborOpacity(index - active);
                if (opacity <= 0f) continue;
                string text = LyricAt(index);
                if (text.Length == 0) continue;
                float lx, ly, lz, lroll, lyaw;
                DioLineCenter(index, out lx, out ly, out lz, out lroll, out lyaw);
                float vx, vy, vz;
                DioToView(lx, ly, lz, out vx, out vy, out vz);
                if (vz <= 0.45f) continue;
                float life = DioTextLife(vz);
                if (life <= 0.01f) continue;
                float fog = Clamp01((vz - DioFogNear) / (DioFogFar - DioFogNear));
                float alpha = opacity * life * (1f - fog * 0.35f);
                if (alpha < 0.012f) continue;
                float fit = EnsureDioFit(g, index, text, w, h, focal);
                float fontPx = DioFontWorld * fit * focal / vz;
                if (fontPx < 7f) continue;
                if (fontPx > 230f) fontPx = 230f;
                fontPx = (float)Math.Round(fontPx);
                float sx, sy;
                DioProjectView(vx, vy, vz, w, h, focal, out sx, out sy);
                if (sx < -w * 0.5f || sx > w * 1.5f || sy < -h * 0.5f || sy > h * 1.5f) continue;
                Color col = Mix(primary, bgCol, fog * 0.88f);
                items[count].Index = index;
                items[count].Text = text;
                items[count].Font = F(fontPx, FontStyle.Bold);
                items[count].Sx = sx;
                items[count].Sy = sy;
                items[count].Dz = vz;
                items[count].Rot = lroll + _dioCamRoll;
                float scx = (float)Math.Cos(lyaw);
                if (scx < 0.82f) scx = 0.82f;
                items[count].ScaleX = scx;
                items[count].Alpha = alpha;
                items[count].Col = col;
                count++;
                if (count >= items.Length) break;
            }
            // 由远到近画，近处的句子压在远处的上面。
            for (int i = 1; i < count; i++)
            {
                DioItem it = items[i];
                int j = i - 1;
                while (j >= 0 && items[j].Dz < it.Dz) { items[j + 1] = items[j]; j--; }
                items[j + 1] = it;
            }
            for (int i = 0; i < count; i++)
            {
                DioItem it = items[i];
                int alphaByte = (int)(it.Alpha * 255f);
                if (alphaByte < 8) alphaByte = 8;
                if (alphaByte > 255) alphaByte = 255;
                float width = TW(g, it.Text, it.Font);
                GraphicsState st = g.Save();
                g.TranslateTransform(it.Sx, it.Sy);
                if (it.Rot != 0f) g.RotateTransform(it.Rot * 57.29578f);
                if (it.ScaleX != 1f) g.ScaleTransform(it.ScaleX, 1f);
                g.DrawString(it.Text, it.Font, BrushOf(WithAlpha(it.Col, alphaByte)),
                    -width * 0.5f, -it.Font.Height * 0.52f, SF);
                g.Restore(st);
            }
        }

        private void PaintDioActive(Graphics g, int w, int h, VizFrame f, Color accent, Color glowCol,
            int index, string text, float progress, float fit, bool karaoke, float focal)
        {
            float lx, ly, lz, lroll, lyaw;
            DioLineCenter(index, out lx, out ly, out lz, out lroll, out lyaw);
            float vx, vy, vz;
            DioToView(lx, ly, lz, out vx, out vy, out vz);
            if (vz <= 0.5f) return;
            float sx, sy;
            DioProjectView(vx, vy, vz, w, h, focal, out sx, out sy);
            float life = DioTextLife(vz);
            if (life <= 0.01f) return;

            float fontPx = DioFontWorld * fit * focal / vz;
            if (fontPx < 8f) fontPx = 8f;
            if (fontPx > 230f) fontPx = 230f;
            fontPx = (float)Math.Round(fontPx);
            Font ft = F(fontPx, FontStyle.Bold);
            float rot = lroll + _dioCamRoll;
            float scx = (float)Math.Cos(lyaw);
            if (scx < 0.82f) scx = 0.82f;

            Color primary = Mix(Color.FromArgb(238, 244, 255), f.LyricColor, 0.30f);
            Color hi = Mix(f.LyricHiColor, Color.White, 0.30f);
            int baseAlpha = (int)(255f * 0.92f * life);
            int unsungAlpha = (int)(baseAlpha * 0.50f);
            float beat = Clamp01(_beatEnv);

            Glow(g, sx, sy, fontPx * 1.55f, glowCol, (int)((10f + 14f * beat) * life));

            GraphicsState outer = g.Save();
            g.TranslateTransform(sx, sy);
            if (rot != 0f) g.RotateTransform(rot * 57.29578f);
            if (scx != 1f) g.ScaleTransform(scx, 1f);

            float textW = TW(g, text, ft);
            float left = -textW * 0.5f;
            float top = -ft.Height * 0.52f;
            g.DrawString(text, ft, BrushOf(WithAlpha(primary, unsungAlpha)), left, top, SF);

            float p = Clamp01(progress);
            float doneW = textW * p;
            if (doneW > 0.3f)
            {
                GraphicsState sc = g.Save();
                g.SetClip(new RectangleF(left - 2f, top - ft.Height * 0.35f, doneW + 4f, ft.Height * 1.7f),
                    CombineMode.Intersect);
                g.DrawString(text, ft, BrushOf(WithAlpha(hi, baseAlpha)), left, top, SF);
                g.Restore(sc);
            }

            if (karaoke && p > 0f && p < 1f && text.Length > 0)
            {
                float pos = p * text.Length;
                int ci = (int)pos;
                if (ci < 0) ci = 0;
                if (ci > text.Length - 1) ci = text.Length - 1;
                if (char.IsWhiteSpace(text[ci]))
                {
                    int k = ci;
                    while (k < text.Length && char.IsWhiteSpace(text[k])) k++;
                    if (k < text.Length) ci = k;
                }
                string pref = text.Substring(0, ci);
                float prefW = pref.Length > 0 ? TW(g, pref, ft) : 0f;
                string ch = text.Substring(ci, 1);
                float chW = TW(g, ch, ft);
                float ub = pos - ci;
                if (ub < 0f) ub = 0f;
                if (ub > 1f) ub = 1f;
                float beatJump = beat * ft.Size * 0.085f;

                Glow(g, left + prefW + chW * 0.5f, top + ft.Height * 0.5f - beatJump,
                    ft.Size * 0.52f, glowCol, (int)(70f + 46f * beat));
                g.DrawString(ch, ft, BrushOf(WithAlpha(hi, 255)), left + prefW, top - beatJump, SF);

                float soulLift = (0.06f + ub * 0.30f) * ft.Size + beatJump;
                int soulA = (int)((1f - ub * 0.75f) * 120f);
                if (soulA > 8)
                    g.DrawString(ch, ft, BrushOf(WithAlpha(glowCol, soulA)), left + prefW, top - soulLift, SF);

                if (_dioCurLine != index || _dioCurCharIdx != ci)
                {
                    if (_dioCurLine >= 0 && _dioCurCharText != null && _dioCurCharText.Length > 0)
                    {
                        _dioSoulChar = _dioCurCharText;
                        _dioSoulLocalX = _dioCurCharX;
                        _dioSoulEm = _dioCurEm;
                        _dioSoulStart = f.Time;
                    }
                    _dioCurLine = index;
                    _dioCurCharIdx = ci;
                    _dioCurCharText = ch;
                    _dioCurCharX = left + prefW;
                    _dioCurEm = ft.Size;
                }

                float age = f.Time - _dioSoulStart;
                if (age >= 0f && age < 0.62f && _dioSoulChar.Length > 0 && _dioSoulEm > 1f)
                {
                    float k = age / 0.62f;
                    float sc = ft.Size / _dioSoulEm;
                    if (sc < 0.4f) sc = 0.4f;
                    if (sc > 2.2f) sc = 2.2f;
                    float gx = _dioSoulLocalX * sc;
                    float lift = (0.06f + k * 0.55f) * ft.Size;
                    int ga = (int)((1f - k) * 110f);
                    if (ga > 6)
                        g.DrawString(_dioSoulChar, ft, BrushOf(WithAlpha(glowCol, ga)), gx, top - lift, SF);
                }
            }
            g.Restore(outer);
        }

        private void PaintDiorama(Graphics g, int w, int h, VizFrame f)
        {
            UpdateDioramaCamera(f);
            float focal = h * 0.95f;
            Color accent = Mix(f.Tint, Color.FromArgb(118, 178, 255), 0.42f);
            accent = Mix(accent, Color.White, 0.14f);
            Color glowCol = Mix(accent, Color.White, 0.50f);
            Color bgCol = Mix(Color.FromArgb(8, 12, 27), accent, 0.04f);

            PaintDioBackdrop(g, w, h, f, accent);
            PaintDioBackgroundSymbols(g, w, h, f, accent);
            PaintDioMotes(g, w, h, f, accent, focal, _dioAnchorIndex);

            bool hasLine = _displayIndex >= 0 && LyricAt(_displayIndex).Length > 0;
            int active = _dioAnchorIndex;
            if (hasLine)
            {
                active = _displayIndex;
                PaintDioNeighbors(g, w, h, f, accent, bgCol, active, focal);
            }
            PaintDioClouds(g, w, h, f, accent, active, focal);

            if (hasLine)
            {
                string text = LyricAt(active);
                float fit = EnsureDioFit(g, active, text, w, h, focal);
                PaintDioActive(g, w, h, f, accent, glowCol, active, text, _lyricProgress, fit, true, focal);
                if (LyricTranslation(active).Length > 0)
                {
                    Color trCol = Mix(f.LyricColor, Color.White, 0.46f);
                    DrawTranslation(g, w, active, h * 0.688f, Math.Max(11.5f, 17.5f), true, 0.82f, trCol);
                }
            }
            else
            {
                string title = _lyricSong == null ? "FOLIA 镜台" : (_lyricSong.Name ?? "FOLIA 镜台");
                float fit = EnsureDioFit(g, 0, title, w, h, focal);
                PaintDioActive(g, w, h, f, accent, glowCol, 0, title, 1f, fit, false, focal);
                string sub = _lyricSong == null ? "点云几何 · 三维歌词 · 跟随运镜" : "纯音乐 / 暂无歌词";
                // 纯音乐时用一行提示替代歌词翻译，保持在镜台画面下方。
                Color trCol2 = Mix(f.LyricColor, Color.White, 0.42f);
                Font sf = F(13.5f);
                float subW = TW(g, sub, sf);
                g.DrawString(sub, sf, BrushOf(WithAlpha(trCol2, 95)),
                    (w - subW) * 0.5f, h * 0.688f, SF);
            }

            PaintSignature(g, w, "04", "FOLIA DIORAMA", "镜台", accent);
            PaintSongCaption(g, w, f);
        }
    }
}
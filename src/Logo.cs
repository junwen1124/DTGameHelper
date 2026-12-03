// GPX 徽标：暗夜圆牌 + 细月牙 + 发光枝状树（节点光叶）+ 轨道环 + 星光。
// 全矢量绘制，按给定矩形自适应缩放，16px 托盘图标到 256px 应用图标共用同一套代码。
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace GpxBg
{
    static class Logo
    {
        /* ---------------- 配色 ---------------- */
        static readonly Color SkyTop = Color.FromArgb(28, 20, 50);
        static readonly Color SkyBottom = Color.FromArgb(7, 5, 14);
        static readonly Color Nebula = Color.FromArgb(118, 130, 100, 234);
        static readonly Color MoonHi = Color.FromArgb(255, 254, 255);
        static readonly Color MoonLo = Color.FromArgb(148, 118, 224);
        static readonly Color Branch = Color.FromArgb(190, 170, 248);
        static readonly Color TrunkDark = Color.FromArgb(112, 90, 176);
        static readonly Color TrunkLit = Color.FromArgb(206, 194, 250);
        static readonly Color RingCol = Color.FromArgb(206, 196, 255);
        static readonly Color DotCol = Color.FromArgb(228, 240, 255);

        /// <summary>当前渲染尺寸的倒数（1/像素边长），用于把极细的线宽/点径抬到 1px 以上。</summary>
        static float _inv = 1f;

        /// <summary>外部位图徽标（存在时优先使用，矢量版仅作兜底）。</summary>
        static Bitmap _photo;
        public static bool HasPhoto { get { return _photo != null; } }

        /// <summary>
        /// 载入外部徽标图（通常是那张设计图）。只会取中间主体区域：
        /// 底部 30% 一般是文字水印，直接裁掉，再按 cover 方式填满圆形底牌。
        /// </summary>
        /// <summary>按约定位置找设计图：assets\logo.png 优先，其次根目录的 logo / dreamtree_logo。</summary>
        public static bool LoadPhotoAuto(string baseDir)
        {
            if (string.IsNullOrEmpty(baseDir)) return false;
            string[] names = {
                @"assets\logo.png", @"assets\logo.jpg", @"assets\dreamtree_logo.png",
                "logo.png", "dreamtree_logo.png"
            };
            foreach (var n in names)
                if (LoadPhoto(Path.Combine(baseDir, n))) return true;
            return false;
        }

        public static bool LoadPhoto(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
                using (var src = new Bitmap(path))
                    _photo = new Bitmap(src);   // 复制一份，避免文件被占用
                return true;
            }
            catch { _photo = null; return false; }
        }

        /// <summary>枝干：x0,y0,cx,cy,x1,y1,w0,w1（单位为徽标半径=0.5 的坐标系）。</summary>
        static readonly float[,] Branches = new float[,]
        {
            // 主干（两段，带轻微 S 弯）
            {  0.004f, 0.380f,  0.030f, 0.300f,  0.006f, 0.230f, 0.080f, 0.055f },
            {  0.006f, 0.230f, -0.010f, 0.150f, -0.002f, 0.060f, 0.055f, 0.040f },
            // 一级枝
            {  0.000f, 0.170f, -0.050f, 0.100f, -0.130f, -0.010f, 0.026f, 0.011f },
            {  0.000f, 0.160f,  0.055f, 0.095f,  0.135f, -0.005f, 0.026f, 0.011f },
            { -0.075f, 0.090f, -0.140f, 0.040f, -0.210f, -0.040f, 0.016f, 0.008f },
            {  0.080f, 0.085f,  0.145f, 0.035f,  0.215f, -0.035f, 0.016f, 0.008f },
            { -0.030f, 0.120f, -0.090f, 0.020f, -0.150f, -0.120f, 0.014f, 0.006f },
            {  0.035f, 0.115f,  0.095f, 0.015f,  0.155f, -0.115f, 0.014f, 0.006f },
            // 主梢
            { -0.002f, 0.060f,  0.005f, -0.020f,  0.000f, -0.170f, 0.018f, 0.006f },
            // 二级枝
            { -0.130f, -0.010f, -0.180f, -0.030f, -0.230f, -0.085f, 0.011f, 0.005f },
            { -0.130f, -0.010f, -0.150f, -0.080f, -0.165f, -0.150f, 0.011f, 0.005f },
            {  0.135f, -0.005f,  0.185f, -0.025f,  0.235f, -0.080f, 0.011f, 0.005f },
            {  0.135f, -0.005f,  0.155f, -0.075f,  0.170f, -0.145f, 0.011f, 0.005f },
            { -0.210f, -0.040f, -0.250f, -0.090f, -0.255f, -0.155f, 0.008f, 0.004f },
            {  0.215f, -0.035f,  0.255f, -0.085f,  0.260f, -0.150f, 0.008f, 0.004f },
            { -0.150f, -0.120f, -0.160f, -0.180f, -0.140f, -0.235f, 0.006f, 0.003f },
            {  0.155f, -0.115f,  0.165f, -0.175f,  0.145f, -0.230f, 0.006f, 0.003f },
            {  0.000f, -0.170f, -0.005f, -0.230f, -0.020f, -0.270f, 0.006f, 0.003f },
            { -0.230f, -0.085f, -0.200f, -0.160f, -0.185f, -0.215f, 0.005f, 0.003f },
            {  0.235f, -0.080f,  0.205f, -0.155f,  0.190f, -0.210f, 0.005f, 0.003f }
        };

        /// <summary>叶簇：x,y,半径。</summary>
        static readonly float[,] Clusters = new float[,]
        {
            { -0.230f, -0.085f, 0.050f }, { -0.165f, -0.150f, 0.046f }, { -0.255f, -0.155f, 0.042f },
            { -0.185f, -0.215f, 0.038f }, { -0.140f, -0.235f, 0.036f },
            {  0.235f, -0.080f, 0.050f }, {  0.170f, -0.145f, 0.046f }, {  0.260f, -0.150f, 0.042f },
            {  0.190f, -0.210f, 0.038f }, {  0.145f, -0.230f, 0.036f },
            { -0.020f, -0.270f, 0.042f }, { -0.060f, -0.190f, 0.040f },
            {  0.060f, -0.185f, 0.040f }, {  0.000f, -0.120f, 0.044f }
        };

        /// <summary>在给定矩形内绘制完整徽标（含圆形底牌）。</summary>
        public static void DrawMark(Graphics g, RectangleF r)
        {
            float s = Math.Min(r.Width, r.Height);
            if (s < 4f) return;

            GraphicsState st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            // 归一化坐标系：中心原点，半径 0.5
            g.TranslateTransform(r.X + r.Width / 2f, r.Y + r.Height / 2f);
            g.ScaleTransform(s, s);

            _inv = 1f / s;
            bool fine = s >= 36f;   // 小尺寸省掉细节，避免糊成一团

            if (_photo != null)
            {
                DrawPhoto(g);
                g.Restore(st);
                return;
            }

            DrawSky(g);

            using (var disk = Disk(0.5f))
            {
                g.SetClip(disk, CombineMode.Intersect);

                if (fine) DrawStarfield(g);
                DrawMoon(g, fine);
                DrawRing(g, false, fine);
                DrawTree(g, fine);
                DrawRing(g, true, fine);
                DrawStars(g, fine);

                g.ResetClip();
            }

            // 暗角 + 外圈描边
            using (var disk = Disk(0.5f))
            using (var vig = new PathGradientBrush(disk))
            {
                vig.CenterColor = Color.Transparent;
                vig.SurroundColors = new Color[] { Color.FromArgb(120, 0, 0, 0) };
                g.FillPath(vig, disk);
            }
            using (var disk = Disk(0.5f))
            using (var rim = new Pen(Color.FromArgb(80, 196, 178, 250), Math.Max(0.008f, 1f * _inv)))
                g.DrawPath(rim, disk);

            g.Restore(st);
        }

        /* ---------------- 外部图片徽标 ---------------- */

        static void DrawPhoto(Graphics g)
        {
            float W = _photo.Width, H = _photo.Height;

            // 取上部主体（底部 30% 是文字水印），按 cover 填充圆形底牌
            float srcH = H * 0.70f;
            float srcY = H * 0.02f;
            float scale = Math.Max(1f / W, 1f / srcH);
            float w = W * scale, h = srcH * scale;

            using (var disk = Disk(0.5f))
            {
                GraphicsState st = g.Save();
                g.SetClip(disk, CombineMode.Intersect);
                g.DrawImage(_photo,
                    new RectangleF(-w / 2f, -h / 2f + 0.02f, w, h),
                    new RectangleF(0f, srcY, W, srcH),
                    GraphicsUnit.Pixel);
                g.Restore(st);
            }

            using (var disk = Disk(0.5f))
            using (var rim = new Pen(Color.FromArgb(115, 208, 192, 255), Math.Max(0.010f, 1.2f * _inv)))
                g.DrawPath(rim, disk);
        }

        /* ---------------- 底牌 ---------------- */

        static void DrawSky(Graphics g)
        {
            using (var disk = Disk(0.5f))
            using (var bg = new LinearGradientBrush(new PointF(-0.45f, -0.55f), new PointF(0.4f, 0.55f), SkyTop, SkyBottom))
                g.FillPath(bg, disk);

            using (var disk = Disk(0.5f))
            using (var neb = new PathGradientBrush(disk))
            {
                neb.CenterPoint = new PointF(0.01f, -0.06f);
                neb.CenterColor = Nebula;
                neb.SurroundColors = new Color[] { Color.FromArgb(0, 14, 9, 26) };
                g.FillPath(neb, disk);
            }
        }

        static void DrawStarfield(Graphics g)
        {
            var brushes = new SolidBrush[]
            {
                new SolidBrush(Color.FromArgb(150, 226, 216, 255)),
                new SolidBrush(Color.FromArgb(90, 198, 186, 255))
            };
            try
            {
                uint seed = 0x9E3779B9u;
                for (int i = 0; i < 26; i++)
                {
                    float a = Rnd(ref seed) * (float)Math.PI * 2f;
                    float rad = 0.16f + Rnd(ref seed) * 0.31f;
                    float x = (float)Math.Cos(a) * rad;
                    float y = (float)Math.Sin(a) * rad * 0.92f - 0.02f;
                    float rr = 0.0035f + Rnd(ref seed) * 0.0045f;
                    g.FillEllipse(brushes[i % 2], x - rr, y - rr, rr * 2, rr * 2);
                }
            }
            finally { foreach (var b in brushes) b.Dispose(); }
        }

        /* ---------------- 月牙 ---------------- */

        static void DrawMoon(Graphics g, bool fine)
        {
            var c1 = new PointF(-0.085f, -0.020f);
            var c2 = new PointF(0.020f, -0.055f);

            if (fine)
            {
                using (var halo = Disk(0.33f, c1))
                using (var pg = new PathGradientBrush(halo))
                {
                    pg.CenterColor = Color.FromArgb(32, 150, 120, 240);
                    pg.SurroundColors = new Color[] { Color.FromArgb(0, 90, 70, 160) };
                    g.FillPath(pg, halo);
                }
            }

            using (var moon = Crescent(c1, 0.300f, c2, 0.262f))
            {
                if (moon == null) return;

                if (fine)
                {
                    // 外沿泛光
                    using (var p = new Pen(Color.FromArgb(30, 200, 178, 255), 0.05f)) g.DrawPath(p, moon);
                    using (var p = new Pen(Color.FromArgb(54, 220, 202, 255), 0.018f)) g.DrawPath(p, moon);
                }

                // 内缘亮、外缘沉，形成月牙的厚度
                using (var br = new LinearGradientBrush(new PointF(-0.20f, -0.10f), new PointF(0.03f, 0.02f), MoonLo, MoonHi))
                    g.FillPath(br, moon);

                if (fine)
                {
                    // 内缘一道细高光
                    using (var p = new Pen(Color.FromArgb(150, 255, 255, 255), 0.005f))
                        g.DrawPath(p, moon);
                }
            }
        }

        /* ---------------- 轨道 ---------------- */

        static void DrawRing(Graphics g, bool frontHalf, bool fine)
        {
            GraphicsState gs = g.Save();
            g.TranslateTransform(0.030f, 0.105f);
            g.RotateTransform(-16f);

            int alpha = frontHalf ? (fine ? 165 : 130) : (fine ? 105 : 85);
            using (var pen = new Pen(Color.FromArgb(alpha, RingCol), Math.Max(fine ? 0.006f : 0.009f, 0.9f * _inv)))
            {
                if (frontHalf) g.DrawArc(pen, -0.46f, -0.118f, 0.92f, 0.236f, 0f, 180f);
                else g.DrawEllipse(pen, -0.46f, -0.118f, 0.92f, 0.236f);
            }

            // 轨道上的光点（科技感的“卫星”）
            if (fine && frontHalf)
            {
                using (var b = new SolidBrush(Color.FromArgb(255, 255, 255, 250)))
                {
                    g.FillEllipse(b, 0.251f, 0.084f, 0.026f, 0.026f);   // 轨道上的光点
                    g.FillEllipse(b, -0.439f, -0.047f, 0.014f, 0.014f);
                }
            }

            g.Restore(gs);
        }

        /* ---------------- 树 ---------------- */

        static void DrawTree(Graphics g, bool fine)
        {
            if (!fine)
            {
                // 小尺寸：一团柔和的树冠 + 主干，靠剪影辨认
                using (var canopy = new GraphicsPath())
                {
                    canopy.AddEllipse(-0.270f, -0.230f, 0.540f, 0.290f);
                    canopy.AddEllipse(-0.200f, -0.300f, 0.400f, 0.220f);
                    using (var br = new LinearGradientBrush(new PointF(0f, -0.30f), new PointF(0f, 0.06f),
                        Color.FromArgb(178, 206, 188, 252), Color.FromArgb(150, 152, 126, 228)))
                        g.FillPath(br, canopy);
                }
            }

            // 根部向两侧张开一点，避免主干像根柱子
            using (var roots = new GraphicsPath())
            using (var rb = new SolidBrush(TrunkDark))
            {
                roots.AddPolygon(new PointF[]
                {
                    new PointF(-0.006f, 0.318f), new PointF(-0.086f, 0.384f),
                    new PointF(-0.062f, 0.394f), new PointF(0.004f, 0.386f)
                });
                roots.AddPolygon(new PointF[]
                {
                    new PointF(0.038f, 0.318f), new PointF(0.096f, 0.386f),
                    new PointF(0.074f, 0.396f), new PointF(0.030f, 0.386f)
                });
                g.FillPath(rb, roots);
            }

            // 主干：先画暗的一层，再叠亮的一层，做出圆柱受光
            for (int i = 0; i < 2; i++)
            {
                DrawBranch(g, i, 1.00f, TrunkDark, 0f);
                DrawBranch(g, i, 0.46f, TrunkLit, -0.005f);
            }

            for (int i = 2; i < Branches.GetLength(0); i++)
            {
                if (!fine && i > 9) break;      // 小尺寸只画主要枝
                DrawBranch(g, i, 1f, Branch, 0f);
            }

            DrawClusters(g, fine);
        }

        static void DrawBranch(Graphics g, int index, float k, Color color, float offsetX)
        {
            float x0 = Branches[index, 0], y0 = Branches[index, 1];
            float cx = Branches[index, 2], cy = Branches[index, 3];
            float x1 = Branches[index, 4], y1 = Branches[index, 5];
            float w0 = Branches[index, 6] * k, w1 = Branches[index, 7] * k;

            var pts = Quad(new PointF(x0 + offsetX, y0), new PointF(cx + offsetX, cy), new PointF(x1 + offsetX, y1), 18);
            TaperedFill(g, pts, w0, w1, color);
        }

        static void DrawClusters(Graphics g, bool fine)
        {
            if (!fine)
            {
                using (var b = new SolidBrush(Color.FromArgb(215, 232, 220, 255)))
                {
                    for (int i = 0; i < Clusters.GetLength(0); i++)
                    {
                        float r = Math.Max(Clusters[i, 2] * 0.75f, 1.5f * _inv);
                        g.FillEllipse(b, Clusters[i, 0] - r, Clusters[i, 1] - r, r * 2, r * 2);
                    }
                }
                return;
            }

            var palette = new Color[]
            {
                Color.FromArgb(238, 248, 244, 255),
                Color.FromArgb(222, 216, 200, 255),
                Color.FromArgb(200, 186, 162, 248),
                Color.FromArgb(235, 255, 255, 255)
            };
            var brushes = new SolidBrush[palette.Length];
            for (int i = 0; i < palette.Length; i++) brushes[i] = new SolidBrush(palette[i]);

            try
            {
                for (int c = 0; c < Clusters.GetLength(0); c++)
                {
                    float cx = Clusters[c, 0], cy = Clusters[c, 1], cr = Clusters[c, 2];

                    // 光晕
                    using (var halo = Disk(cr * 1.55f, new PointF(cx, cy)))
                    using (var pg = new PathGradientBrush(halo))
                    {
                        pg.CenterColor = Color.FromArgb(42, 176, 148, 252);
                        pg.SurroundColors = new Color[] { Color.FromArgb(0, 120, 100, 200) };
                        g.FillPath(pg, halo);
                    }

                    // 节点光叶
                    uint seed = (uint)(0x51ED27 + c * 7919);
                    int n = 10 + (int)(Rnd(ref seed) * 5f);
                    for (int k = 0; k < n; k++)
                    {
                        float a = Rnd(ref seed) * (float)Math.PI * 2f;
                        float d = Rnd(ref seed) * cr * 0.85f;
                        float px = cx + (float)Math.Cos(a) * d;
                        float py = cy + (float)Math.Sin(a) * d * 0.8f;
                        float pr = Math.Max(0.006f + Rnd(ref seed) * 0.007f, 0.62f * _inv);
                        g.FillEllipse(brushes[(c + k) % brushes.Length], px - pr, py - pr, pr * 2, pr * 2);
                    }
                }
            }
            finally { foreach (var b in brushes) b.Dispose(); }
        }

        /* ---------------- 星光 ---------------- */

        static void DrawStars(Graphics g, bool fine)
        {
            using (var star = Sparkle(0.020f, -0.400f, 0.062f, 0.020f))
            using (var glow = new Pen(Color.FromArgb(58, 224, 210, 255), 0.026f))
            using (var fill = new SolidBrush(Color.FromArgb(242, 255, 255, 255)))
            {
                g.DrawPath(glow, star);
                g.FillPath(fill, star);
            }

            if (!fine) return;

            // 叶间的小星光
            float[,] tiny = new float[,]
            {
                { -0.196f, -0.206f, 0.026f }, {  0.212f, -0.140f, 0.022f },
                {  0.010f, -0.286f, 0.018f }, { -0.252f, -0.062f, 0.016f }
            };
            using (var b = new SolidBrush(Color.FromArgb(205, 246, 240, 255)))
                for (int i = 0; i < tiny.GetLength(0); i++)
                    using (var sp = Sparkle(tiny[i, 0], tiny[i, 1], tiny[i, 2], tiny[i, 2] * 0.32f))
                        g.FillPath(b, sp);

            float[,] dots = new float[,]
            {
                { -0.212f, -0.336f, 0.008f }, {  0.238f, -0.286f, 0.007f },
                { -0.330f, -0.186f, 0.006f }, {  0.312f,  0.008f, 0.006f },
                { -0.396f,  0.132f, 0.005f }, {  0.196f,  0.214f, 0.005f },
                { -0.262f,  0.268f, 0.004f }, {  0.104f, -0.352f, 0.005f }
            };
            using (var b = new SolidBrush(Color.FromArgb(205, 226, 214, 255)))
                for (int i = 0; i < dots.GetLength(0); i++)
                    g.FillEllipse(b, dots[i, 0] - dots[i, 2], dots[i, 1] - dots[i, 2],
                        dots[i, 2] * 2, dots[i, 2] * 2);
        }

        /* ---------------- 几何辅助 ---------------- */

        static GraphicsPath Disk(float radius)
        {
            return Disk(radius, new PointF(0f, 0f));
        }

        static GraphicsPath Disk(float radius, PointF c)
        {
            var p = new GraphicsPath();
            p.AddEllipse(c.X - radius, c.Y - radius, radius * 2, radius * 2);
            return p;
        }

        /// <summary>把折线加粗成有起收笔宽度的带状（贝塞尔采样后调用）。</summary>
        static void TaperedFill(Graphics g, PointF[] pts, float w0, float w1, Color c)
        {
            int n = pts.Length;
            if (n < 2) return;

            // 至少 1.1px，否则缩到 32~48px 时枝干会被抗锯齿抹掉
            float min = 1.1f * _inv;
            w0 = Math.Max(w0, min);
            w1 = Math.Max(w1, min);

            var left = new PointF[n];
            var right = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                PointF prev = pts[Math.Max(0, i - 1)];
                PointF next = pts[Math.Min(n - 1, i + 1)];
                float dx = next.X - prev.X, dy = next.Y - prev.Y;
                float len = (float)Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-6f) { dx = 0f; dy = 1f; len = 1f; }
                float nx = -dy / len, ny = dx / len;
                float t = i / (float)(n - 1);
                float hw = (w0 + (w1 - w0) * t) * 0.5f;
                left[i] = new PointF(pts[i].X + nx * hw, pts[i].Y + ny * hw);
                right[i] = new PointF(pts[i].X - nx * hw, pts[i].Y - ny * hw);
            }

            using (var path = new GraphicsPath())
            using (var b = new SolidBrush(c))
            {
                path.AddLines(left);
                Array.Reverse(right);
                path.AddLines(right);
                path.CloseFigure();
                g.FillPath(b, path);
            }
        }

        static PointF[] Quad(PointF p0, PointF c, PointF p1, int n)
        {
            var pts = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)(n - 1), u = 1f - t;
                pts[i] = new PointF(u * u * p0.X + 2f * u * t * c.X + t * t * p1.X,
                                    u * u * p0.Y + 2f * u * t * c.Y + t * t * p1.Y);
            }
            return pts;
        }

        /// <summary>两圆相减得到的月牙：外弧取「在圆2之外」的那段，内弧取「在圆1之内」的那段。</summary>
        static GraphicsPath Crescent(PointF c1, float r1, PointF c2, float r2)
        {
            float dx = c2.X - c1.X, dy = c2.Y - c1.Y;
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            if (d <= Math.Abs(r1 - r2) || d >= r1 + r2) return null;

            float a = (d * d + r1 * r1 - r2 * r2) / (2 * d);
            float h = (float)Math.Sqrt(Math.Max(0f, r1 * r1 - a * a));
            float ux = dx / d, uy = dy / d;
            float mx = c1.X + a * ux, my = c1.Y + a * uy;

            PointF p1 = new PointF(mx - h * uy, my + h * ux);
            PointF p2 = new PointF(mx + h * uy, my - h * ux);

            float a1 = Angle(c1, p1), a2 = Angle(c1, p2);
            float b1 = Angle(c2, p1), b2 = Angle(c2, p2);

            float sweep1 = Norm(a2 - a1);
            if (!Outside(c1, r1, a1 + sweep1 / 2f, c2, r2)) sweep1 -= 360f;

            float sweep2 = Norm(b1 - b2);
            if (!Inside(c2, r2, b2 + sweep2 / 2f, c1, r1)) sweep2 -= 360f;

            var path = new GraphicsPath();
            path.AddArc(new RectangleF(c1.X - r1, c1.Y - r1, r1 * 2, r1 * 2), a1, sweep1);
            path.AddArc(new RectangleF(c2.X - r2, c2.Y - r2, r2 * 2, r2 * 2), b2, sweep2);
            path.CloseFigure();
            return path;
        }

        static float Angle(PointF c, PointF p)
        {
            return (float)(Math.Atan2(p.Y - c.Y, p.X - c.X) * 180.0 / Math.PI);
        }

        static float Norm(float deg)
        {
            while (deg < 0f) deg += 360f;
            while (deg >= 360f) deg -= 360f;
            return deg;
        }

        static bool Outside(PointF c, float r, float deg, PointF oc, float or)
        {
            double t = deg * Math.PI / 180.0;
            float x = c.X + (float)(Math.Cos(t) * r), y = c.Y + (float)(Math.Sin(t) * r);
            float dx = x - oc.X, dy = y - oc.Y;
            return dx * dx + dy * dy > or * or;
        }

        static bool Inside(PointF c, float r, float deg, PointF oc, float or)
        {
            return !Outside(c, r, deg, oc, or);
        }

        static GraphicsPath Sparkle(float cx, float cy, float r, float waist)
        {
            float w = waist * 0.32f;
            var pts = new PointF[]
            {
                new PointF(cx, cy - r), new PointF(cx + w, cy - w),
                new PointF(cx + r * 0.62f, cy), new PointF(cx + w, cy + w),
                new PointF(cx, cy + r), new PointF(cx - w, cy + w),
                new PointF(cx - r * 0.62f, cy), new PointF(cx - w, cy - w)
            };
            var p = new GraphicsPath();
            p.AddPolygon(pts);
            return p;
        }

        static float Rnd(ref uint seed)
        {
            seed = seed * 1664525u + 1013904223u;
            return (seed >> 8) / 16777216f;
        }
    }
}

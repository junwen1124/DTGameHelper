// 启动加载动画：无边框圆角小窗，Logo 呼吸 + 环形进度 + 阶段文案，走完淡出再进主界面。
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace GpxBg
{
    class SplashForm : Form
    {
        static readonly Color S_Bg1 = Color.FromArgb(10, 14, 22);
        static readonly Color S_Bg2 = Color.FromArgb(14, 22, 34);
        static readonly Color S_Line = Color.FromArgb(40, 54, 74);
        static readonly Color S_Fg = Color.FromArgb(232, 238, 247);
        static readonly Color S_Dim = Color.FromArgb(130, 146, 170);
        static readonly Color S_Accent = Color.FromArgb(34, 211, 238);
        static readonly Color S_Green = Color.FromArgb(74, 222, 128);

        static readonly string[] Phases = {
            "初始化优化引擎",
            "读取游戏库与配置",
            "检测硬件与运行状态",
            "载入深度优化方案",
            "准备就绪"
        };

        readonly Timer _t;
        readonly DateTime _t0 = DateTime.Now;
        float _s = 1f;
        float _pct;
        int _phase;
        bool _fading;
        DateTime _fadeAt;
        bool _done;

        /// <summary>淡出开始时触发，用来在主界面后面把窗显示出来。</summary>
        public event EventHandler Done;

        public SplashForm()
        {
            using (var g = CreateGraphics()) _s = g.DpiX / 96f;

            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size(S(430), S(268));
            Native.CenterOnPrimary(this);
            BackColor = S_Bg1;
            ShowInTaskbar = false;
            TopMost = true;
            Opacity = 0;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer, true);
            using (var p = Round(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height), S(16)))
                Region = new Region(p);

            _t = new Timer();
            _t.Interval = 16;
            _t.Tick += OnTick;
            _t.Start();
        }

        int S(int v) { return (int)Math.Round(v * _s); }

        /// <summary>让加载动画至少走满这个时长（毫秒），避免闪一下就没了。</summary>
        public int MinMs = 1700;

        void OnTick(object sender, EventArgs e)
        {
            double ms = (DateTime.Now - _t0).TotalMilliseconds;

            if (!_fading)
            {
                // 前 120ms 淡入
                double op = Math.Min(1.0, ms / 120.0);
                if (Math.Abs(Opacity - op) > 0.01) Opacity = op;

                // 进度：前 3 段按时间推进，最后停在 96% 等 MinMs
                double span = Math.Max(200.0, MinMs - 120.0);
                double p = Math.Min(0.96, ms / span);
                _pct = (float)(p * 100.0);
                _phase = Math.Min(Phases.Length - 1, (int)(p * Phases.Length));

                if (ms >= MinMs)
                {
                    _pct = 100;
                    _phase = Phases.Length - 1;
                    _fading = true;
                    _fadeAt = DateTime.Now;
                    if (!_done)
                    {
                        _done = true;
                        if (Done != null) Done(this, EventArgs.Empty);
                    }
                }
            }
            else
            {
                double fd = (DateTime.Now - _fadeAt).TotalMilliseconds;
                double op = 1.0 - fd / 260.0;
                if (op <= 0)
                {
                    _t.Stop();
                    Close();
                    return;
                }
                Opacity = op;
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var full = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
            using (var br = new LinearGradientBrush(full, S_Bg1, S_Bg2, 90f))
                g.FillRectangle(br, full);

            // Logo 背后的柔光
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(S(140), S(-10), S(150), S(150));
                using (var pg = new PathGradientBrush(path))
                {
                    pg.CenterColor = Color.FromArgb(46, S_Accent);
                    pg.SurroundColors = new Color[] { Color.FromArgb(0, S_Accent) };
                    g.FillPath(pg, path);
                }
            }

            int cx = ClientSize.Width / 2;
            int logoSize = S(78);
            double tms = (DateTime.Now - _t0).TotalMilliseconds;
            float pulse = 1f + (float)(Math.Sin(tms / 420.0) * 0.035);

            // 外圈：底环 + 旋转弧
            int ringR = S(58);
            var ring = new Rectangle(cx - ringR, S(30) - ringR + S(44), ringR * 2, ringR * 2);
            using (var pen = new Pen(Color.FromArgb(28, 40, 56), Math.Max(1.5f, S(2))))
                g.DrawEllipse(pen, ring);

            float angle = (float)((tms / 2.2) % 360.0);
            using (var pen = new Pen(S_Accent, Math.Max(2f, 2.4f * _s)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, ring, angle, 96f);
            }
            using (var pen = new Pen(Color.FromArgb(120, S_Green), Math.Max(1.5f, 1.8f * _s)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, ring, angle + 150f, 34f);
            }

            // Logo 呼吸
            int ls = (int)(logoSize * pulse);
            Logo.DrawMark(g, new RectangleF(cx - ls / 2f, S(42) + (logoSize - ls) / 2f, ls, ls));

            // 标题
            using (var f = new Font("Microsoft YaHei UI", 13.5f, FontStyle.Bold))
            using (var b = new SolidBrush(S_Fg))
            {
                string title = "DT 游戏助手";
                var sz = g.MeasureString(title, f);
                g.DrawString(title, f, b, cx - sz.Width / 2f, S(148));
            }
            using (var f = new Font("Segoe UI", 7f))
            using (var b = new SolidBrush(S_Dim))
            {
                string sub = "GAME PERFORMANCE BOOSTER";
                var sz = g.MeasureString(sub, f);
                g.DrawString(sub, f, b, cx - sz.Width / 2f, S(174));
            }

            // 进度条
            int barW = S(300), barH = S(5);
            var bar = new Rectangle(cx - barW / 2, S(200), barW, barH);
            using (var p = Round(bar, barH / 2))
            using (var b = new SolidBrush(Color.FromArgb(28, 38, 52)))
                g.FillPath(b, p);

            int fillW = (int)(barW * _pct / 100.0);
            if (fillW > barH)
            {
                var fr = new Rectangle(bar.X, bar.Y, fillW, barH);
                using (var p = Round(fr, barH / 2))
                using (var b = new LinearGradientBrush(fr, S_Accent, S_Green, 0f))
                    g.FillPath(b, p);

                // 进度头部的高光点
                using (var b = new SolidBrush(Color.FromArgb(210, 255, 255, 255)))
                    g.FillEllipse(b, fr.Right - barH / 2 - S(1), fr.Y, barH + S(2), barH);
            }

            // 阶段文案 + 百分比
            using (var f = new Font("Microsoft YaHei UI", 8.5f))
            using (var b = new SolidBrush(S_Dim))
                g.DrawString(Phases[_phase] + "…", f, b, bar.X, S(214));
            using (var f = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (var b = new SolidBrush(S_Accent))
            {
                string pt = ((int)_pct) + "%";
                var sz = g.MeasureString(pt, f);
                g.DrawString(pt, f, b, bar.Right - sz.Width, S(213));
            }

            // 底部说明
            using (var f = new Font("Microsoft YaHei UI", 7.5f))
            using (var b = new SolidBrush(Color.FromArgb(96, 110, 132)))
            {
                string tip = "系统级优化 · 不注入游戏 · 不上传任何数据";
                var sz = g.MeasureString(tip, f);
                g.DrawString(tip, f, b, cx - sz.Width / 2f, S(240));
            }

            using (var p = Round(new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1), S(16)))
            using (var pen = new Pen(S_Line))
                g.DrawPath(pen, p);
        }

        static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = Math.Max(2, radius * 2);
            if (d >= r.Width || d >= r.Height) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseAllFigures();
            return p;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_t != null) { _t.Stop(); _t.Dispose(); }
            base.OnFormClosed(e);
        }
    }
}

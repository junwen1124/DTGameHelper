// 游戏结束后的性能报告窗体：全自绘，展示游戏期间采集的硬件数据。
// 默认落在「帧率」页签，头部直接给出平均 FPS；优化明细不再逐条展示（见日志 data\bg.log）。
// 所有统计在构造时预计算一次，之后重绘/切页零重算，更快也更省内存。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace GpxBg
{
    class ReportForm : Form
    {
        readonly GameMonitor _m;
        readonly List<GameMonitor.Sample> _samples;   // 打开报告时拷贝一份快照，之后不随下次游戏清空
        readonly Icon _icon;                          // 游戏图标（从 exe 提取，可能为空）
        float _s = 1f;
        int _tab = 5;                                  // 默认落在「帧率」

        // 预计算缓存：构造时算一次，绘制阶段不再遍历样本
        readonly Stat[] _stats = new Stat[6];          // 0 CPU 1 GPU 2 内存 3 磁盘 4 网络 5 帧率
        Stat _netIn, _netOut;
        double _cpuT, _gpuT, _vramPeak, _ramAvgMB, _ramTotal, _diskRPeak, _diskWPeak;
        readonly float[][] _series = new float[6][];

        Rectangle _rClose;
        readonly Rectangle[] _rTab = new Rectangle[6];
        readonly Rectangle[] _rCard = new Rectangle[3];
        Rectangle _rChartCard, _rPlot;

        readonly Font _fTitle, _fSub, _fCard, _fVal, _fSmall, _fBody, _fFps;

        static readonly Color Bg = Color.FromArgb(11, 15, 23);
        static readonly Color Card = Color.FromArgb(18, 26, 38);
        static readonly Color Card2 = Color.FromArgb(25, 34, 49);
        static readonly Color Line = Color.FromArgb(38, 50, 68);
        static readonly Color Fg = Color.FromArgb(232, 236, 244);
        static readonly Color Dim = Color.FromArgb(126, 138, 160);
        static readonly Color Accent = Color.FromArgb(34, 211, 238);
        static readonly Color Green = Color.FromArgb(74, 222, 128);
        static readonly Color Orange = Color.FromArgb(251, 146, 60);
        static readonly Color Violet = Color.FromArgb(167, 139, 250);

        static readonly string[] TabNames = { "CPU", "GPU", "内存", "磁盘", "网络", "帧率" };
        static readonly Color[] TabColor = { Accent, Green, Orange, Accent, Green, Violet };

        bool _drag;
        Point _down;
        Rectangle _hot;

        public ReportForm(GameMonitor m)
        {
            _m = m;
            _samples = new List<GameMonitor.Sample>(m.Samples);

            try
            {
                if (!string.IsNullOrEmpty(_m.ExePath) && File.Exists(_m.ExePath))
                    _icon = Icon.ExtractAssociatedIcon(_m.ExePath);
            }
            catch { }

            Text = "性能报告";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = true;
            BackColor = Bg;
            KeyPreview = true;

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            using (var g = CreateGraphics()) _s = g.DpiX / 96f;
            ClientSize = new Size(S(860), S(580));
            Native.CenterOnPrimary(this);
            using (var p = Round(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height), S(14)))
                Region = new Region(p);

            _fTitle = new Font("Microsoft YaHei", 12.5f, FontStyle.Bold);
            _fSub = new Font("Microsoft YaHei", 8.5f);
            _fCard = new Font("Microsoft YaHei", 9f, FontStyle.Bold);
            _fVal = new Font("Segoe UI", 11f, FontStyle.Bold);
            _fSmall = new Font("Microsoft YaHei", 7.5f);
            _fBody = new Font("Microsoft YaHei", 9.5f);
            _fFps = new Font("Segoe UI", 22f, FontStyle.Bold);

            Precompute();
            BuildLayout();
        }

        int S(int v) { return (int)Math.Round(v * _s); }

        /* ---------- 绘制辅助（与主界面同一套风格） ---------- */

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

        static void FillRound(Graphics g, Rectangle r, int radius, Color c)
        {
            using (var p = Round(r, radius))
            using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        static void Stroke(Graphics g, Rectangle r, int radius, Color c)
        {
            using (var p = Round(r, radius))
            using (var pen = new Pen(c)) g.DrawPath(pen, p);
        }

        static void Txt(Graphics g, string s, Font f, Color c, int x, int y)
        {
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y);
        }

        static void Txt(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y);
        }

        void BuildLayout()
        {
            int W = ClientSize.Width;
            _rClose = new Rectangle(W - S(44), S(18), S(24), S(24));

            int cw = (W - S(48) - S(26)) / 3;
            for (int i = 0; i < 3; i++)
                _rCard[i] = new Rectangle(S(24) + i * (cw + S(13)), S(92), cw, S(140));

            for (int i = 0; i < 6; i++)
                _rTab[i] = new Rectangle(S(24) + i * S(82), S(278), S(74), S(26));

            _rChartCard = new Rectangle(S(24), S(312), W - S(48), S(204));
            _rPlot = new Rectangle(_rChartCard.X + S(18), _rChartCard.Y + S(42),
                _rChartCard.Width - S(36), _rChartCard.Height - S(74));
        }

        /* ---------- 统计（构造时一次性算好） ---------- */

        class Stat { public double Avg, Max, Min; }

        Stat StatOf(Func<GameMonitor.Sample, double> f)
        {
            var st = new Stat();
            int n = 0;
            foreach (var s in _samples)
            {
                double v = f(s);
                n++;
                st.Avg += v;
                if (n == 1 || v > st.Max) st.Max = v;
                if (n == 1 || v < st.Min) st.Min = v;
            }
            if (n > 0) st.Avg /= n;
            else { st.Avg = st.Max = st.Min = 0; }
            return st;
        }

        double PeakOf(Func<GameMonitor.Sample, double> f)
        {
            double m = -1;
            foreach (var s in _samples) { double v = f(s); if (v > m) m = v; }
            return m;
        }

        float[] SeriesOf(Func<GameMonitor.Sample, double> f)
        {
            var list = new List<float>(_samples.Count);
            foreach (var s in _samples) list.Add((float)f(s));
            return list.ToArray();
        }

        void Precompute()
        {
            Func<GameMonitor.Sample, double>[] sel =
            {
                s => s.Cpu, s => s.Gpu, s => s.Ram,
                s => s.DiskR + s.DiskW, s => (s.NetRx + s.NetTx) / 1024.0, s => s.Fps
            };
            for (int i = 0; i < 6; i++)
            {
                _stats[i] = StatOf(sel[i]);
                _series[i] = SeriesOf(sel[i]);
            }
            _netIn = StatOf(s => s.NetRx);
            _netOut = StatOf(s => s.NetTx);
            _cpuT = PeakOf(s => s.CpuTemp);
            _gpuT = PeakOf(s => s.GpuTemp);
            _vramPeak = PeakOf(s => s.Vram);
            _ramAvgMB = StatOf(s => s.RamMB).Avg;
            _ramTotal = PeakOf(s => s.RamTotalMB);
            _diskRPeak = PeakOf(s => s.DiskR);
            _diskWPeak = PeakOf(s => s.DiskW);
        }

        string Duration()
        {
            TimeSpan d = _m.EndTime - _m.StartTime;
            if (d.TotalSeconds < 0) d = TimeSpan.Zero;
            if (d.TotalHours >= 1) return string.Format("{0} 小时 {1} 分", (int)d.TotalHours, d.Minutes);
            if (d.TotalMinutes >= 1) return string.Format("{0} 分钟", (int)Math.Round(d.TotalMinutes));
            return string.Format("{0} 秒", (int)d.TotalSeconds);
        }

        static string TempText(double v) { return v > 0 ? v.ToString("0") + "℃" : "--"; }

        static string VramText(double mb) { return mb > 0 ? (mb / 1024.0).ToString("0.0") + " GB" : "--"; }

        /* ---------- 绘制 ---------- */

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;   // ClearType 亚像素 + 网格拟合：细笔画（Regular 正文）不发虚，边缘锐利
            g.Clear(Bg);

            Stat cpu = _stats[0], gpu = _stats[1], ram = _stats[2], fps = _stats[5];

            // 头部：游戏图标 + 标题
            Rectangle ir = new Rectangle(S(24), S(10), S(44), S(44));
            if (_icon != null)
            {
                // 按图标原始尺寸绘制、居中放在占位框内，不做任何缩放，
                // 避免 DrawIcon(Icon, Rectangle) 把图标拉伸/缩小后发虚。
                int iw = _icon.Width, ih = _icon.Height;
                g.DrawIcon(_icon, ir.X + (ir.Width - iw) / 2, ir.Y + (ir.Height - ih) / 2);
            }
            else
            {
                FillRound(g, ir, S(10), Card2);
                Stroke(g, ir, S(10), Accent);
                string c = string.IsNullOrEmpty(_m.Name) ? "?" : _m.Name.Substring(0, 1).ToUpperInvariant();
                var sz0 = g.MeasureString(c, _fTitle);
                Txt(g, c, _fTitle, Accent, ir.X + (ir.Width - (int)sz0.Width) / 2, ir.Y + (ir.Height - (int)sz0.Height) / 2);
            }
            Txt(g, "游戏结束 · 性能报告", _fTitle, Fg, S(80), S(12));
            Txt(g, _m.Name + "（" + _m.Exe + "）", _fSub, Fg, S(80), S(42));
            Txt(g, "开始 " + _m.StartTime.ToString("MM-dd HH:mm:ss")
                + "　结束 " + _m.EndTime.ToString("HH:mm:ss")
                + "　记录时长 " + Duration()
                + "　采样 " + _samples.Count + " 次",
                _fSmall, Dim, S(24), S(66));

            // 头部右侧：平均 FPS 大字，第一眼就看到
            int fx = _rClose.X - S(160);
            Txt(g, "平均 FPS", _fSmall, Dim, fx, S(10));
            string fv = fps.Avg > 0 ? fps.Avg.ToString("0") : "--";
            var fsz = g.MeasureString(fv, _fFps);
            Txt(g, fv, _fFps, fps.Avg > 0 ? Accent : Dim, fx + S(60) - (int)fsz.Width, S(24));
            Txt(g, "FPS", _fSmall, fps.Avg > 0 ? Accent : Dim, fx + S(64), S(44));

            bool hotClose = _rClose.Contains(PointToClient(Cursor.Position));
            Txt(g, "×", _fBody, hotClose ? Fg : Dim, _rClose.X + S(6), _rClose.Y + S(2));

            // 三张圆环卡
            RingCard(g, _rCard[0], "处理器", cpu.Avg, Accent,
                new string[] { "峰值 " + cpu.Max.ToString("0") + "%", "温度峰值 " + TempText(_cpuT) });
            RingCard(g, _rCard[1], "显卡", gpu.Avg, Green,
                new string[] { "峰值 " + gpu.Max.ToString("0") + "%", "温度峰值 " + TempText(_gpuT),
                               "显存峰值 " + VramText(_vramPeak) });
            RingCard(g, _rCard[2], "内存", ram.Avg, Orange,
                new string[] { "峰值 " + ram.Max.ToString("0") + "%",
                               _ramTotal > 0 ? "总量 " + (_ramTotal / 1024.0).ToString("0.0") + " GB" : "总量 --",
                               _ramAvgMB > 0 ? "平均已用 " + (_ramAvgMB / 1024.0).ToString("0.0") + " GB" : "平均已用 --" });

            // 磁盘 / 网络峰值
            Txt(g, "磁盘峰值  读 " + _diskRPeak.ToString("0.0") + " MB/s · 写 "
                + _diskWPeak.ToString("0.0") + " MB/s"
                + "　　网络峰值  ↓ " + (_netIn.Max / 1024.0).ToString("0.0") + " MB/s · ↑ "
                + (_netOut.Max / 1024.0).ToString("0.0") + " MB/s",
                _fSmall, Dim, S(24), S(240));

            // 曲线页签
            for (int i = 0; i < 6; i++)
            {
                Rectangle r = _rTab[i];
                bool on = i == _tab;
                bool hot = !on && r.Contains(PointToClient(Cursor.Position));
                FillRound(g, r, S(7), on ? Color.FromArgb(19, 42, 54) : (hot ? Card2 : Card));
                Stroke(g, r, S(7), on ? TabColor[i] : Line);
                var sz = g.MeasureString(TabNames[i], _fBody);
                Txt(g, TabNames[i], _fBody, on ? TabColor[i] : (hot ? Fg : Dim),
                    r.X + (r.Width - (int)sz.Width) / 2, r.Y + S(4));
            }

            DrawChart(g);

            // 明细不再逐条展示，引导用户看日志
            Txt(g, "本次优化明细见日志：data\\bg.log", _fSmall, Dim, S(24), S(522));
            Txt(g, "每 2 秒采样一次 · 零注入：帧率由 DWM 合成统计估算，窗口化 / 无边框下更准确 · 数据只保存在内存中",
                _fSmall, Color.FromArgb(96, 108, 128), S(24), S(542));
        }

        void RingCard(Graphics g, Rectangle r, string title, double avg, Color c, string[] extras)
        {
            FillRound(g, r, S(12), Card);
            Stroke(g, r, S(12), Line);
            Txt(g, title, _fCard, Dim, r.X + S(16), r.Y + S(10));

            Rectangle ring = new Rectangle(r.X + S(16), r.Y + S(38), S(80), S(80));
            float sweep = (float)(360 * Math.Max(0, Math.Min(1, avg)) / 100);
            using (var p = new Pen(Line, S(8))) g.DrawArc(p, ring, -90, 360);
            using (var p = new Pen(c, S(8)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawArc(p, ring, -90, sweep);
            }
            string pct = avg.ToString("0") + "%";
            var sz = g.MeasureString(pct, _fVal);
            Txt(g, pct, _fVal, Fg, ring.X + (ring.Width - (int)sz.Width) / 2,
                ring.Y + (ring.Height - (int)sz.Height) / 2);
            Txt(g, "平均占用", _fSmall, Dim, r.X + S(16), ring.Bottom + S(4));

            int ey = ring.Y + S(10);
            foreach (string e in extras)
            {
                Txt(g, e, _fSmall, Dim, r.X + S(116), ey);
                ey += S(26);
            }
        }

        /* ---------- 变化曲线 ---------- */

        void DrawChart(Graphics g)
        {
            FillRound(g, _rChartCard, S(12), Card);
            Stroke(g, _rChartCard, S(12), Line);

            bool pct = _tab < 3;
            string unit = pct ? "%" : (_tab == 5 ? " FPS" : " MB/s");

            float[] data = _series[_tab];
            Stat st = _stats[_tab];

            Txt(g, TabNames[_tab] + " 变化曲线", _fCard, Fg, _rChartCard.X + S(18), _rChartCard.Y + S(10));
            DrawStatLegend(g, st, unit);

            Rectangle plot = _rPlot;
            using (var pen = new Pen(Color.FromArgb(30, 40, 55)))
            {
                for (int i = 1; i < 4; i++)
                {
                    int y = plot.Y + plot.Height * i / 4;
                    g.DrawLine(pen, plot.X, y, plot.Right, y);
                }
            }

            double maxY = 100;
            if (!pct)
            {
                maxY = 1;
                foreach (float v in data) if (v > maxY) maxY = v;
                maxY *= 1.15;
            }
            Txt(g, "0", _fSmall, Dim, plot.X, plot.Bottom - S(16));
            Txt(g, maxY.ToString("0") + unit, _fSmall, Dim, plot.X, plot.Y - S(16));
            Txt(g, (maxY / 2).ToString("0") + unit, _fSmall, Dim, plot.X, plot.Y + plot.Height / 2 - S(8));

            if (data.Length < 2)
            {
                Txt(g, "采样太短，没有画出曲线", _fSmall, Dim, plot.X + S(10), plot.Y + plot.Height / 2);
                return;
            }

            var pts = new PointF[data.Length];
            for (int i = 0; i < data.Length; i++)
            {
                float v = data[i];
                if (v < 0) v = 0;
                pts[i] = new PointF(plot.X + (float)plot.Width * i / (data.Length - 1),
                    plot.Bottom - (float)(plot.Height * Math.Min(1, v / maxY)));
            }

            // 曲线下方的渐变填充，读起来更直观
            Color cc = TabColor[_tab];
            using (var gp = new GraphicsPath())
            {
                gp.AddLines(pts);
                gp.AddLine(pts[pts.Length - 1].X, plot.Bottom, pts[0].X, plot.Bottom);
                gp.CloseFigure();
                using (var br = new LinearGradientBrush(
                    new Rectangle(plot.X, plot.Y, plot.Width, plot.Height),
                    Color.FromArgb(70, cc), Color.FromArgb(12, cc), LinearGradientMode.Vertical))
                    g.FillPath(br, gp);
            }

            using (var pen = new Pen(cc, 2f))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, pts);
            }

            // 最高 / 平均 / 最低三条参考线
            float yMax = YOf(plot, st.Max, maxY);
            float yAvg = YOf(plot, st.Avg, maxY);
            float yMin = YOf(plot, st.Min, maxY);
            bool near = Math.Abs(yMax - yMin) < S(14);
            RefLine(g, plot, yMax, Orange, "最高 " + st.Max.ToString("0.#") + unit, true);
            RefLine(g, plot, yAvg, Accent, "平均 " + st.Avg.ToString("0.#") + unit, false);
            RefLine(g, plot, yMin, Green, "最低 " + st.Min.ToString("0.#") + unit, !near);

            string period = _m.StartTime.ToString("HH:mm") + " ~ " + _m.EndTime.ToString("HH:mm") + " · 每 2 秒 1 次";
            var sz2 = g.MeasureString(period, _fSmall);
            Txt(g, period, _fSmall, Dim, _rChartCard.Right - (int)sz2.Width - S(18), plot.Bottom + S(8));
        }

        float YOf(Rectangle plot, double v, double maxY)
        {
            if (v < 0) v = 0;
            return plot.Bottom - (float)(plot.Height * Math.Min(1, v / maxY));
        }

        /// <summary>画一条水平参考线，并在右端标注数值（labelAbove=false 时标在线下方）。</summary>
        void RefLine(Graphics g, Rectangle plot, float y, Color c, string label, bool labelAbove)
        {
            using (var pen = new Pen(Color.FromArgb(150, c), 1f))
            {
                pen.DashStyle = DashStyle.Dash;
                g.DrawLine(pen, plot.X, y, plot.Right, y);
            }
            var sz = g.MeasureString(label, _fSmall);
            float ly = labelAbove ? y - sz.Height + S(2) : y + S(2);
            if (ly < plot.Y) ly = plot.Y;
            if (ly + sz.Height > plot.Bottom) ly = plot.Bottom - sz.Height;
            Txt(g, label, _fSmall, c, plot.Right - sz.Width - S(2), ly);
        }

        /// <summary>图表右上角的最大 / 平均 / 最低彩色图例，与参考线颜色一一对应。</summary>
        void DrawStatLegend(Graphics g, Stat st, string unit)
        {
            string[] texts =
            {
                "最低 " + st.Min.ToString("0.#") + unit,
                "平均 " + st.Avg.ToString("0.#") + unit,
                "最大 " + st.Max.ToString("0.#") + unit
            };
            Color[] colors = { Green, Accent, Orange };
            float x = _rChartCard.Right - S(18);
            float y = _rChartCard.Y + S(14);
            for (int i = texts.Length - 1; i >= 0; i--)
            {
                var sz = g.MeasureString(texts[i], _fSmall);
                x -= sz.Width;
                Txt(g, texts[i], _fSmall, colors[i], x, y);
                x -= S(10);
            }
        }

        /* ---------- 交互 ---------- */

        Rectangle Hit(Point p)
        {
            if (_rClose.Contains(p)) return _rClose;
            for (int i = 0; i < 6; i++) if (_rTab[i].Contains(p)) return _rTab[i];
            return Rectangle.Empty;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _down = e.Location;
                if (e.Y < S(84)) _drag = true;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_drag && e.Button == MouseButtons.Left)
            {
                Left += e.X - _down.X;
                Top += e.Y - _down.Y;
            }
            else
            {
                Rectangle h = Hit(e.Location);
                if (h != _hot) { _hot = h; Invalidate(); }
                Cursor = h.IsEmpty ? Cursors.Default : Cursors.Hand;
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _drag = false;
            Rectangle r = Hit(e.Location);
            if (r == _rClose) { Close(); return; }
            for (int i = 0; i < 6; i++)
                if (r == _rTab[i] && _tab != i) { _tab = i; Invalidate(); }
            base.OnMouseUp(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _fTitle.Dispose(); _fSub.Dispose(); _fCard.Dispose();
            _fVal.Dispose(); _fSmall.Dispose(); _fBody.Dispose(); _fFps.Dispose();
            if (_icon != null) _icon.Dispose();
            base.OnFormClosed(e);
        }
    }
}

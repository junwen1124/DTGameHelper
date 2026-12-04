// DT 游戏助手主界面：全自绘（只有一个输入框是子控件），四页：概览 / 优化 / 游戏库 / 设置。
// 交互反馈：按钮按下内缩、点击白色闪光、轻微横向抖动。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace GpxBg
{
    class MainForm : Form
    {
        /* ---------------- 配色 ---------------- */
        static readonly Color Bg = Color.FromArgb(11, 15, 23);
        static readonly Color Card = Color.FromArgb(18, 26, 38);
        static readonly Color Card2 = Color.FromArgb(25, 34, 49);
        static readonly Color Line = Color.FromArgb(38, 50, 68);
        static readonly Color Fg = Color.FromArgb(232, 236, 244);
        static readonly Color Dim = Color.FromArgb(126, 138, 160);
        static readonly Color Accent = Color.FromArgb(34, 211, 238);
        static readonly Color Green = Color.FromArgb(74, 222, 128);
        static readonly Color Orange = Color.FromArgb(251, 146, 60);
        static readonly Color Red = Color.FromArgb(248, 113, 113);

        static readonly string[] OptKeys = { "priority", "closebg", "memtrim", "wallpaper", "xboxlive", "wsearch", "dns", "clipboard", "nvdrs" };
        static readonly string[] OptTitles = {
            "调整游戏进程优先级", "关闭影响流畅性的后台进程", "释放电脑内存", "关闭 Wallpaper Engine",
            "停止 Xbox Live 身份验证服务", "停止 Windows Search 服务", "清理 DNS 缓存", "清理剪贴板内容",
            "NVIDIA 驱动优化"
        };
        static readonly string[] OptDescs = {
            "游戏进程提到 AboveNormal，优先拿到 CPU 时间",
            "只清理长时间没用的无效后台（无窗口、吃内存）；常用软件不碰",
            "回收其他进程的闲置物理内存，腾给游戏（无需还原）",
            "关掉动态壁纸，省下 GPU 与显存；还原时自动重开",
            "停止 XblAuthManager；会影响 Xbox/Game Pass 登录，还原时自动恢复",
            "暂停 WSearch 索引，还原时自动恢复",
            "清空 DNS 解析缓存，联机进服更干净（无需还原）",
            "清空剪贴板图文，会丢失当前复制的内容且无法找回（默认不勾）",
            "关垂直同步、最高性能、禁显存回退等 11 项驱动设置，按原值写回"
        };
        static readonly string[] TabNames = { "概览", "优化", "游戏库", "工具", "设置" };

        readonly TrayApp _app;
        float _s = 1f;
        int _page;

        readonly Font _fTitle, _fSub, _fCardTitle, _fVal, _fSmall, _fBody, _fBtn, _fRow, _fStat;

        /* ---------------- 布局矩形 ---------------- */
        Rectangle _rHeader, _rClose, _rMin;
        Rectangle _rRisk;
        readonly Rectangle[] _rTabs = new Rectangle[5];
        Rectangle _rStatus, _rHud, _rAuto;
        readonly Rectangle[] _rCards = new Rectangle[5];
        Rectangle _rChart;
        readonly Rectangle[] _rOpts = new Rectangle[OptKeys.Length];
        Rectangle _rTrim, _rExtreme, _rAddGame, _rScan;
        int _gameScroll;   // 游戏库列表滚动偏移
        readonly Rectangle[] _rGameRow = new Rectangle[8];
        readonly Rectangle[,] _rGameBtn = new Rectangle[8, 3];
        readonly Rectangle[] _rSetRow = new Rectangle[8];
        Rectangle _rSetHud, _rSetAuto, _rSetHotkey, _rOpTrack, _rResetPos, _rCloseMode;
        Rectangle _rLog, _rDir, _rRestore, _rNow, _rApply;

        /* ---------------- 关闭确认浮层 ---------------- */
        Rectangle _rCloseCard, _rCloseMin, _rCloseExit, _rCloseChk;
        bool _closeAsk, _closeRemember;

        /* ---------------- 数据 ---------------- */
        double _cpu, _gpu, _ramPct, _diskR, _diskW, _netRx, _netTx, _vram;
        int _ramUsedMB, _ramTotalMB;
        readonly float[] _hCpu = new float[60];
        readonly float[] _hGpu = new float[60];
        readonly float[] _hRam = new float[60];
        int _hIdx;
        readonly bool[] _running = new bool[8];

        readonly bool[] _opt = new bool[OptKeys.Length];
        bool _trimOn, _extreme;
        bool _nvOk;                     // 本机能不能用 NVAPI（没有 N 卡就置灰提示）
        string _nvErr = "";

        /* ---------------- 深度优化页 ---------------- */
        int _optTab;                                    // 0 深度优化 / 1 游戏加速
        int _twGroup;                                   // 当前分类
        int _twScroll;                                  // 列表滚动行
        readonly HashSet<string> _twSel = new HashSet<string>();
        readonly Dictionary<string, bool> _twApplied = new Dictionary<string, bool>();
        DateTime _twAt = DateTime.MinValue;
        readonly List<Tweak> _twView = new List<Tweak>();
        readonly Rectangle[] _rOptTab = new Rectangle[2];
        readonly Rectangle[] _rStat = new Rectangle[3];
        readonly Rectangle[] _rPreset = new Rectangle[3];
        readonly Rectangle[,] _rPresetBtn = new Rectangle[3, 2];
        readonly Rectangle[] _rGroupTab = new Rectangle[6];
        readonly Rectangle[] _rTw = new Rectangle[10];
        Rectangle _rTwApply, _rTwRevert;

        /* ---------------- 工具页（显卡伪装） ---------------- */
        int _gpuPick;                                   // 当前选中的伪装型号
        string _gpuName = "--";
        string _gpuDriver = "";
        bool _gpuMasked;
        DateTime _gpuAt = DateTime.MinValue;
        Rectangle _rGpuCard, _rGpuTarget, _rGpuApply, _rGpuRevert, _rGpuCustom;
        readonly Rectangle[] _rGpuItem = new Rectangle[8];
        TextBox _gpuBox;
        bool _gpuCustomOn;
        readonly HashSet<string> _runNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /* ---------------- 电源计划下拉 ---------------- */
        bool _planOpen;
        Rectangle _rPlanBtn;
        readonly Rectangle[] _rPlanItem = new Rectangle[12];
        readonly List<PowerPlan> _plans = new List<PowerPlan>();

        /* ---------------- NVIDIA 详情浮层 ---------------- */
        Rectangle _rNvTip;

        string _hint = "";
        DateTime _hintAt = DateTime.MinValue;

        readonly System.Windows.Forms.Timer _t;
        System.Windows.Forms.Timer _anim;

        // 交互状态
        const int FlashMs = 160, PopMs = 130;
        Rectangle _hot, _pressed, _flashRect, _popRect;
        long _flashAt, _popAt;
        Point _down;
        bool _drag, _moved, _opDrag;
        bool _hand;
        string _twViewKey;
        int _dragX, _dragY;

        public MainForm(TrayApp app)
        {
            _app = app;
            using (var g = CreateGraphics()) _s = g.DpiX / 96f;

            _fTitle = new Font("Microsoft YaHei", 12.5f, FontStyle.Bold);
            _fSub = new Font("Microsoft YaHei", 8f);
            _fCardTitle = new Font("Microsoft YaHei", 9f, FontStyle.Bold);
            _fVal = new Font("Segoe UI", 18.5f, FontStyle.Bold);
            _fSmall = new Font("Microsoft YaHei", 8f);
            _fBody = new Font("Microsoft YaHei", 9.5f);
            _fBtn = new Font("Microsoft YaHei", 9.5f, FontStyle.Bold);
            _fRow = new Font("Microsoft YaHei", 10f);
            _fStat = new Font("Segoe UI", 15f, FontStyle.Bold);

            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size(S(860), S(620));
            Native.CenterOnPrimary(this);
            BackColor = Bg;
            Text = "DT 游戏助手";
            ShowInTaskbar = true;
            KeyPreview = true;
            try
            {
                using (var st = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"))
                    if (st != null) Icon = new Icon(st);
            }
            catch { }
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            using (var p = Round(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height), S(14)))
                Region = new Region(p);

            BuildLayout();

            _gpuBox = new TextBox();
            _gpuBox.BorderStyle = BorderStyle.FixedSingle;
            _gpuBox.BackColor = Card2;
            _gpuBox.ForeColor = Fg;
            _gpuBox.Font = _fBody;
            _gpuBox.MaxLength = 48;
            _gpuBox.Bounds = _rGpuCustom;
            _gpuBox.Visible = false;
            _gpuBox.TextChanged += delegate
            {
                _gpuCustomOn = _gpuBox.Text.Trim().Length > 0;
                Invalidate();
            };
            Controls.Add(_gpuBox);

            // 只默认开启“不改系统设置、无需还原”的项；
            // 停服务 / 关壁纸 / 清剪贴板这类会打扰日常使用的，必须客户自己勾。
            bool freshCfg = app.Cfg.optimize.Count == 0;
            _nvOk = NvDrs.Ready(out _nvErr);
            if (!_nvOk && string.IsNullOrEmpty(_nvErr)) _nvErr = "未检测到 NVIDIA 驱动，这一项不可用";
            for (int i = 0; i < OptKeys.Length; i++)
            {
                bool on;
                switch (OptKeys[i])
                {
                    case "closebg":
                        on = HasOpt("closebg") || freshCfg;
                        break;
                    case "wallpaper":
                    case "xboxlive":
                    case "wsearch":
                    case "clipboard":
                    case "nvdrs":
                        on = HasOpt(OptKeys[i]);
                        break;
                    default:
                        on = HasOpt(OptKeys[i]) || freshCfg;
                        break;
                }
                _opt[i] = on;
            }
            _trimOn = app.Cfg.trimOnGame;
            _extreme = HasOpt("extreme");

            _t = new System.Windows.Forms.Timer();
            _t.Interval = 1000;
            _t.Tick += delegate { Sample(); };
            _t.Start();

            Load += delegate
            {
                Pdh.InitExtended();
                Sample();
                var trimOnce = new System.Windows.Forms.Timer();
                trimOnce.Interval = 2500;
                trimOnce.Tick += delegate
                {
                    trimOnce.Stop();
                    trimOnce.Dispose();
                    Native.TrimSelf();
                };
                trimOnce.Start();
            };
        }

        int S(int v) { return (int)Math.Round(v * _s); }

        /* ---------------- 布局 ---------------- */

        void BuildLayout()
        {
            int W = ClientSize.Width;
            _rHeader = new Rectangle(0, 0, W, S(62));
            _rClose = new Rectangle(W - S(44), S(18), S(24), S(24));
            _rMin = new Rectangle(W - S(76), S(18), S(24), S(24));

            for (int i = 0; i < 5; i++)
                _rTabs[i] = new Rectangle(S(24) + i * S(104), S(68), S(96), S(32));

            // 概览
            _rStatus = new Rectangle(S(24), S(106), W - S(48), S(50));
            _rAuto = new Rectangle(_rStatus.Right - S(18) - S(88), _rStatus.Y + S(11), S(88), S(28));
            _rHud = new Rectangle(_rAuto.X - S(10) - S(76), _rStatus.Y + S(11), S(76), S(28));

            int cw = S(152), ch = S(104), gap = S(13), x0 = S(24), cy = S(184);
            for (int i = 0; i < 5; i++) _rCards[i] = new Rectangle(x0 + i * (cw + gap), cy, cw, ch);
            _rChart = new Rectangle(S(24), S(298), W - S(48), S(184));

            // 优化 - 子页签
            _rOptTab[0] = new Rectangle(S(24), S(100), S(88), S(26));
            _rOptTab[1] = new Rectangle(S(118), S(100), S(88), S(26));

            // 优化 - 深度优化：统计 / 档位 / 分类 / 列表 / 底栏
            int sw = (W - S(48) - S(20)) / 3;
            for (int i = 0; i < 3; i++) _rStat[i] = new Rectangle(S(24) + i * (sw + S(10)), S(132), sw, S(42));
            for (int i = 0; i < 3; i++)
            {
                _rPreset[i] = new Rectangle(S(24) + i * (sw + S(10)), S(180), sw, S(54));
                _rPresetBtn[i, 0] = new Rectangle(_rPreset[i].X + S(12), _rPreset[i].Y + S(28), S(84), S(22));
                _rPresetBtn[i, 1] = new Rectangle(_rPresetBtn[i, 0].Right + S(6), _rPreset[i].Y + S(28), S(52), S(22));
            }
            for (int i = 0; i < 6; i++)
            {
                int gw = S(74);
                _rGroupTab[i] = new Rectangle(S(24) + i * (gw + S(6)), S(240), gw, S(24));
            }
            for (int i = 0; i < 10; i++)
            {
                int col = i % 2, row = i / 2;
                _rTw[i] = new Rectangle(col == 0 ? S(24) : S(442), S(268) + row * S(47), S(394), S(43));
            }
            _rTwApply = new Rectangle(W - S(24) - S(112), S(508), S(112), S(32));
            _rTwRevert = new Rectangle(_rTwApply.X - S(8) - S(96), S(508), S(96), S(32));

            // 优化 - 游戏加速（旧列表）：9 项 = 2 列 × 5 行
            int col1 = S(24), col2 = S(462), rowH = S(50), oy = S(132);
            for (int i = 0; i < OptKeys.Length; i++)
            {
                int col = i % 2, row = i / 2;
                _rOpts[i] = new Rectangle(col == 0 ? col1 : col2, oy + row * rowH, S(398), S(46));
            }
            _rExtreme = new Rectangle(S(24), S(392), W - S(48), S(26));
            _rTrim = new Rectangle(S(24), S(424), S(320), S(30));

            // 游戏库
            _rAddGame = new Rectangle(W - S(24) - S(104), S(114), S(104), S(32));
            _rScan = new Rectangle(_rAddGame.X - S(8) - S(104), S(114), S(104), S(32));
            for (int i = 0; i < 8; i++)
            {
                _rGameRow[i] = new Rectangle(S(24), S(150) + i * S(44), W - S(48), S(40));
                int bx = _rGameRow[i].Right - S(12);
                _rGameBtn[i, 2] = new Rectangle(bx - S(48), _rGameRow[i].Y + S(7), S(48), S(26));
                _rGameBtn[i, 1] = new Rectangle(bx - S(48) - S(6) - S(48), _rGameRow[i].Y + S(7), S(48), S(26));
                _rGameBtn[i, 0] = new Rectangle(bx - S(48) - S(6) - S(48) - S(6) - S(48), _rGameRow[i].Y + S(7), S(48), S(26));
            }

            // 工具（显卡伪装）
            _rGpuCard = new Rectangle(S(24), S(132), S(396), S(224));
            _rGpuTarget = new Rectangle(S(432), S(132), S(404), S(224));
            for (int i = 0; i < 8; i++)
            {
                int gc = i % 2, gr = i / 2;
                _rGpuItem[i] = new Rectangle(S(446) + gc * S(194), S(168) + gr * S(38), S(186), S(32));
            }
            _rGpuCustom = new Rectangle(S(446), S(300), S(376), S(26));
            _rGpuApply = new Rectangle(S(24), S(368), S(120), S(36));
            _rGpuRevert = new Rectangle(S(154), S(368), S(112), S(36));

            // 设置
            for (int i = 0; i < 8; i++)
                _rSetRow[i] = new Rectangle(S(24), S(128) + i * S(54), W - S(48), S(46));
            _rSetHud = new Rectangle(_rSetRow[0].Right - S(12) - S(88), _rSetRow[0].Y + S(9), S(88), S(28));
            _rSetAuto = new Rectangle(_rSetRow[1].Right - S(12) - S(88), _rSetRow[1].Y + S(9), S(88), S(28));
            _rSetHotkey = new Rectangle(_rSetRow[2].Right - S(12) - S(88), _rSetRow[2].Y + S(9), S(88), S(28));
            _rOpTrack = new Rectangle(_rSetRow[3].Right - S(12) - S(200), _rSetRow[3].Y + S(11), S(200), S(24));
            _rResetPos = new Rectangle(_rSetRow[4].Right - S(12) - S(104), _rSetRow[4].Y + S(9), S(104), S(28));
            _rPlanBtn = new Rectangle(_rSetRow[5].Right - S(12) - S(220), _rSetRow[5].Y + S(9), S(220), S(28));
            _rCloseMode = new Rectangle(_rSetRow[6].Right - S(12) - S(88), _rSetRow[6].Y + S(9), S(88), S(28));

            // 关闭确认浮层
            int ccw = S(380), cch = S(198);
            _rCloseCard = new Rectangle((W - ccw) / 2, (ClientSize.Height - cch) / 2, ccw, cch);
            _rCloseMin = new Rectangle(_rCloseCard.X + S(20), _rCloseCard.Bottom - S(58), S(150), S(34));
            _rCloseExit = new Rectangle(_rCloseCard.Right - S(20) - S(116), _rCloseCard.Bottom - S(58), S(116), S(34));
            _rCloseChk = new Rectangle(_rCloseCard.X + S(20), _rCloseCard.Y + S(104), _rCloseCard.Width - S(40), S(22));

            // 底栏
            int bw = S(104), bh = S(38), by = S(552);
            _rApply = new Rectangle(W - S(24) - bw, by, bw, bh);
            _rNow = new Rectangle(_rApply.X - S(10) - bw, by, bw, bh);
            _rRestore = new Rectangle(_rNow.X - S(10) - bw, by, bw, bh);
            _rLog = new Rectangle(S(24), by + S(8), S(64), S(22));
            _rDir = new Rectangle(_rLog.Right + S(12), by + S(8), S(72), S(22));
            _rRisk = new Rectangle(_rDir.Right + S(12), by + S(8), S(72), S(22));
        }

        bool HasOpt(string key)
        {
            foreach (var k in _app.Cfg.optimize)
                if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /* ---------------- 采样 ---------------- */

        void Sample()
        {
            if (!Visible) return;
            Pdh.Collect();
            _cpu = Pdh.Cpu();
            _gpu = Pdh.Gpu();
            int total;
            Native.MemExact(out total, out _ramUsedMB);
            _ramTotalMB = total;
            if (total > 0) _ramPct = _ramUsedMB * 100.0 / total;
            Pdh.Disk(out _diskR, out _diskW);
            Pdh.Net(out _netRx, out _netTx);
            long _vu, _vt;
            _vram = Dxgi.VramInfo(out _vu, out _vt) ? _vu : 0;

            _hCpu[_hIdx % 60] = (float)_cpu;
            _hGpu[_hIdx % 60] = (float)_gpu;
            _hRam[_hIdx % 60] = (float)_ramPct;
            _hIdx++;

            if (_page == 2) RefreshRunning();

            Invalidate();
        }

        /// <summary>只枚举一次进程，避免每个游戏各扫一遍</summary>
        void RefreshRunning()
        {
            for (int i = 0; i < 8; i++) _running[i] = false;
            var names = _runNames;
            names.Clear();
            try
            {
                foreach (var pr in Process.GetProcesses())
                {
                    try { names.Add(pr.ProcessName); } catch { }
                    pr.Dispose();
                }
            }
            catch { }

            int start = GameStart();
            int n = Math.Min(_app.Games.Count - start, 8);
            for (int i = 0; i < n; i++)
                _running[i] = names.Contains(Path.GetFileNameWithoutExtension(_app.Games[start + i].exe));
        }

        public void SyncStatus()
        {
            if (IsDisposed) return;
            Invalidate();
        }

        void Hint(string text)
        {
            _hint = text;
            _hintAt = DateTime.Now;
            Invalidate();
        }

        void SetPage(int page)
        {
            if (_page == page) return;
            _page = page;
            _gpuBox.Visible = page == 3;
            _planOpen = false;
            Invalidate();
        }

        /* ---------------- 绘制 ---------------- */

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;   // ClearType 亚像素 + 网格拟合：细笔画（Regular 正文）不发虚，边缘锐利
            g.Clear(Bg);

            DrawHeader(g);
            DrawTabs(g);

            if (_page == 0) DrawOverview(g);
            else if (_page == 1) DrawOptimize(g);
            else if (_page == 2) DrawGames(g);
            else if (_page == 3) DrawTools(g);
            else DrawSettings(g);

            DrawFooter(g);
            DrawNvTip(g);
            if (_planOpen) DrawPlanPopup(g);
            if (_closeAsk) DrawCloseAsk(g);
        }

        void DrawHeader(Graphics g)
        {
            var logo = new Rectangle(S(22), S(12), S(38), S(38));
            Logo.DrawMark(g, new RectangleF(logo.X, logo.Y, logo.Width, logo.Height));

            Txt(g, "DT 游戏助手", _fTitle, Fg, S(70), S(14));
            Txt(g, "系统级优化 · 不注入游戏 · 不联网", _fSub, Dim, S(70), S(39));

            IconBtn(g, _rMin, "–");
            IconBtn(g, _rClose, "×");
        }

        void IconBtn(Graphics g, Rectangle r0, string text)
        {
            bool hot = r0.Contains(PointToClient(Cursor.Position));
            Rectangle rr = Feedback(r0);
            if (hot || r0 == _pressed) FillRound(g, rr, S(6), hot ? Card2 : Color.FromArgb(30, 40, 55));
            var sz = g.MeasureString(text, _fBody);
            Txt(g, text, _fBody, hot ? Fg : Dim,
                rr.X + (rr.Width - (int)sz.Width) / 2, rr.Y + (rr.Height - (int)sz.Height) / 2);
            Flash(g, rr, r0);
        }

        void DrawTabs(Graphics g)
        {
            for (int i = 0; i < 5; i++)
            {
                Rectangle r0 = _rTabs[i];
                bool on = i == _page;
                bool hot = !on && r0.Contains(PointToClient(Cursor.Position));
                Rectangle r = Feedback(r0);
                if (hot || r0 == _pressed) FillRound(g, r, S(8), Color.FromArgb(20, 27, 39));
                var sz = g.MeasureString(TabNames[i], _fBody);
                Txt(g, TabNames[i], _fBody, on ? Accent : (hot ? Fg : Dim),
                    r.X + (r.Width - (int)sz.Width) / 2, r.Y + S(7));
                if (on)
                    FillRound(g, new Rectangle(r.X + S(28), r.Bottom - S(4), r.Width - S(56), S(3)), S(2), Accent);
                Flash(g, r, r0);
            }
        }

        /* ---------- 概览 ---------- */

        void DrawOverview(Graphics g)
        {
            // 状态条
            FillRound(g, _rStatus, S(12), Card);
            Stroke(g, _rStatus, S(12), Line);

            bool inGame = _app.InGame;
            Color dot = inGame ? Green : (Pdh.Ok ? Accent : Dim);
            using (var b = new SolidBrush(dot))
                g.FillEllipse(b, _rStatus.X + S(18), _rStatus.Y + S(21), S(9), S(9));

            Txt(g, _app.StatusLine, _fBody, Fg, _rStatus.X + S(36), _rStatus.Y + S(14));
            string sub = inGame ? "已按「优化」页勾选的项目完成优化" : "游戏启动时自动执行所选优化项";
            Txt(g, sub, _fSmall, Dim, _rStatus.X + S(36), _rStatus.Y + S(32));

            Pill(g, _rHud, "桌面 HUD", _app.Cfg.hud);
            Pill(g, _rAuto, "开机自启", _app.AutoStartOn);

            // 卡片
            Txt(g, "实时监测", _fBody, Fg, S(24), S(163));
            Txt(g, "PDH 采样 · 1 秒", _fSmall, Dim, S(96), S(166));

            CardPct(g, 0, "CPU", _cpu.ToString("0") + "%", "处理器总占用", _cpu, Accent);
            string gpuSub = _vram > 0 ? "3D 引擎 · 显存 " + (_vram / 1024.0).ToString("0.0") + "GB" : "3D 引擎占用";
            CardPct(g, 1, "GPU", _gpu.ToString("0") + "%", gpuSub, _gpu, Green);

            string ramSub = _ramTotalMB > 0
                ? (_ramUsedMB / 1024.0).ToString("0.0") + " / " + (_ramTotalMB / 1024.0).ToString("0.0") + " GB"
                : "--";
            CardPct(g, 2, "内存", _ramPct.ToString("0") + "%", ramSub, _ramPct, Orange);

            double dr = _diskR, dw = _diskW;
            string dVal = (dr + dw) >= 10 ? (dr + dw).ToString("0") + " MB/s" : (dr + dw).ToString("0.0") + " MB/s";
            CardRaw(g, 3, "磁盘", dVal, "读 " + dr.ToString("0.0") + " · 写 " + dw.ToString("0.0") + " MB/s", Accent);

            string nVal = _netRx >= 1024 ? (_netRx / 1024.0).ToString("0.0") + " MB/s" : _netRx.ToString("0") + " KB/s";
            string nSub = "↑ " + (_netTx >= 1024 ? (_netTx / 1024.0).ToString("0.0") + " MB/s" : _netTx.ToString("0") + " KB/s");
            CardRaw(g, 4, "网络", "↓ " + nVal, nSub, Green);

            DrawChart(g, _rChart);
        }

        void CardPct(Graphics g, int i, string title, string value, string sub, double pct, Color color)
        {
            Rectangle r = _rCards[i];
            CardBase(g, r);
            Txt(g, title, _fCardTitle, Dim, r.X + S(16), r.Y + S(10));
            Txt(g, value, _fVal, Fg, r.X + S(16), r.Y + S(28));
            Txt(g, sub, _fSmall, Dim, r.X + S(16), r.Y + S(64));
            Bar(g, new Rectangle(r.X + S(16), r.Bottom - S(16), r.Width - S(32), S(5)), pct, color);
        }

        void CardRaw(Graphics g, int i, string title, string value, string sub, Color color)
        {
            Rectangle r = _rCards[i];
            CardBase(g, r);
            Txt(g, title, _fCardTitle, Dim, r.X + S(16), r.Y + S(10));

            Font f = _fVal;
            bool small = g.MeasureString(value, f).Width > r.Width - S(28);
            if (small) f = new Font("Segoe UI", 12.5f, FontStyle.Bold);
            Txt(g, value, f, Fg, r.X + S(16), r.Y + S(small ? 36 : 28));
            if (small) f.Dispose();
            Txt(g, sub, _fSmall, Dim, r.X + S(16), r.Y + S(68));
            using (var b = new SolidBrush(color)) g.FillRectangle(b, r.X + S(16), r.Bottom - S(16), S(28), S(5));
        }

        void CardBase(Graphics g, Rectangle r)
        {
            FillRound(g, r, S(12), Card);
            Stroke(g, r, S(12), Line);
        }

        void DrawChart(Graphics g, Rectangle r)
        {
            FillRound(g, r, S(12), Card);
            Stroke(g, r, S(12), Line);

            Txt(g, "最近 60 秒", _fCardTitle, Fg, r.X + S(18), r.Y + S(12));
            Legend(g, r.X + S(96), r.Y + S(15), Accent, "CPU");
            Legend(g, r.X + S(140), r.Y + S(15), Green, "GPU");
            Legend(g, r.X + S(184), r.Y + S(15), Orange, "内存");
            Txt(g, "0", _fSmall, Dim, r.X + S(18), r.Bottom - S(20));
            Txt(g, "100", _fSmall, Dim, r.X + S(18), r.Y + S(44));

            Rectangle plot = new Rectangle(r.X + S(18), r.Y + S(40), r.Width - S(36), r.Height - S(66));
            using (var pen = new Pen(Color.FromArgb(30, 40, 55)))
            {
                for (int i = 1; i < 4; i++)
                {
                    int y = plot.Y + plot.Height * i / 4;
                    g.DrawLine(pen, plot.X, y, plot.Right, y);
                }
            }

            DrawSeries(g, plot, _hCpu, Accent);
            DrawSeries(g, plot, _hGpu, Green);
            DrawSeries(g, plot, _hRam, Orange);
        }

        void Legend(Graphics g, int x, int y, Color c, string text)
        {
            using (var b = new SolidBrush(c)) g.FillRectangle(b, x, y + S(3), S(8), S(3));
            Txt(g, text, _fSmall, Dim, x + S(13), y - S(2));
        }

        void DrawSeries(Graphics g, Rectangle plot, float[] data, Color c)
        {
            int n = data.Length;
            int count = Math.Min(_hIdx, n);
            if (count < 2) return;

            var pts = new PointF[count];
            int start = _hIdx <= n ? 0 : _hIdx % n;
            for (int i = 0; i < count; i++)
            {
                float v = data[(start + i) % n];
                if (v < 0) v = 0;
                if (v > 100) v = 100;
                pts[i] = new PointF(plot.X + (float)plot.Width * i / (n - 1),
                    plot.Bottom - plot.Height * v / 100f);
            }
            using (var pen = new Pen(c, Math.Max(1f, S(2))))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, pts);
            }
        }

        /* ---------- 优化 ---------- */

        static readonly string[] GroupShort = { "系统", "服务", "显卡", "网络", "隐私", "游戏" };

        void DrawOptimize(Graphics g)
        {
            Point cur = PointToClient(Cursor.Position);

            string[] tabText = { "深度优化", "游戏加速" };
            for (int i = 0; i < 2; i++)
            {
                Rectangle r0 = _rOptTab[i];
                bool on = _optTab == i;
                bool hot = !on && r0.Contains(cur);
                Rectangle r = Feedback(r0);
                FillRound(g, r, S(7), on ? Color.FromArgb(19, 42, 54) : (hot ? Color.FromArgb(21, 28, 41) : Card));
                Stroke(g, r, S(7), on ? Accent : Line);
                var sz = g.MeasureString(tabText[i], _fBody);
                Txt(g, tabText[i], _fBody, on ? Accent : (hot ? Fg : Dim),
                    r.X + (r.Width - (int)sz.Width) / 2, r.Y + S(4));
                Flash(g, r, r0);
            }

            if (_optTab == 0) DrawDeep(g);
            else DrawRuntime(g);
        }

        /* ---------- 深度优化 ---------- */

        void DrawDeep(Graphics g)
        {
            Point cur = PointToClient(Cursor.Position);
            RefreshTweaks(false);

            int total = _app.Tw.All.Count;
            int done = 0;
            foreach (var t in _app.Tw.All) if (TwApplied(t)) done++;

            StatCard(g, _rStat[0], total.ToString(), "总优化项", Color.FromArgb(226, 233, 244));
            StatCard(g, _rStat[1], done.ToString(), "已优化", Green);
            StatCard(g, _rStat[2], (total - done).ToString(), "未优化", Orange);

            for (int i = 0; i < 3; i++)
                DrawPreset(g, i, _app.Tw.CountLevel(i + 1), _app.Tw.CountLevelApplied(i + 1));

            // 分类
            for (int i = 0; i < 6; i++)
            {
                Rectangle r0 = _rGroupTab[i];
                bool on = _twGroup == i;
                Rectangle r = Feedback(r0);
                FillRound(g, r, S(6), on ? Color.FromArgb(19, 42, 54) : (r0.Contains(cur) ? Color.FromArgb(21, 28, 41) : Card));
                if (on) Stroke(g, r, S(6), Accent);
                int ap;
                _app.Tw.CountGroup(TweakSet.GroupKeys[i], out ap);
                string txt = GroupShort[i];
                var sz = g.MeasureString(txt, _fSmall);
                Txt(g, txt, _fSmall, on ? Accent : Dim,
                    r.X + (r.Width - (int)sz.Width) / 2, r.Y + S(6));
                Flash(g, r, r0);
            }

            Txt(g, "改动会先备份原值，可随时恢复　·　风险详见底部「风险说明」", _fSmall,
                Color.FromArgb(176, 156, 108), S(516), S(246));

            // 列表
            BuildTwView();
            for (int i = 0; i < _twView.Count && i < 10; i++) DrawTwItem(g, i, cur);

            // 底栏
            int gtot, gap2;
            gtot = _app.Tw.CountGroup(TweakSet.GroupKeys[_twGroup], out gap2);
            string line = "已选 " + _twSel.Count + " 项 · " + TweakSet.GroupNames[_twGroup] + " " + gap2 + "/" + gtot + " 已优化";
            int rows = (_app.Tw.InGroup(TweakSet.GroupKeys[_twGroup]).Count + 1) / 2;
            if (rows > 5) line += " · 滚轮翻页";
            Txt(g, line, _fSmall, Dim, S(24), S(516));

            Btn(g, _rTwRevert, "恢复选中", false);
            Btn(g, _rTwApply, "优化选中(" + _twSel.Count + ")", true);
        }

        void StatCard(Graphics g, Rectangle r, string value, string label, Color c)
        {
            FillRound(g, r, S(10), Card);
            Stroke(g, r, S(10), Line);
            Txt(g, value, _fStat, c, r.X + S(14), r.Y + S(3));
            Txt(g, label, _fSmall, Dim, r.X + S(14), r.Y + S(26));
        }

        void DrawPreset(Graphics g, int i, int total, int applied)
        {
            Rectangle r = _rPreset[i];
            Color accent = i == 0 ? Green : (i == 1 ? Accent : Red);
            FillRound(g, r, S(10), Card);
            Stroke(g, r, S(10), Line);

            FillRound(g, new Rectangle(r.X + S(12), r.Y + S(9), S(3), S(11)), S(2), accent);
            Txt(g, TweakSet.LevelNames[i], _fRow, Fg, r.X + S(22), r.Y + S(5));

            string cnt = applied + " / " + total;
            var sz = g.MeasureString(cnt, _fSmall);
            Txt(g, cnt, _fSmall, accent, r.Right - S(12) - (int)sz.Width, r.Y + S(9));

            Btn(g, _rPresetBtn[i, 0], "一键优化", i == 1);
            Btn(g, _rPresetBtn[i, 1], "恢复", false);

            Bar(g, new Rectangle(r.X + S(12), r.Bottom - S(7), r.Width - S(24), S(3)),
                total == 0 ? 0 : applied * 100.0 / total, accent);
        }

        void DrawTwItem(Graphics g, int i, Point cur)
        {
            Tweak t = _twView[i];
            Rectangle r0 = _rTw[i];
            bool ap = TwApplied(t);
            bool sel = _twSel.Contains(t.Key);
            bool hot = r0.Contains(cur);
            Rectangle r = Feedback(r0);

            Color bg = ap ? Color.FromArgb(16, 38, 32) : (hot ? Color.FromArgb(21, 28, 41) : Card);
            if (sel) bg = ap ? Color.FromArgb(20, 46, 39) : Color.FromArgb(23, 34, 48);
            FillRound(g, r, S(9), bg);
            Stroke(g, r, S(9), sel ? Accent : (ap ? Color.FromArgb(30, 74, 60) : Line));

            Check(g, new Rectangle(r.X + S(12), r.Y + S(13), S(17), S(17)), sel, true);
            Txt(g, t.Name, _fRow, ap ? Fg : Color.FromArgb(201, 209, 222), r.X + S(38), r.Y + S(4));
            Txt(g, Fit(t.Desc, 26), _fSmall, Dim, r.X + S(38), r.Y + S(24));

            string badge = ap ? "已优化" : "未优化";
            int bw = S(48), bh = S(18);
            var br = new Rectangle(r.Right - S(12) - bw, r.Y + S(6), bw, bh);
            FillRound(g, br, bh / 2, ap ? Color.FromArgb(22, 60, 48) : Color.FromArgb(30, 39, 52));
            var sz = g.MeasureString(badge, _fSmall);
            Txt(g, badge, _fSmall, ap ? Green : Dim,
                br.X + (bw - (int)sz.Width) / 2, br.Y + S(2));

            int nameW = (int)g.MeasureString(t.Name, _fRow).Width;
            int tagX = r.X + S(38) + nameW + S(8);
            if (t.Restart)
                Txt(g, "重启生效", _fSmall, Orange, tagX, r.Y + S(7));
            else if (t.Admin && !_admin)
                Txt(g, "需管理员", _fSmall, Color.FromArgb(160, 130, 98), tagX, r.Y + S(7));

            Flash(g, r, r0);
        }

        static string Fit(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length <= max) return s;
            return s.Substring(0, max - 1) + "…";
        }

        bool _admin;

        void RefreshTweaks(bool force)
        {
            _admin = TweakSet.IsAdmin();
            if (!force && _twApplied.Count > 0 && (DateTime.Now - _twAt).TotalMilliseconds < 1200) return;
            _twApplied.Clear();
            foreach (var t in _app.Tw.All) _twApplied[t.Key] = _app.Tw.Applied(t);
            _twAt = DateTime.Now;
        }

        bool TwApplied(Tweak t)
        {
            bool v;
            return _twApplied.TryGetValue(t.Key, out v) && v;
        }

        void BuildTwView()
        {
            // 命中测试每帧都会调到这里，缓存一下，别每次都重建列表
            string key = _twGroup + "|" + _twScroll + "|" + _app.Tw.All.Count;
            if (key == _twViewKey && _twView.Count > 0) return;

            var all = _app.Tw.InGroup(TweakSet.GroupKeys[_twGroup]);
            int maxScroll = Math.Max(0, (all.Count + 1) / 2 - 5);
            if (_twScroll > maxScroll) _twScroll = maxScroll;
            if (_twScroll < 0) _twScroll = 0;

            _twView.Clear();
            for (int i = _twScroll * 2; i < all.Count && _twView.Count < 10; i++) _twView.Add(all[i]);
            _twViewKey = _twGroup + "|" + _twScroll + "|" + _app.Tw.All.Count;
        }

        /* ---------- 游戏加速（运行时优化） ---------- */

        void DrawRuntime(Graphics g)
        {
            Point cur = PointToClient(Cursor.Position);
            for (int i = 0; i < OptKeys.Length; i++)
            {
                Rectangle r = _rOpts[i];
                if (r.Contains(cur)) FillRound(g, r, S(8), Color.FromArgb(21, 28, 41));

                Rectangle box = new Rectangle(r.X + S(4), r.Y + S(13), S(20), S(20));
                Check(g, box, _opt[i], true);
                Txt(g, OptTitles[i], _fRow, _opt[i] ? Fg : Color.FromArgb(198, 206, 220), r.X + S(34), r.Y + S(6));
                Txt(g, OptKeys[i] == "nvdrs" && !_nvOk ? _nvErr : OptDescs[i], _fSmall,
                    OptKeys[i] == "nvdrs" && !_nvOk ? Orange : Dim, r.X + S(34), r.Y + S(24));
            }

            Rectangle eb = new Rectangle(_rExtreme.X + S(4), _rExtreme.Y + S(3), S(20), S(20));
            Check(g, eb, _extreme, false);
            Txt(g, "极致模式：关闭游戏外所有可见后台程序（有未保存内容的不强杀，还原时重新打开）",
                _fBody, _extreme ? Orange : Color.FromArgb(198, 206, 220),
                _rExtreme.X + S(34), _rExtreme.Y + S(1));

            Rectangle tb = new Rectangle(_rTrim.X + S(4), _rTrim.Y + S(5), S(20), S(20));
            Check(g, tb, _trimOn, false);
            Txt(g, "优化时同时整理内存工作集", _fBody, _trimOn ? Fg : Color.FromArgb(198, 206, 220),
                _rTrim.X + S(34), _rTrim.Y + S(2));

            Txt(g, "勾选后点右下角「应用勾选」保存，游戏启动时自动执行；想马上生效直接点「一键优化」",
                _fSmall, Color.FromArgb(146, 176, 200), S(24), S(520));
        }

        /* ---------- NVIDIA 详情浮层 ---------- */

        /// <summary>把当前配置会写的驱动设置逐项翻成人话，按固定顺序排列。</summary>
        List<string> NvDetails()
        {
            var plan = NvDrs.Plan(_app.Cfg);
            uint[] order = {
                NvDrs.IdPState, NvDrs.IdVSyncMode, NvDrs.IdPreRender, NvDrs.IdFrlFps, NvDrs.IdVrrApp,
                NvDrs.IdCudaFb, NvDrs.IdLodBias, NvDrs.IdTrilinOpt, NvDrs.IdAnisoOpt, NvDrs.IdTexQuality,
                NvDrs.IdThreadOpt
            };
            var list = new List<string>();
            foreach (var id in order)
            {
                uint v;
                if (plan.TryGetValue(id, out v))
                    list.Add(NvDrs.Title(id) + "：" + NvDrs.ValueText(id, v));
            }
            return list;
        }

        /// <summary>鼠标悬停在「NVIDIA 驱动优化」上时，浮出本次会改动的明细。</summary>
        void DrawNvTip(Graphics g)
        {
            if (_page != 1 || _optTab != 1 || !_nvOk) { _rNvTip = Rectangle.Empty; return; }

            int idx = Array.IndexOf(OptKeys, "nvdrs");
            if (idx < 0) return;
            Rectangle item = _rOpts[idx];
            Point cur = PointToClient(Cursor.Position);
            if (!item.Contains(cur) && !_rNvTip.Contains(cur)) { _rNvTip = Rectangle.Empty; return; }

            var rows = NvDetails();
            if (rows.Count == 0) return;

            int w = S(368), rowH = S(21), pad = S(12), headH = S(22);
            int h = pad * 2 + headH + rows.Count * rowH;

            int x = item.Right + S(8);
            if (x + w > ClientSize.Width - S(6)) x = item.X - S(8) - w;
            if (x < S(6)) x = S(6);

            int y = item.Top;
            if (y + h > ClientSize.Height - S(6)) y = Math.Max(S(6), ClientSize.Height - S(6) - h);

            _rNvTip = new Rectangle(x, y, w, h);
            FillRound(g, _rNvTip, S(10), Color.FromArgb(21, 28, 41));
            Stroke(g, _rNvTip, S(10), Accent);

            Txt(g, "NVIDIA 驱动优化 · 本次改动", _fSmall, Fg, x + pad, y + S(6));
            for (int i = 0; i < rows.Count; i++)
                Txt(g, rows[i], _fSmall, Dim, x + pad, y + pad + headH + i * rowH);
        }

        /* ---------- 游戏库 ---------- */

        /// <summary>游戏库滚动偏移，越界时自动收敛到合法范围。</summary>
        int GameStart()
        {
            int max = Math.Max(0, _app.Games.Count - 8);
            if (_gameScroll < 0) _gameScroll = 0;
            if (_gameScroll > max) _gameScroll = max;
            return _gameScroll;
        }

        void DrawGames(Graphics g)
        {
            Txt(g, "游戏库", _fBody, Fg, S(24), S(112));
            Txt(g, "共 " + _app.Games.Count + " 个，启动时自动优化", _fSmall, Dim, S(24), S(134));
            Btn(g, _rScan, "扫描游戏", false);
            Btn(g, _rAddGame, "添加游戏", false);

            if (_app.Games.Count == 0)
            {
                Txt(g, "还没有游戏。点右上角「扫描游戏」自动查找本机游戏，或「添加游戏」手动选择。", _fSmall, Dim, S(24), S(164));
                return;
            }

            int start = GameStart();
            int rows = Math.Min(_app.Games.Count - start, 8);
            for (int i = 0; i < rows; i++)
            {
                var game = _app.Games[start + i];
                Rectangle r = _rGameRow[i];
                bool hot = r.Contains(PointToClient(Cursor.Position));
                FillRound(g, r, S(9), hot ? Color.FromArgb(22, 30, 43) : Card);

                using (var b = new SolidBrush(_running[i] ? Green : Line))
                    g.FillEllipse(b, r.X + S(14), r.Y + S(17), S(7), S(7));

                Txt(g, game.name == null ? game.exe : game.name, _fRow, Fg, r.X + S(30), r.Y + S(4));

                string path = string.IsNullOrEmpty(game.path) ? game.exe : game.path;
                if (path.Length > 64) path = path.Substring(0, 61) + "...";
                Txt(g, (_running[i] ? "运行中 · " : "") + path, _fSmall, Dim, r.X + S(30), r.Y + S(23));

                Btn(g, _rGameBtn[i, 0], "启动", false);
                Btn(g, _rGameBtn[i, 1], "优化", false);
                Btn(g, _rGameBtn[i, 2], "移除", false);
            }

            if (_app.Games.Count > 8)
            {
                int y = _rGameRow[7].Bottom + S(8);
                Txt(g, "显示 " + (start + 1) + "-" + (start + rows) + " / " + _app.Games.Count + " 个 · 滚轮上下浏览",
                    _fSmall, Dim, S(24), y);
                // 右侧滚动条
                DrawGameScrollbar(g);
            }
        }

        void DrawGameScrollbar(Graphics g)
        {
            int total = _app.Games.Count;
            if (total <= 8) return;
            int start = GameStart();
            Rectangle track = new Rectangle(ClientSize.Width - S(12), S(150), S(5), 8 * S(44) - S(4));
            using (var b = new SolidBrush(Line)) FillRound(g, track, S(3), Line);

            float ratio = 8f / total;
            int thumbH = Math.Max(S(24), (int)(track.Height * ratio));
            int maxY = track.Height - thumbH;
            int thumbY = track.Y + (int)(maxY * (start / (float)(total - 8)));
            Rectangle thumb = new Rectangle(track.X, thumbY, track.Width, thumbH);
            using (var b = new SolidBrush(Accent)) FillRound(g, thumb, S(3), Accent);
        }

        /* ---------- 设置 ---------- */

        void DrawSettings(Graphics g)
        {
            Txt(g, "设置", _fBody, Fg, S(24), S(112));

            SetRow(g, 0, "桌面 HUD", "在桌面上显示 CPU / GPU / 内存浮窗");
            Pill(g, _rSetHud, _app.Cfg.hud ? "已开启" : "已关闭", _app.Cfg.hud);

            SetRow(g, 1, "开机自动启动", "登录后静默驻留托盘，不弹窗口");
            Pill(g, _rSetAuto, _app.AutoStartOn ? "已开启" : "已关闭", _app.AutoStartOn);

            SetRow(g, 2, "全局热键", "Ctrl + Alt + G 随时唤起主界面");
            Pill(g, _rSetHotkey, _app.Cfg.hotkey ? "已开启" : "已关闭", _app.Cfg.hotkey);

            SetRow(g, 3, "HUD 透明度", "拖动滑块调整桌面浮窗的不透明度（30% ~ 100%）");
            DrawOpacitySlider(g);

            SetRow(g, 4, "重置 HUD 位置", "把浮窗移回左上角 (40, 140)");
            Btn(g, _rResetPos, "重置位置", false);

            SetRow(g, 5, "游戏优化时的电源计划", "游戏启动时自动切过去，游戏退出后还原原来的计划");
            string planName = string.IsNullOrEmpty(_app.Cfg.powerPlan) ? "高性能（默认）" : _app.PlanName(_app.Cfg.powerPlan);
            PlanButton(g, _rPlanBtn, planName);

            string closeMode = string.IsNullOrEmpty(_app.Cfg.closeAction) ? "每次询问"
                : (_app.Cfg.closeAction == "min" ? "最小化" : "退出程序");
            SetRow(g, 6, "点右上角关闭时", "点右侧切换：每次询问 / 最小化到托盘 / 完全退出");
            Pill(g, _rCloseMode, closeMode, !string.IsNullOrEmpty(_app.Cfg.closeAction));

            Txt(g, "配置文件 data\\bg-config.json　·　日志 data\\bg.log", _fSmall, Dim, _rSetRow[7].X, _rSetRow[7].Y + S(6));
        }

        void DrawCloseAsk(Graphics g)
        {
            using (var b = new SolidBrush(Color.FromArgb(172, 5, 8, 14)))
                g.FillRectangle(b, ClientRectangle);

            Rectangle r = _rCloseCard;
            FillRound(g, r, S(12), Card2);
            Stroke(g, r, S(12), Line);

            Txt(g, "关闭 DT 游戏助手？", _fBody, Fg, r.X + S(20), r.Y + S(16));
            Txt(g, "最小化：继续在托盘后台运行，监听游戏与一键优化都不受影响。", _fSmall, Dim, r.X + S(20), r.Y + S(46));
            Txt(g, "完全退出：会先还原已应用的优化项，再关闭程序。", _fSmall, Dim, r.X + S(20), r.Y + S(66));

            Rectangle box = new Rectangle(_rCloseChk.X, _rCloseChk.Y + S(2), S(18), S(18));
            Check(g, box, _closeRemember, true);
            Txt(g, "以后都按这次的选择，不再询问（设置页可改）", _fSmall,
                _closeRemember ? Fg : Color.FromArgb(198, 206, 220),
                _rCloseChk.X + S(28), _rCloseChk.Y + S(1));

            Btn(g, _rCloseMin, "最小化到托盘", true);
            Btn(g, _rCloseExit, "完全退出", false);
        }

        void DrawOpacitySlider(Graphics g)
        {
            Rectangle r = _rOpTrack;
            bool hot = _opDrag || r.Contains(PointToClient(Cursor.Position));
            int x0 = r.X + S(6), x1 = r.Right - S(46);
            int cy = r.Y + r.Height / 2;
            var track = new Rectangle(x0, cy - S(3), x1 - x0, S(6));
            FillRound(g, track, S(3), Color.FromArgb(31, 40, 55));

            double v = Math.Max(0.30, Math.Min(1.0, _app.Cfg.hudOpacity));
            int fill = (int)Math.Round(track.Width * (v - 0.30) / 0.70);
            if (fill > 0)
                FillRound(g, new Rectangle(track.X, track.Y, Math.Max(fill, S(6)), track.Height), S(3), Accent);

            int kx = track.X + fill, kr = S(hot ? 8 : 7);
            using (var b = new SolidBrush(hot ? Color.FromArgb(236, 252, 255) : Fg))
                g.FillEllipse(b, kx - kr, cy - kr, kr * 2, kr * 2);
            using (var pen = new Pen(Accent, S(2)))
                g.DrawEllipse(pen, kx - kr, cy - kr, kr * 2, kr * 2);

            string pct = (v * 100).ToString("0") + "%";
            var sz = g.MeasureString(pct, _fSmall);
            Txt(g, pct, _fSmall, hot ? Accent : Dim,
                r.Right - (int)sz.Width - S(2), cy - (int)sz.Height / 2);
        }

        void SetOpacityFromX(int x)
        {
            int x0 = _rOpTrack.X + S(6), x1 = _rOpTrack.Right - S(46);
            double t = (double)(x - x0) / Math.Max(1, x1 - x0);
            t = Math.Max(0, Math.Min(1, t));
            _app.SetHudOpacity(0.30 + t * 0.70);
            Invalidate();
        }

        /* ---------- 工具：显卡伪装 ---------- */

        void RefreshGpu(bool force)
        {
            if (!force && (DateTime.Now - _gpuAt).TotalSeconds < 3) return;
            _gpuAt = DateTime.Now;
            try
            {
                var ads = _app.Gpu.Adapters();
                _gpuName = ads.Count == 0 ? "(未读取到显卡)" : ads[0].name;
                _gpuDriver = ads.Count == 0 ? "" : ads[0].driver;
                _gpuMasked = _app.Gpu.Masked();
            }
            catch { }
        }

        void DrawTools(Graphics g)
        {
            Point cur = PointToClient(Cursor.Position);
            RefreshGpu(false);

            Txt(g, "显卡伪装", _fBody, Fg, S(24), S(104));
            Txt(g, "只改写设备显示名称，不动驱动、不影响性能", _fSmall, Dim, S(112), S(107));

            // 当前显卡
            CardBase(g, _rGpuCard);
            Txt(g, "当前显卡", _fSmall, Dim, _rGpuCard.X + S(16), _rGpuCard.Y + S(12));

            var chip = new Rectangle(_rGpuCard.X + S(16), _rGpuCard.Y + S(34), _rGpuCard.Width - S(32), S(46));
            FillRound(g, chip, S(8), Color.FromArgb(20, 28, 40));
            Txt(g, Fit(_gpuName, 34), _fRow, Fg, chip.X + S(12), chip.Y + S(4));
            Txt(g, _gpuDriver.Length > 0 ? "驱动 " + _gpuDriver : "驱动版本未知", _fSmall, Dim, chip.X + S(12), chip.Y + S(24));

            string st = _gpuMasked ? "已伪装" : "原始状态";
            var sz = g.MeasureString(st, _fSmall);
            var pr = new Rectangle(_rGpuCard.X + S(16), _rGpuCard.Y + S(92), (int)sz.Width + S(20), S(22));
            FillRound(g, pr, pr.Height / 2, _gpuMasked ? Color.FromArgb(58, 44, 26) : Color.FromArgb(22, 52, 44));
            Txt(g, st, _fSmall, _gpuMasked ? Orange : Green, pr.X + S(10), pr.Y + S(4));

            Txt(g, "改完在设备管理器里禁用再启用该显卡即可看到新名字", _fSmall, Dim, _rGpuCard.X + S(16), _rGpuCard.Y + S(124));
            Txt(g, "直接重启电脑同样生效", _fSmall, Dim, _rGpuCard.X + S(16), _rGpuCard.Y + S(144));

            // 伪装目标
            CardBase(g, _rGpuTarget);
            Txt(g, "伪装为", _fSmall, Dim, _rGpuTarget.X + S(14), _rGpuTarget.Y + S(12));
            Txt(g, "点选下面的型号，或直接填自定义", _fSmall, Dim, _rGpuTarget.X + S(70), _rGpuTarget.Y + S(12));

            for (int i = 0; i < GpuMask.Presets.Length; i++)
            {
                Rectangle r0 = _rGpuItem[i];
                bool on = !_gpuCustomOn && i == _gpuPick;
                bool hot = !on && r0.Contains(cur);
                Rectangle r = Feedback(r0);
                FillRound(g, r, S(7), on ? Color.FromArgb(19, 42, 54) : (hot ? Color.FromArgb(24, 32, 45) : Color.FromArgb(19, 25, 35)));
                if (on) Stroke(g, r, S(7), Accent);
                Txt(g, GpuMask.Presets[i], _fSmall, on ? Accent : (hot ? Fg : Dim), r.X + S(10), r.Y + S(9));
                Flash(g, r, r0);
            }

            Txt(g, "自定义型号（例如 NVIDIA GeForce GTX 660）", _fSmall, _gpuCustomOn ? Accent : Dim,
                _rGpuCustom.X, _rGpuCustom.Y - S(17));

            Btn(g, _rGpuApply, _gpuMasked ? "换一个型号" : "应用伪装", true);
            Btn(g, _rGpuRevert, "恢复原样", false);

            string model = _gpuCustomOn ? _gpuBox.Text.Trim() : GpuMask.Presets[_gpuPick];
            Txt(g, "将伪装为：" + (model.Length > 0 ? model : "（还没选型号）"), _fSmall,
                _gpuMasked ? Orange : Dim, S(24), S(416));

            Txt(g, "· 只改注册表里的 DriverDesc / AdapterString / ChipType 三个显示名，不改硬件 ID、不替换驱动文件", _fSmall, Dim, S(24), S(440));
            Txt(g, "· 首次应用会把原值备份到 data\\bg-gpu-backup.txt，「恢复原样」按原值写回", _fSmall, Dim, S(24), S(462));
            Txt(g, "· 需要管理员权限；依赖显卡型号的功能（如部分游戏的默认画质）会跟着变，按需使用", _fSmall, Dim, S(24), S(484));
            if (!TweakSet.IsAdmin())
                Txt(g, "当前不是管理员，应用/恢复会失败：请右键程序 →「以管理员身份运行」", _fSmall, Orange, S(24), S(506));
        }

        void DoGpuApply()
        {
            string model = _gpuCustomOn ? _gpuBox.Text.Trim() : GpuMask.Presets[_gpuPick];
            if (model.Length == 0) { Hint("先点选一个型号，或在自定义框里填一个"); return; }
            string err = _app.Gpu.Apply(model);
            RefreshGpu(true);
            Hint(err == null ? "已伪装为 " + model + "，重启或重启用显卡后生效" : err);
            Invalidate();
        }

        void DoGpuRevert()
        {
            string err = _app.Gpu.Revert();
            RefreshGpu(true);
            Hint(err == null ? "显卡名称已恢复原样" : err);
            Invalidate();
        }

        /* ---------- 电源计划下拉 ---------- */

        void PlanButton(Graphics g, Rectangle r0, string text)
        {
            Rectangle r = Feedback(r0);
            bool hot = r0.Contains(PointToClient(Cursor.Position));
            FillRound(g, r, S(8), (hot || _planOpen) ? Color.FromArgb(30, 41, 57) : Card2);
            Stroke(g, r, S(8), _planOpen ? Accent : Line);
            Txt(g, Fit(text, 15), _fSmall, Fg, r.X + S(10), r.Y + S(7));
            Txt(g, _planOpen ? "▲" : "▼", _fSmall, Dim, r.Right - S(16), r.Y + S(6));
            Flash(g, r, r0);
        }

        /// <summary>下拉框整体位置：默认在按钮下方，下面放不下就朝上展开。</summary>
        Rectangle PlanBox()
        {
            int n = Math.Max(1, Math.Min(_plans.Count, 12));
            int h = n * S(30) + S(8);
            int y = _rPlanBtn.Bottom + S(6);
            if (y + h > ClientSize.Height - S(6)) y = _rPlanBtn.Top - S(6) - h;
            if (y < S(6)) y = S(6);
            return new Rectangle(_rPlanBtn.Right - S(240), y, S(240), h);
        }

        void BuildPlanRects()
        {
            int n = Math.Min(_plans.Count, 12);
            Rectangle box = PlanBox();
            for (int i = 0; i < n; i++)
                _rPlanItem[i] = new Rectangle(box.X + S(4), box.Y + S(5) + i * S(30), S(232), S(28));
        }

        Rectangle HitPlanItem(Point p)
        {
            int n = Math.Min(_plans.Count, 12);
            for (int i = 0; i < n; i++) if (_rPlanItem[i].Contains(p)) return _rPlanItem[i];
            return Rectangle.Empty;
        }

        void DrawPlanPopup(Graphics g)
        {
            int n = Math.Min(_plans.Count, 12);
            if (n == 0) return;
            Rectangle box = PlanBox();
            FillRound(g, box, S(9), Color.FromArgb(21, 28, 41));
            Stroke(g, box, S(9), Accent);

            Point cur = PointToClient(Cursor.Position);
            for (int i = 0; i < n; i++)
            {
                var r = _rPlanItem[i];
                bool hot = r.Contains(cur);
                bool cur2 = string.Equals(_plans[i].guid, _app.Cfg.powerPlan, StringComparison.OrdinalIgnoreCase);
                if (hot) FillRound(g, r, S(6), Color.FromArgb(28, 38, 54));
                Txt(g, Fit(_plans[i].name, 18), _fSmall, cur2 ? Accent : (hot ? Fg : Dim), r.X + S(10), r.Y + S(6));
                if (_plans[i].active) Txt(g, "使用中", _fSmall, Green, r.Right - S(40), r.Y + S(6));
            }
        }

        void TogglePlanMenu()
        {
            _planOpen = !_planOpen;
            if (_planOpen)
            {
                _plans.Clear();
                _plans.AddRange(_app.ListPowerPlans());
                // 正在使用的排最前，避免计划多时被挤出可视范围
                _plans.Sort(delegate(PowerPlan a, PowerPlan b)
                {
                    if (a.active != b.active) return a.active ? -1 : 1;
                    return string.Compare(a.name, b.name, StringComparison.CurrentCulture);
                });
                BuildPlanRects();
            }
            Invalidate();
        }

        void PickPlan(int i)
        {
            if (i < 0 || i >= _plans.Count) return;
            string err = _app.SetPowerPlan(_plans[i].guid);
            _planOpen = false;
            Hint(err == null ? "电源计划已切换为「" + _plans[i].name + "」，游戏启动时会用它" : err);
            Invalidate();
        }

        void SetRow(Graphics g, int i, string title, string desc)
        {
            Rectangle r = _rSetRow[i];
            if (r.Contains(PointToClient(Cursor.Position)))
                FillRound(g, r, S(8), Color.FromArgb(21, 28, 41));
            Txt(g, title, _fRow, Fg, r.X + S(14), r.Y + S(4));
            Txt(g, desc, _fSmall, Dim, r.X + S(14), r.Y + S(25));
        }

        /* ---------- 底栏 ---------- */

        void DrawFooter(Graphics g)
        {
            Point cur = PointToClient(Cursor.Position);
            Txt(g, "查看日志", _fSmall, _rLog.Contains(cur) ? Accent : Dim, _rLog.X, _rLog.Y + S(3));
            Txt(g, "程序目录", _fSmall, _rDir.Contains(cur) ? Accent : Dim, _rDir.X, _rDir.Y + S(3));
            Txt(g, "风险说明", _fSmall, _rRisk.Contains(cur) ? Orange : Color.FromArgb(176, 156, 108), _rRisk.X, _rRisk.Y + S(3));

            Btn(g, _rRestore, "一键还原", false);
            Btn(g, _rNow, "一键优化", false);
            Btn(g, _rApply, "应用勾选", true);

            string tip = _hint;
            if (tip.Length > 0 && (DateTime.Now - _hintAt).TotalSeconds > 3) tip = "";
            if (tip.Length == 0)
            {
                Point mouse = PointToClient(Cursor.Position);
                if (_rNow.Contains(mouse))
                    tip = "先应用当前勾选，再立刻执行一次优化；右下角会弹窗列出改了什么，随时可一键还原";
                else if (_rApply.Contains(mouse))
                    tip = "应用当前勾选与进程名单，游戏启动时按这套配置自动执行";
                else if (_rRestore.Contains(mouse))
                    tip = "恢复电源计划和服务，并重新打开优化时关掉的浏览器 / 微信等程序";
                else
                    tip = "双击托盘图标或按 Ctrl+Alt+G 可随时打开本界面";
            }
            Txt(g, tip, _fSmall, tip == _hint ? Accent : Dim, S(24), S(598));
        }

        /* ---------- 基础绘制 ---------- */

        void Pill(Graphics g, Rectangle r0, string text, bool on)
        {
            Rectangle r = Feedback(r0);
            FillRound(g, r, r.Height / 2, on ? Color.FromArgb(21, 57, 68) : Card2);
            Stroke(g, r, r.Height / 2, on ? Accent : Line);
            var sz = g.MeasureString(text, _fSmall);
            Txt(g, text, _fSmall, on ? Accent : Dim,
                r.X + (r.Width - (int)sz.Width) / 2, r.Y + (r.Height - (int)sz.Height) / 2);
            Flash(g, r, r0);
        }

        void Btn(Graphics g, Rectangle r0, string text, bool primary)
        {
            Rectangle r = Feedback(r0);
            bool hot = r.Contains(PointToClient(Cursor.Position));
            FillRound(g, r, S(8), primary ? (hot ? Color.FromArgb(56, 224, 250) : Accent)
                                         : (hot ? Color.FromArgb(34, 45, 62) : Card2));
            Stroke(g, r, S(8), primary ? Accent : Line);
            var sz = g.MeasureString(text, _fBtn);
            Txt(g, text, _fBtn, primary ? Color.FromArgb(7, 20, 26) : Fg,
                r.X + (r.Width - (int)sz.Width) / 2, r.Y + (r.Height - (int)sz.Height) / 2);
            Flash(g, r, r0);
        }

        void Check(Graphics g, Rectangle r, bool on, bool big)
        {
            if (on)
            {
                FillRound(g, r, S(5), Accent);
                using (var pen = new Pen(Color.FromArgb(8, 18, 24), Math.Max(1.5f, S(2))))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new PointF[] {
                        new PointF(r.X + r.Width * 0.26f, r.Y + r.Height * 0.52f),
                        new PointF(r.X + r.Width * 0.44f, r.Y + r.Height * 0.70f),
                        new PointF(r.X + r.Width * 0.76f, r.Y + r.Height * 0.30f) });
                }
            }
            else
            {
                FillRound(g, r, S(5), Card2);
                Stroke(g, r, S(5), Line);
            }
        }

        void Bar(Graphics g, Rectangle r, double pct, Color color)
        {
            FillRound(g, r, r.Height / 2, Color.FromArgb(31, 40, 55));
            int w = (int)(r.Width * Math.Max(0, Math.Min(100, pct)) / 100.0);
            if (w <= 0) return;
            FillRound(g, new Rectangle(r.X, r.Y, Math.Max(w, r.Height), r.Height), r.Height / 2, color);
        }

        static void Txt(Graphics g, string s, Font f, Color c, int x, int y)
        {
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y);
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

        /* ---------------- 点击反馈 ---------------- */

        /// <summary>
        /// 统一的点击反馈：按下放大 → 松手回弹，不再有震动。
        /// key 必须传入控件的原始矩形，返回的是实际绘制用的矩形。
        /// </summary>
        Rectangle Feedback(Rectangle key)
        {
            if (key.IsEmpty) return key;
            int grow = 0;
            long now = Environment.TickCount;

            // 按住不放：持续放大
            if (key == _pressed) grow = Math.Max(1, S(2));

            // 松手后的回弹：从最大放大快速收回到 0，形成“弹一下”
            if (!_popRect.IsEmpty && key == _popRect)
            {
                long dt = now - _popAt;
                if (dt >= 0 && dt <= PopMs)
                    grow = Math.Max(grow, (int)Math.Round(2.0 * S(1) * (1 - dt / (double)PopMs)));
            }

            return new Rectangle(key.X - grow, key.Y - grow,
                key.Width + grow * 2, key.Height + grow * 2);
        }

        void Flash(Graphics g, Rectangle draw, Rectangle key)
        {
            if (draw.IsEmpty || _flashRect.IsEmpty || key != _flashRect) return;
            long dt = Environment.TickCount - _flashAt;
            if (dt < 0 || dt > FlashMs) return;
            int a = (int)(84 * (1 - dt / (double)FlashMs));
            if (a <= 0) return;
            using (var p = Round(draw, S(8)))
            using (var b = new SolidBrush(Color.FromArgb(a, 255, 255, 255)))
                g.FillPath(b, p);
        }

        void Pulse(Rectangle r)
        {
            if (r.IsEmpty) return;
            _flashRect = r;
            _flashAt = Environment.TickCount;
            _popRect = r;
            _popAt = _flashAt;

            if (_anim == null)
            {
                _anim = new System.Windows.Forms.Timer();
                _anim.Interval = 30;
                _anim.Tick += delegate
                {
                    long now = Environment.TickCount;
                    if (now - _flashAt > FlashMs + 40
                        && now - _popAt > PopMs + 40)
                    {
                        _anim.Stop();
                        _flashRect = Rectangle.Empty;
                        _popRect = Rectangle.Empty;
                    }
                    Invalidate();
                };
            }
            if (!_anim.Enabled) _anim.Start();
        }

        /* ---------------- 交互 ---------------- */

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                // 关闭确认浮层打开时，只处理浮层里的点击
                if (_closeAsk)
                {
                    Rectangle hit = Hit(e.Location);
                    if (hit.IsEmpty)
                    {
                        _closeAsk = false;
                        Invalidate();
                        base.OnMouseDown(e);
                        return;
                    }
                    _down = e.Location;
                    _moved = false;
                    _pressed = hit;
                    Invalidate();
                    base.OnMouseDown(e);
                    return;
                }

                // HUD 透明度滑块：按下即定位，拖动时实时预览
                if (_page == 4 && _rOpTrack.Contains(e.Location))
                {
                    _opDrag = true;
                    _pressed = Rectangle.Empty;
                    SetOpacityFromX(e.X);
                    base.OnMouseDown(e);
                    return;
                }

                // 点在下拉浮层外面：先收起，再照常处理这次点击
                if (_planOpen && !_rPlanBtn.Contains(e.Location) && HitPlanItem(e.Location).IsEmpty)
                {
                    _planOpen = false;
                    Invalidate();
                }

                _down = e.Location;
                // 关闭 / 最小化按钮虽然落在标题栏范围内，但不能触发拖动，否则点击会被吞掉
                _drag = _rHeader.Contains(e.Location) && !_rClose.Contains(e.Location) && !_rMin.Contains(e.Location);
                _dragX = e.X;
                _dragY = e.Y;
                _moved = false;
                _pressed = Hit(e.Location);
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_opDrag)
            {
                if (e.Button == MouseButtons.Left) SetOpacityFromX(e.X);
                else { _opDrag = false; _app.SaveCfgNow(); Invalidate(); }
                base.OnMouseMove(e);
                return;
            }
            if (_drag && e.Button == MouseButtons.Left)
            {
                if (Math.Abs(e.X - _down.X) > 3 || Math.Abs(e.Y - _down.Y) > 3) _moved = true;
                Left += e.X - _dragX;
                Top += e.Y - _dragY;
                SetHand(false);
            }
            else
            {
                Rectangle h = Hit(e.Location);
                if (h != _hot) { _hot = h; Invalidate(); }
                SetHand(!h.IsEmpty);
            }
            base.OnMouseMove(e);
        }

        /// <summary>可点区域悬停时变成手型，离开即恢复箭头。</summary>
        void SetHand(bool on)
        {
            if (on == _hand) return;
            _hand = on;
            Cursor = on ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                if (_opDrag)
                {
                    _opDrag = false;
                    _app.SaveCfgNow();
                    Invalidate();
                    base.OnMouseUp(e);
                    return;
                }
                Rectangle press = _pressed;
                _pressed = Rectangle.Empty;
                bool wasDrag = _drag;
                _drag = false;
                if (!_moved && !wasDrag && !press.IsEmpty && press == Hit(e.Location))
                    Activate(press, e.Location);
                // 点击可能切了页，悬停区域变了要重新判断光标
                SetHand(!Hit(e.Location).IsEmpty);
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hot = Rectangle.Empty;
            SetHand(false);
            Invalidate();
            base.OnMouseLeave(e);
        }

        Rectangle Hit(Point p)
        {
            // NVIDIA 详情浮层：纯展示，悬停时把点击拦下，避免误触背后的控件
            if (!_rNvTip.IsEmpty && _rNvTip.Contains(p)) return Rectangle.Empty;

            // 关闭确认浮层是最上层，除了卡片本身其余点击一律落空
            if (_closeAsk)
            {
                if (_rCloseMin.Contains(p)) return _rCloseMin;
                if (_rCloseExit.Contains(p)) return _rCloseExit;
                if (_rCloseChk.Contains(p)) return _rCloseChk;
                return _rCloseCard.Contains(p) ? _rCloseCard : Rectangle.Empty;
            }

            // 下拉浮层盖在内容上面，优先命中
            if (_planOpen)
            {
                Rectangle pi = HitPlanItem(p);
                if (!pi.IsEmpty) return pi;
            }

            if (_rClose.Contains(p)) return _rClose;
            if (_rMin.Contains(p)) return _rMin;
            for (int i = 0; i < 5; i++) if (_rTabs[i].Contains(p)) return _rTabs[i];

            if (_rLog.Contains(p)) return _rLog;
            if (_rDir.Contains(p)) return _rDir;
            if (_rRisk.Contains(p)) return _rRisk;
            if (_rApply.Contains(p)) return _rApply;
            if (_rNow.Contains(p)) return _rNow;
            if (_rRestore.Contains(p)) return _rRestore;

            if (_page == 0)
            {
                if (_rHud.Contains(p)) return _rHud;
                if (_rAuto.Contains(p)) return _rAuto;
            }
            else if (_page == 1)
            {
                for (int i = 0; i < 2; i++) if (_rOptTab[i].Contains(p)) return _rOptTab[i];
                if (_optTab == 0)
                {
                    BuildTwView();
                    for (int i = 0; i < 3; i++)
                        for (int k = 0; k < 2; k++)
                            if (_rPresetBtn[i, k].Contains(p)) return _rPresetBtn[i, k];
                    for (int i = 0; i < 6; i++) if (_rGroupTab[i].Contains(p)) return _rGroupTab[i];
                    for (int i = 0; i < _twView.Count && i < 10; i++) if (_rTw[i].Contains(p)) return _rTw[i];
                    if (_rTwApply.Contains(p)) return _rTwApply;
                    if (_rTwRevert.Contains(p)) return _rTwRevert;
                }
                else
                {
                    for (int i = 0; i < OptKeys.Length; i++) if (_rOpts[i].Contains(p)) return _rOpts[i];
                    if (_rExtreme.Contains(p)) return _rExtreme;
                    if (_rTrim.Contains(p)) return _rTrim;
                }
            }
            else if (_page == 2)
            {
                if (_rScan.Contains(p)) return _rScan;
                if (_rAddGame.Contains(p)) return _rAddGame;
                int start = GameStart();
                int rows = Math.Min(_app.Games.Count - start, 8);
                for (int i = 0; i < rows; i++)
                    for (int k = 0; k < 3; k++)
                        if (_rGameBtn[i, k].Contains(p)) return _rGameBtn[i, k];
            }
            else if (_page == 3)
            {
                for (int i = 0; i < GpuMask.Presets.Length; i++) if (_rGpuItem[i].Contains(p)) return _rGpuItem[i];
                if (_rGpuApply.Contains(p)) return _rGpuApply;
                if (_rGpuRevert.Contains(p)) return _rGpuRevert;
            }
            else
            {
                if (_rSetHud.Contains(p)) return _rSetHud;
                if (_rSetAuto.Contains(p)) return _rSetAuto;
                if (_rSetHotkey.Contains(p)) return _rSetHotkey;
                if (_rOpTrack.Contains(p)) return _rOpTrack;
                if (_rResetPos.Contains(p)) return _rResetPos;
                if (_rCloseMode.Contains(p)) return _rCloseMode;
                if (_rPlanBtn.Contains(p)) return _rPlanBtn;
            }
            return Rectangle.Empty;
        }

        void Activate(Rectangle r, Point p)
        {
            Pulse(r);

            if (_closeAsk)
            {
                if (r == _rCloseChk) { _closeRemember = !_closeRemember; Invalidate(); return; }
                if (r == _rCloseMin) { ChooseClose("min"); return; }
                if (r == _rCloseExit) { ChooseClose("exit"); return; }
                return;
            }

            if (r == _rClose) { RequestClose(); return; }
            if (r == _rMin) { Hide(); return; }

            // 电源计划下拉（浮层优先于页面内容）
            for (int i = 0; i < _plans.Count && i < 12; i++)
                if (r == _rPlanItem[i]) { PickPlan(i); return; }
            if (r == _rPlanBtn) { TogglePlanMenu(); return; }

            for (int i = 0; i < 5; i++)
                if (r == _rTabs[i]) { SetPage(i); return; }

            if (r == _rLog) { _app.OpenLogWindow(); return; }
            if (r == _rDir) { _app.OpenDirPath(); return; }
            if (r == _rRisk) { _app.OpenRiskWindow(); return; }
            if (r == _rApply) { Apply(); return; }
            // 先把当前勾选落盘再执行，避免客户勾完直接点一键优化却还是旧配置
            if (r == _rNow) { Apply(); _app.DoManualOptimize(); Hint(_app.LastSummary); return; }
            if (r == _rRestore) { Hint(_app.DoRestore()); return; }

            if (_page == 0)
            {
                if (r == _rHud) { _app.ToggleHudFromGui(); return; }
                if (r == _rAuto) { _app.ToggleAutoStartFromGui(); return; }
            }
            else if (_page == 1)
            {
                for (int i = 0; i < 2; i++)
                    if (r == _rOptTab[i])
                    {
                        _optTab = i;
                        Hint(i == 0 ? "深度优化：点选后批量应用，随时可恢复" : "这些项目在游戏启动时自动执行");
                        Invalidate();
                        return;
                    }

                if (_optTab == 0)
                {
                    for (int i = 0; i < 3; i++)
                        for (int k = 0; k < 2; k++)
                            if (r == _rPresetBtn[i, k]) { PresetAction(i + 1, k == 0); return; }

                    for (int i = 0; i < 6; i++)
                        if (r == _rGroupTab[i]) { _twGroup = i; _twScroll = 0; Invalidate(); return; }

                    for (int i = 0; i < _twView.Count && i < 10; i++)
                        if (r == _rTw[i]) { ToggleSel(_twView[i]); return; }

                    if (r == _rTwApply) { BatchAction(true); return; }
                    if (r == _rTwRevert) { BatchAction(false); return; }
                }
                else
                {
                    for (int i = 0; i < OptKeys.Length; i++)
                        if (r == _rOpts[i]) { _opt[i] = !_opt[i]; return; }
                    if (r == _rExtreme)
                    {
                        _extreme = !_extreme;
                        Hint(_extreme ? "极致模式已开启：除游戏外的可见后台程序都会被关闭（还原时重开）"
                                      : "极致模式已关闭");
                        return;
                    }
                    if (r == _rTrim) { _trimOn = !_trimOn; return; }
                }
            }
            else if (_page == 2)
            {
                if (r == _rScan) { DoScanGames(); return; }
                if (r == _rAddGame) { AddGameDialog(); return; }
                int start = GameStart();
                int rows = Math.Min(_app.Games.Count - start, 8);
                for (int i = 0; i < rows; i++)
                    for (int k = 0; k < 3; k++)
                    {
                        if (r != _rGameBtn[i, k]) continue;
                        var game = _app.Games[start + i];
                        if (k == 0)
                        {
                            if (!_app.LaunchGame(game)) Hint("启动失败：列表里没有该程序的完整路径");
                            else Hint("正在启动 " + game.name);
                        }
                        else if (k == 1) { _app.DoManualOptimize(); Hint("已执行一次优化"); }
                        else
                        {
                            _app.RemoveGame(game);
                            Hint("已移除 " + game.name);
                        }
                        return;
                    }
            }
            else if (_page == 3)
            {
                for (int i = 0; i < GpuMask.Presets.Length; i++)
                    if (r == _rGpuItem[i])
                    {
                        _gpuPick = i;
                        if (_gpuBox.Text.Length > 0) _gpuBox.Text = "";   // 回到预设，清掉自定义
                        _gpuCustomOn = false;
                        Invalidate();
                        return;
                    }
                if (r == _rGpuApply) { DoGpuApply(); return; }
                if (r == _rGpuRevert) { DoGpuRevert(); return; }
            }
            else
            {
                if (r == _rSetHud) { _app.ToggleHudFromGui(); return; }
                if (r == _rSetAuto) { _app.ToggleAutoStartFromGui(); return; }
                if (r == _rSetHotkey) { _app.ToggleHotkeyFromGui(); return; }
                if (r == _rOpTrack) return;   // 滑块在 MouseDown 里处理，这里不用再响应
                if (r == _rResetPos) { _app.ResetHudPosition(); Hint("HUD 位置已重置到左上角"); return; }
                if (r == _rCloseMode)
                {
                    _app.CycleCloseAction();
                    Hint("关闭按钮行为已改为「" + CloseModeText() + "」");
                    return;
                }
                if (r == _rPlanBtn) { TogglePlanMenu(); return; }
            }
        }

        /* ---------------- 深度优化交互 ---------------- */

        void ToggleSel(Tweak t)
        {
            if (!_twSel.Remove(t.Key)) _twSel.Add(t.Key);
        }

        void PresetAction(int level, bool apply)
        {
            var failed = new List<string>();
            int n = apply ? _app.Tw.ApplyLevel(level, failed) : _app.Tw.RevertLevel(level, failed);
            RefreshTweaks(true);
            string msg = (apply ? "「" + TweakSet.LevelNames[level - 1] + "」已应用 " : "「" + TweakSet.LevelNames[level - 1] + "」已恢复 ") + n + " 项";
            if (failed.Count > 0) msg += "，失败 " + failed.Count + " 项（多为需要管理员权限）";
            Hint(msg);
            Invalidate();
        }

        void BatchAction(bool apply)
        {
            if (_twSel.Count == 0) { Hint("先在列表里点选要处理的优化项"); return; }
            var items = new List<Tweak>();
            foreach (var t in _app.Tw.All)
                if (_twSel.Contains(t.Key)) items.Add(t);

            var failed = new List<string>();
            int n = apply ? _app.Tw.ApplyKeys(items, failed) : _app.Tw.RevertKeys(items, failed);
            _twSel.Clear();
            RefreshTweaks(true);
            string msg = (apply ? "已优化 " : "已恢复 ") + n + " 项";
            if (failed.Count > 0) msg += "，失败 " + failed.Count + " 项（多为需要管理员权限）";
            Hint(msg);
            Invalidate();
        }

        /* ---------------- 关闭窗口 ---------------- */

        string CloseModeText()
        {
            string a = _app.Cfg.closeAction;
            return string.IsNullOrEmpty(a) ? "每次询问" : (a == "min" ? "最小化到托盘" : "完全退出");
        }

        /// <summary>点 ×：记住过就直接照做，否则弹浮层让用户选。</summary>
        void RequestClose()
        {
            string act = _app.Cfg.closeAction;
            if (act == "min") { Hide(); return; }
            if (act == "exit") { ExitSoon(); return; }
            _closeAsk = true;
            _closeRemember = false;
            _planOpen = false;
            Invalidate();
        }

        void ChooseClose(string action)
        {
            if (_closeRemember)
            {
                _app.Cfg.closeAction = action;
                _app.SaveCfgNow();
            }
            _closeAsk = false;
            Invalidate();
            if (action == "min") Hide();
            else ExitSoon();
        }

        /// <summary>退出会把窗口 Dispose 掉，放到消息循环下一轮再执行，避免在自己的事件里销毁自己。</summary>
        void ExitSoon()
        {
            try { BeginInvoke((Action)_app.ExitFromGui); }
            catch { _app.ExitFromGui(); }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Alt+F4 / 任务栏关闭也走同一套选择逻辑
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                try { BeginInvoke((Action)RequestClose); }
                catch { }
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (_closeAsk && e.KeyCode == Keys.Escape)
            {
                _closeAsk = false;
                Invalidate();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (_page == 1 && _optTab == 0)
            {
                int rows = (_app.Tw.InGroup(TweakSet.GroupKeys[_twGroup]).Count + 1) / 2;
                if (rows > 5)
                {
                    _twScroll += e.Delta > 0 ? -1 : 1;
                    if (_twScroll < 0) _twScroll = 0;
                    if (_twScroll > rows - 5) _twScroll = rows - 5;
                    Invalidate();
                }
            }
            else if (_page == 2)
            {
                if (_app.Games.Count > 8)
                {
                    _gameScroll += e.Delta > 0 ? -1 : 1;
                    int max = _app.Games.Count - 8;
                    if (_gameScroll < 0) _gameScroll = 0;
                    if (_gameScroll > max) _gameScroll = max;
                    Invalidate();
                }
            }
            base.OnMouseWheel(e);
        }

        void DoScanGames()
        {
            int n = _app.ScanGames();
            Hint(n > 0 ? "扫描完成，新增 " + n + " 个游戏" : "没有找到新游戏，可用「添加游戏」手动补充");
        }

        void AddGameDialog()
        {
            using (var d = new OpenFileDialog())
            {
                d.Title = "选择游戏主程序";
                d.Filter = "可执行文件 (*.exe)|*.exe";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string err = _app.AddGamePath(d.FileName);
                Hint(err == null ? "已添加 " + Path.GetFileName(d.FileName) : "添加失败：" + err);
            }
        }

        void Apply()
        {
            Cfg cfg = _app.Cfg;
            cfg.optimize.Clear();
            for (int i = 0; i < OptKeys.Length; i++)
                if (_opt[i]) cfg.optimize.Add(OptKeys[i]);
            cfg.trimOnGame = _trimOn;
            if (_extreme) cfg.optimize.Add("extreme");
            _app.SaveCfgNow();
            Hint("已应用勾选：游戏启动时自动执行；想立刻生效请点「一键优化」");
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _t.Stop();
            _t.Dispose();
            if (_anim != null) { _anim.Stop(); _anim.Dispose(); }
            if (_gpuBox != null) _gpuBox.Dispose();
            _fTitle.Dispose(); _fSub.Dispose(); _fCardTitle.Dispose(); _fVal.Dispose();
            _fSmall.Dispose(); _fBody.Dispose(); _fBtn.Dispose(); _fRow.Dispose(); _fStat.Dispose();
            base.OnFormClosed(e);
        }
    }
}

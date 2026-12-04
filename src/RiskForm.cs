// 风险说明窗口：把每个功能会改什么、可能有什么后果讲清楚，用户点开就能看完。
using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace GpxBg
{
    class RiskForm : Form
    {
        static readonly Color R_Bg = Color.FromArgb(11, 15, 23);
        static readonly Color R_Head = Color.FromArgb(14, 21, 31);
        static readonly Color R_Box = Color.FromArgb(13, 18, 27);
        static readonly Color R_Fg = Color.FromArgb(230, 237, 247);
        static readonly Color R_Dim = Color.FromArgb(132, 148, 172);
        static readonly Color R_Text = Color.FromArgb(202, 212, 228);
        static readonly Color R_Accent = Color.FromArgb(34, 211, 238);

        public RiskForm()
        {
            Text = "DT 游戏助手 - 风险说明";
            ClientSize = new Size(760, 640);
            Native.CenterOnPrimary(this);
            BackColor = R_Bg;
            MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.None;   // 手写坐标，别让字体缩放把按钮挤出窗口
            Font = new Font("Microsoft YaHei UI", 9f);

            var head = new Panel();
            head.Bounds = new Rectangle(0, 0, 760, 78);
            head.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            head.BackColor = R_Head;
            Controls.Add(head);

            var title = new Label();
            title.Text = "风险说明与使用须知";
            title.Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
            title.ForeColor = R_Fg;
            title.AutoSize = true;
            title.Location = new Point(20, 12);
            head.Controls.Add(title);

            var sub = new Label();
            sub.Text = "下面写清楚每个功能会改什么、可能带来什么后果 —— 所有改动都会先备份，都能回滚";
            sub.Font = new Font("Microsoft YaHei UI", 8.5f);
            sub.ForeColor = R_Dim;
            sub.AutoSize = true;
            sub.Location = new Point(20, 44);
            head.Controls.Add(sub);

            var tb = new TextBox();
            tb.Bounds = new Rectangle(16, 92, 728, 470);
            tb.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            tb.Multiline = true;
            tb.ReadOnly = true;
            tb.ScrollBars = ScrollBars.Vertical;
            tb.WordWrap = true;
            tb.BorderStyle = BorderStyle.FixedSingle;
            tb.BackColor = R_Box;
            tb.ForeColor = R_Text;
            tb.Font = new Font("Microsoft YaHei UI", 9.5f);
            tb.Text = Body();
            tb.SelectionStart = 0;
            tb.ScrollToCaret();
            Controls.Add(tb);

            var ok = new Button();
            ok.Text = "我知道了";
            ok.Bounds = new Rectangle(604, 24, 120, 34);
            ok.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            ok.FlatStyle = FlatStyle.Flat;
            ok.FlatAppearance.BorderSize = 0;
            ok.BackColor = R_Accent;
            ok.ForeColor = Color.FromArgb(7, 20, 26);
            ok.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            ok.Cursor = Cursors.Hand;
            ok.Click += delegate { Close(); };
            head.Controls.Add(ok);

            AcceptButton = ok;
        }

        static string Body()
        {
            var sb = new StringBuilder();
            Line(sb, "【一、深度优化（注册表 / 系统服务）】");
            Line(sb, "  · 改动范围：30 多项注册表值、部分 Windows 服务的启动类型、电源与网络参数。");
            Line(sb, "  · 安全网：每一项在第一次修改前都会把原值写进 data\\bg-tweak-backup.txt，");
            Line(sb, "    点「恢复选中」或底部「一键还原」会按原值写回，删掉这个文件就无法还原，请勿手改。");
            Line(sb, "  · 可能的影响：");
            Line(sb, "    - 关闭「Windows 搜索索引 / SysMain / Xbox 服务 / 遥测」后，对应的搜索、预读、");
            Line(sb, "      Xbox 游戏、诊断上报会停止工作（恢复后可用）。");
            Line(sb, "    - 「禁用休眠」会删掉 hiberfil.sys，休眠与混合睡眠失效，可释放与内存等大的磁盘空间。");
            Line(sb, "    - 「HAGS / ULPS / 关闭 MPO / 禁止 CPU 降频」需重启才生效，个别机器上可能造成");
            Line(sb, "      显卡驱动异常、画面闪烁或笔记本温度升高，出现异常请立刻恢复该项。");
            Line(sb, "    - 「禁用快速启动 / 更新不自动重启」会改变系统默认行为，装驱动或系统更新时要留意。");
            Line(sb, "  · 标了「需管理员」的项目在普通权限下会直接失败，不会写一半。");
            Line(sb);
            Line(sb, "【二、显卡伪装】");
            Line(sb, "  · 只改 3 个显示名（DriverDesc / AdapterString / ChipType），不改硬件 ID、");
            Line(sb, "    不替换驱动文件，也不影响实际性能。");
            Line(sb, "  · 风险：依赖显卡型号的软件会读到假型号 —— 游戏画质预设、部分跑分/检测工具、");
            Line(sb, "    个别反作弊的硬件白名单；伪装后这些可能出现误判或异常。");
            Line(sb, "  · 改完设备管理器可能短暂显示异常，禁用再启用该显卡或重启即可恢复显示。");
            Line(sb, "  · 原值备份在 data\\bg-gpu-backup.txt，点「恢复原样」按原值写回。");
            Line(sb);
            Line(sb, "【三、关闭后台程序】");
            Line(sb, "  · 只清理「无可见窗口、启动很久、又占内存」的无效后台；");
            Line(sb, "    浏览器 / 聊天 / 网盘 / 影音 / 下载器等常用软件一律不关，");
            Line(sb, "    当前前台窗口的程序、系统关键进程、本程序自身也都在保护名单里。");
            Line(sb, "  · 这些被关的都是长时间没人用的后台，一般不会有未保存的内容；");
            Line(sb, "    若仍有担心，可在优化前先保存工作。");
            Line(sb);
            Line(sb, "【四、结束指定进程】");
            Line(sb, "  · 按你填写的进程名直接强制结束，不会再询问；名字填错可能误杀同类程序。");
            Line(sb);
            Line(sb, "【五、电源计划】");
            Line(sb, "  · 切成「高性能 / 卓越性能」会增加功耗与发热，笔记本续航明显下降；");
            Line(sb, "  · 游戏退出时会自动还原成切换前的计划，不会一直留在高性能。");
            Line(sb);
            Line(sb, "【六、通用说明】");
            Line(sb, "  · 本程序不注入游戏进程、不联网、不修改游戏文件；所有改动都可以回滚。");
            Line(sb, "  · 优化效果因机器而异，不是每一项都有明显收益，可以按分类只开需要的。");
            Line(sb, "  · 出现任何异常，先点底部「一键还原」，再逐个应用优化项来定位问题。");
            Line(sb, "  · 第一次使用建议先创建一次系统还原点，作为最后一道保险。");
            return sb.ToString();
        }

        static void Line(StringBuilder sb)
        {
            sb.AppendLine();
        }

        static void Line(StringBuilder sb, string text)
        {
            sb.AppendLine(text);
        }
    }
}

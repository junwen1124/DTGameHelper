// DT 游戏助手（DTGameHelper）
// 目标：常驻后台、极低占用、低功耗。纯 .NET Framework 4.x + WinForms + PDH，无任何第三方依赖。
// 功能：主界面（监控 + 优化项勾选）/ 托盘常驻 / 游戏进程监听 / 自动优化与还原 / 可选桌面 HUD / 开机自启。
// 编译：build-exe.cmd（用系统自带 csc.exe，无需 VS/SDK）
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GpxBg
{
    /* ============================ 原生调用 ============================ */

    static class Native
    {
        [DllImport("psapi.dll")]
        public static extern bool EmptyWorkingSet(IntPtr hProcess);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr h);
        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int index);

        /// <summary>
        /// PerMonitorV2 下 WinForms 自带的 CenterScreen 拿虚拟化坐标计算，窗口会偏到角落。
        /// 这里直接用主屏物理分辨率（PMv2 进程里 GetSystemMetrics 返回物理像素）手动居中。
        /// </summary>
        public static void CenterOnPrimary(Form f)
        {
            f.StartPosition = FormStartPosition.Manual;
            int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
            f.Location = new Point(Math.Max(0, (sw - f.Width) / 2), Math.Max(0, (sh - f.Height) / 2));
        }

        [DllImport("imm32.dll")]
        public static extern bool ImmDisableIME(int idThread);

        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        public static void Mem(out int totalMB, out int availMB)
        {
            totalMB = 0;
            availMB = 0;
            try
            {
                var m = new MEMORYSTATUSEX();
                m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (!GlobalMemoryStatusEx(ref m)) return;
                totalMB = (int)(m.ullTotalPhys / 1048576UL);
                availMB = (int)(m.ullAvailPhys / 1048576UL);
            }
            catch { }
        }

        /// <summary>把自己不需要的物理页交还系统（只影响工作集，不改变真实堆占用）</summary>
        public static void TrimSelf()
        {
            try
            {
                IntPtr h = Process.GetCurrentProcess().Handle;
                EmptyWorkingSet(h);
            }
            catch { }
        }
    }

    /* ============================ 内存诊断 ============================ */
    // 平时不产生任何开销（On=false 时直接返回）。需要排查占用时：
    //   set GPXBG_TRACE=1 后启动，各阶段占用会写入 data/bg-mem.log

    static class Diag
    {
        public static readonly bool On = Environment.GetEnvironmentVariable("GPXBG_TRACE") == "1";
        public static string Path = null;
        public static void T(string tag)
        {
            if (!On || Path == null) return;
            try
            {
                var p = Process.GetCurrentProcess();
                p.Refresh();
                string s = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + tag.PadRight(8)
                    + " WS=" + (p.WorkingSet64 / 1048576) + "MB"
                    + " Priv=" + (p.PrivateMemorySize64 / 1048576) + "MB"
                    + " VM=" + (p.VirtualMemorySize64 / 1048576) + "MB"
                    + " Heap=" + (GC.GetTotalMemory(false) / 1048576) + "MB";
                File.AppendAllText(Path, s + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
    }

    /* ============================ PDH 计数器 ============================ */

    static class Pdh
    {
        [StructLayout(LayoutKind.Sequential)]
        struct FMT { public uint status; public double value; }
        [StructLayout(LayoutKind.Sequential)]
        struct ITEM { public IntPtr name; public uint status; public double value; }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhOpenQueryW(string src, IntPtr ud, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhAddEnglishCounterW(IntPtr q, string path, IntPtr ud, out IntPtr c);
        [DllImport("pdh.dll")]
        static extern uint PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")]
        static extern uint PdhGetFormattedCounterValue(IntPtr c, uint fmt, out uint t, ref FMT v);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhGetFormattedCounterArrayW(IntPtr c, uint fmt, ref uint size, out uint count, IntPtr buf);

        const uint FMT_DOUBLE = 0x00000200;
        static IntPtr q = IntPtr.Zero;
        static IntPtr cCpu = IntPtr.Zero, cGpu = IntPtr.Zero;
        public static bool Ok = false;

        static void Add(string path, out IntPtr c)
        {
            c = IntPtr.Zero;
            if (q == IntPtr.Zero) return;
            uint r = PdhAddEnglishCounterW(q, path, IntPtr.Zero, out c);
            if (r != 0) c = IntPtr.Zero;
        }

        public static bool Init()
        {
            if (q != IntPtr.Zero) return Ok;
            if (PdhOpenQueryW(null, IntPtr.Zero, out q) != 0) { q = IntPtr.Zero; return false; }
            Add("\\Processor(_Total)\\% Processor Time", out cCpu);
            Add("\\GPU Engine(*)\\Utilization Percentage", out cGpu);
            PdhCollectQueryData(q);
            PdhCollectQueryData(q);
            Ok = true;
            return true;
        }

        public static void Collect()
        {
            if (q == IntPtr.Zero) Init();
            if (q != IntPtr.Zero) PdhCollectQueryData(q);
        }

        public static double Cpu()
        {
            if (cCpu == IntPtr.Zero) return 0;
            FMT v = new FMT();
            uint t;
            if (PdhGetFormattedCounterValue(cCpu, FMT_DOUBLE, out t, ref v) != 0) return 0;
            return v.value;
        }

        /// GPU 3D：同一引擎下多进程求和后取最大（与任务管理器「3D」列口径接近）
        public static double Gpu()
        {
            if (cGpu == IntPtr.Zero) return 0;
            uint size = 0, count = 0;
            PdhGetFormattedCounterArrayW(cGpu, FMT_DOUBLE, ref size, out count, IntPtr.Zero);
            if (size == 0) return 0;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(cGpu, FMT_DOUBLE, ref size, out count, buf) != 0) return 0;
                int stride = Marshal.SizeOf(typeof(ITEM));
                _gpuAcc.Clear();
                for (int i = 0; i < count; i++)
                {
                    ITEM it = (ITEM)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + i * stride), typeof(ITEM));
                    string n = it.name == IntPtr.Zero ? "" : Marshal.PtrToStringUni(it.name);
                    if (n.IndexOf("engtype_3D", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    uint st = it.status & 0x3FFFFFFF;
                    if (st != 0 && st != 1) continue;
                    int k = n.IndexOf("_luid_");
                    string key = k > 0 ? n.Substring(k) : n;
                    double cur;
                    _gpuAcc.TryGetValue(key, out cur);
                    _gpuAcc[key] = cur + it.value;
                }
                double max = 0;
                foreach (double v in _gpuAcc.Values) if (v > max) max = v;
                return max > 100 ? 100 : max;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /* ---------- 磁盘 / 网络（只在主界面打开时才加，托盘常驻不加载） ---------- */

        static IntPtr cDiskR, cDiskW, cNetRx, cNetTx, cVram;
        static bool _ext;

        // 采样用到的临时容器复用，避免每秒都 new Dictionary/数组（减少 GC 抖动与工作集波动）
        static readonly Dictionary<string, double> _gpuAcc = new Dictionary<string, double>();
        static readonly string[] NetExclude = { "Loopback", "isatap", "Pseudo" };

        public static void InitExtended()
        {
            if (!Init() || _ext) return;
            Add("\\PhysicalDisk(_Total)\\Disk Read Bytes/sec", out cDiskR);
            Add("\\PhysicalDisk(_Total)\\Disk Write Bytes/sec", out cDiskW);
            Add("\\Network Interface(*)\\Bytes Received/sec", out cNetRx);
            Add("\\Network Interface(*)\\Bytes Sent/sec", out cNetTx);
            Add("\\GPU Adapter Memory(*)\\Dedicated Usage", out cVram);
            PdhCollectQueryData(q);
            _ext = true;
        }

        /// <summary>独显已用显存（MB），多卡累加</summary>
        public static double VramMB()
        {
            return SumArray(cVram, null) / 1048576.0;
        }

        static double Val(IntPtr c)
        {
            if (c == IntPtr.Zero || q == IntPtr.Zero) return 0;
            FMT v = new FMT();
            uint t;
            if (PdhGetFormattedCounterValue(c, FMT_DOUBLE, out t, ref v) != 0) return 0;
            return v.value;
        }

        static double SumArray(IntPtr c, string[] exclude)
        {
            if (c == IntPtr.Zero) return 0;
            uint size = 0, count = 0;
            PdhGetFormattedCounterArrayW(c, FMT_DOUBLE, ref size, out count, IntPtr.Zero);
            if (size == 0) return 0;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(c, FMT_DOUBLE, ref size, out count, buf) != 0) return 0;
                int stride = Marshal.SizeOf(typeof(ITEM));
                double sum = 0;
                for (int i = 0; i < count; i++)
                {
                    ITEM it = (ITEM)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + i * stride), typeof(ITEM));
                    if (exclude != null && exclude.Length > 0)
                    {
                        string n = it.name == IntPtr.Zero ? "" : Marshal.PtrToStringUni(it.name);
                        bool skip = false;
                        for (int k = 0; k < exclude.Length; k++)
                            if (n.IndexOf(exclude[k], StringComparison.OrdinalIgnoreCase) >= 0) { skip = true; break; }
                        if (skip) continue;
                    }
                    uint st = it.status & 0x3FFFFFFF;
                    if (st != 0 && st != 1) continue;
                    sum += it.value;
                }
                return sum;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public static void Disk(out double readMB, out double writeMB)
        {
            readMB = Val(cDiskR) / 1048576.0;
            writeMB = Val(cDiskW) / 1048576.0;
        }

        public static void Net(out double rxKB, out double txKB)
        {
            rxKB = SumArray(cNetRx, NetExclude) / 1024.0;
            txKB = SumArray(cNetTx, NetExclude) / 1024.0;
        }
    }

    /* ============================ 迷你 JSON ============================ */
    // 只实现本项目需要的部分，避免加载 System.Web（可省 10MB+ 私有内存）

    static class Json
    {
        public static object Parse(string s)
        {
            int i = 0;
            object v = ParseValue(s, ref i);
            return v;
        }

        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
        }

        static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ParseObject(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't') { i += 4; return true; }
            if (c == 'f') { i += 5; return false; }
            if (c == 'n') { i += 4; return null; }
            return ParseNumber(s, ref i);
        }

        static Dictionary<string, object> ParseObject(string s, ref int i)
        {
            var d = new Dictionary<string, object>();
            i++; // {
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length) break;
                if (s[i] == '}') { i++; break; }
                if (s[i] == ',') { i++; continue; }
                string k = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ':') i++;
                object v = ParseValue(s, ref i);
                if (k != null) d[k] = v;
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') i++;
            }
            return d;
        }

        static List<object> ParseArray(string s, ref int i)
        {
            var list = new List<object>();
            i++; // [
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length) break;
                if (s[i] == ']') { i++; break; }
                if (s[i] == ',') { i++; continue; }
                list.Add(ParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') i++;
            }
            return list;
        }

        static string ParseString(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') return null;
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') break;
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                if (e == 'n') sb.Append('\n');
                else if (e == 'r') sb.Append('\r');
                else if (e == 't') sb.Append('\t');
                else if (e == 'b') sb.Append('\b');
                else if (e == 'f') sb.Append('\f');
                else if (e == 'u')
                {
                    if (i + 4 <= s.Length)
                    {
                        int code = Convert.ToInt32(s.Substring(i, 4), 16);
                        sb.Append((char)code);
                        i += 4;
                    }
                }
                else sb.Append(e);
            }
            return sb.ToString();
        }

        static object ParseNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && ("-+.0123456789eE".IndexOf(s[i]) >= 0)) i++;
            string t = s.Substring(start, i - start);
            double d;
            if (double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) return d;
            return null;
        }

        public static string Esc(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public static string Str(Dictionary<string, object> d, string key, string def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return def;
        }

        public static bool Bool(Dictionary<string, object> d, string key, bool def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                if (v is bool) return (bool)v;
                string s = Convert.ToString(v);
                return string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) || s == "1";
            }
            return def;
        }

        public static double Num(Dictionary<string, object> d, string key, double def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                double r;
                if (double.TryParse(Convert.ToString(v), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r)) return r;
            }
            return def;
        }

        public static int Int(Dictionary<string, object> d, string key, int def)
        {
            return (int)Num(d, key, def);
        }

        public static List<object> Arr(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v))
            {
                var l = v as List<object>;
                if (l != null) return l;
            }
            return new List<object>();
        }

        public static Dictionary<string, object> Obj(object o)
        {
            return o as Dictionary<string, object>;
        }

        public static List<string> StrList(Dictionary<string, object> d, string key)
        {
            var res = new List<string>();
            foreach (var o in Arr(d, key))
            {
                if (o == null) continue;
                string s = Convert.ToString(o);
                if (!string.IsNullOrEmpty(s)) res.Add(s);
            }
            return res;
        }
    }

    /* ============================ 配置与备份 ============================ */

    class PowerPlan
    {
        public string guid = "";
        public string name = "";
        public bool active;
    }

    class Cfg
    {
        public bool watch = true;
        public bool hud = true;
        public double hudOpacity = 0.80;
        public int hudX = 40;
        public int hudY = 140;
        public bool trimOnGame = false;
        public bool hotkey = true;
        public string closeAction = "";     // 点关闭按钮：空=每次询问 / min=最小化 / exit=退出
        public string powerPlan = "";       // 优化时切换到的电源计划 GUID，空=高性能
        // NVIDIA 驱动设置（只在 optimize 里勾了 nvdrs 时才写，-1 表示这一项不动）
        public int nvPstate = 1;            // 电源管理模式：-1 不改 / 0 自适应 / 1 最高性能 / 5 最佳功率
        public int nvVsync = 0;             // 垂直同步：-1 不改 / 0 强制关闭 / 1 强制开启 / 2 跟随应用
        public int nvPrerender = 1;         // 最大预渲染帧：-1 不改 / 0 应用控制 / 1~4
        public int nvFps = -1;              // 帧率限制：-1 不改 / 0 不限帧 / 其它=帧数上限
        public int nvGsync = 0;             // G-SYNC 应用覆盖：-1 不改 / 0 允许 / 1 强制关闭
        public int nvCudaFb = 1;            // CUDA 系统内存回退：-1 不改 / 0 驱动默认 / 1 偏好无回退 / 2 偏好回退
        public int nvLod = 0;               // 纹理过滤-负 LOD 偏移：-1 不改 / 0 允许 / 1 禁止
        public int nvTrilin = 1;            // 纹理过滤-三线性优化：-1 不改 / 0 关 / 1 开
        public int nvAnisoOpt = 0;          // 纹理过滤-各向异性采样优化：-1 不改 / 0 关 / 1 开
        public int nvTexQuality = 0;        // 纹理过滤-质量：-1 不改 / 0 质量 / 10 性能 / 20 高性能 / -10 高质量
        public int nvThreadOpt = 1;         // 线程优化：-1 不改 / 0 默认 / 1 开 / 2 关
        public List<string> optimize = new List<string>();
        public List<string> games = new List<string>();

        public static Cfg Load(string path)
        {
            var c = new Cfg();
            if (!File.Exists(path)) return c;
            var d = Json.Obj(Json.Parse(File.ReadAllText(path, Encoding.UTF8)));
            if (d == null) return c;
            c.watch = Json.Bool(d, "watch", true);
            c.hud = Json.Bool(d, "hud", true);
            c.hudOpacity = Json.Num(d, "hudOpacity", 0.80);
            c.hudX = Json.Int(d, "hudX", 40);
            c.hudY = Json.Int(d, "hudY", 140);
            c.trimOnGame = Json.Bool(d, "trimOnGame", false);
            c.hotkey = Json.Bool(d, "hotkey", true);
            c.closeAction = Json.Str(d, "closeAction", "");
            c.powerPlan = Json.Str(d, "powerPlan", "");
            c.nvPstate = Json.Int(d, "nvPstate", 1);
            c.nvVsync = Json.Int(d, "nvVsync", 0);
            c.nvPrerender = Json.Int(d, "nvPrerender", 1);
            c.nvFps = Json.Int(d, "nvFps", -1);
            c.nvGsync = Json.Int(d, "nvGsync", 0);
            c.nvCudaFb = Json.Int(d, "nvCudaFb", 1);
            c.nvLod = Json.Int(d, "nvLod", 0);
            c.nvTrilin = Json.Int(d, "nvTrilin", 1);
            c.nvAnisoOpt = Json.Int(d, "nvAnisoOpt", 0);
            c.nvTexQuality = Json.Int(d, "nvTexQuality", 0);
            c.nvThreadOpt = Json.Int(d, "nvThreadOpt", 1);
            c.optimize = Json.StrList(d, "optimize");
            c.games = Json.StrList(d, "games");
            return c;
        }

        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\r\n");
            sb.Append("  \"watch\": ").Append(watch ? "true" : "false").Append(",\r\n");
            sb.Append("  \"hud\": ").Append(hud ? "true" : "false").Append(",\r\n");
            sb.Append("  \"hudOpacity\": ").Append(hudOpacity.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)).Append(",\r\n");
            sb.Append("  \"hudX\": ").Append(hudX).Append(",\r\n");
            sb.Append("  \"hudY\": ").Append(hudY).Append(",\r\n");
            sb.Append("  \"trimOnGame\": ").Append(trimOnGame ? "true" : "false").Append(",\r\n");
            sb.Append("  \"hotkey\": ").Append(hotkey ? "true" : "false").Append(",\r\n");
            sb.Append("  \"closeAction\": \"").Append(Json.Esc(closeAction ?? "")).Append("\",\r\n");
            sb.Append("  \"powerPlan\": \"").Append(Json.Esc(powerPlan ?? "")).Append("\",\r\n");
            sb.Append("  \"nvPstate\": ").Append(nvPstate).Append(",\r\n");
            sb.Append("  \"nvVsync\": ").Append(nvVsync).Append(",\r\n");
            sb.Append("  \"nvPrerender\": ").Append(nvPrerender).Append(",\r\n");
            sb.Append("  \"nvFps\": ").Append(nvFps).Append(",\r\n");
            sb.Append("  \"nvGsync\": ").Append(nvGsync).Append(",\r\n");
            sb.Append("  \"nvCudaFb\": ").Append(nvCudaFb).Append(",\r\n");
            sb.Append("  \"nvLod\": ").Append(nvLod).Append(",\r\n");
            sb.Append("  \"nvTrilin\": ").Append(nvTrilin).Append(",\r\n");
            sb.Append("  \"nvAnisoOpt\": ").Append(nvAnisoOpt).Append(",\r\n");
            sb.Append("  \"nvTexQuality\": ").Append(nvTexQuality).Append(",\r\n");
            sb.Append("  \"nvThreadOpt\": ").Append(nvThreadOpt).Append(",\r\n");
            sb.Append("  \"optimize\": [").Append(JoinQuoted(optimize)).Append("],\r\n");
            sb.Append("  \"games\": [").Append(JoinQuoted(games)).Append("]\r\n");
            sb.Append("}\r\n");
            return sb.ToString();
        }

        internal static string JoinQuoted(List<string> list)
        {
            var parts = new List<string>();
            foreach (var s in list) parts.Add("\"" + Json.Esc(s) + "\"");
            return string.Join(", ", parts.ToArray());
        }
    }

    class Backup
    {
        public string prevPlan = "";
        public Dictionary<string, string> reg = new Dictionary<string, string>();
        public List<string> services = new List<string>();   // 优化时停掉的服务，还原时拉起
        public List<string> relaunch = new List<string>();   // 优化时关掉的程序，还原时重新启动
        // NVIDIA 驱动设置的原始值，每条格式：游戏路径(空=全局) | 设置ID | 1=原来有值/0=原来没有 | 原值
        public List<string> nv = new List<string>();

        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{ \"prevPlan\": \"").Append(Json.Esc(prevPlan)).Append("\", \"reg\": {");
            bool first = true;
            foreach (var kv in reg)
            {
                if (!first) sb.Append(", ");
                first = false;
                sb.Append("\"").Append(Json.Esc(kv.Key)).Append("\": \"").Append(Json.Esc(kv.Value)).Append("\"");
            }
            sb.Append("}, \"services\": [").Append(Cfg.JoinQuoted(services));
            sb.Append("], \"relaunch\": [").Append(Cfg.JoinQuoted(relaunch));
            sb.Append("], \"nv\": [").Append(Cfg.JoinQuoted(nv)).Append("] }");
            return sb.ToString();
        }

        public static Backup Load(string path)
        {
            var b = new Backup();
            if (!File.Exists(path)) return null;
            var d = Json.Obj(Json.Parse(File.ReadAllText(path, Encoding.UTF8)));
            if (d == null) return b;
            b.prevPlan = Json.Str(d, "prevPlan", "");
            object regObj;
            if (d.TryGetValue("reg", out regObj))
            {
                var rd = Json.Obj(regObj);
                if (rd != null)
                    foreach (var kv in rd) b.reg[kv.Key] = kv.Value == null ? "__ABSENT__" : Convert.ToString(kv.Value);
            }
            b.services = Json.StrList(d, "services");
            b.relaunch = Json.StrList(d, "relaunch");
            b.nv = Json.StrList(d, "nv");
            return b;
        }
    }

    class GameEntry
    {
        public string name;
        public string exe;   // 进程名，用于监听
        public string path;  // 完整路径，用于启动（可能为空）
    }

    /* ============================ HUD 窗 ============================ */

    class HudForm : Form
    {
        public bool ClickThrough = false;
        readonly Process _self = Process.GetCurrentProcess();
        double _cpu, _gpu, _ramPct;
        int _ramUsedMB, _ramTotalMB, _ownMB;

        // 绘制资源只建一次，避免每秒刷新时反复 new Font/Brush（省 GDI 句柄与堆抖动）
        static readonly Font FTitle = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        static readonly Font FLabel = new Font("Microsoft YaHei UI", 7.5f);
        static readonly Font FVal = new Font("Consolas", 9f, FontStyle.Bold);
        static readonly SolidBrush BrWhite = new SolidBrush(Color.FromArgb(236, 240, 248));
        static readonly SolidBrush BrDim = new SolidBrush(Color.FromArgb(130, 142, 162));
        GraphicsPath _frame;
        readonly Cfg _cfg;
        public event EventHandler Moved;
        public event EventHandler HideRequested;

        public HudForm(Cfg cfg)
        {
            _cfg = cfg;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(8, 11, 18);
            ClientSize = new Size(228, 96);
            Location = new Point(cfg.hudX, cfg.hudY);
            // 不用整窗 Opacity：那样文字会跟着一起变淡。改成分层窗口，只让背景按比例透明。
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);

            int t0, a0;
            Native.Mem(out t0, out a0);
            _ramTotalMB = t0;

            var menu = new ContextMenuStrip();
            var miLock = new ToolStripMenuItem("鼠标穿透（锁定位置）");
            miLock.Click += delegate
            {
                SetClickThrough(!ClickThrough);
                miLock.Checked = ClickThrough;
            };
            var miHide = new ToolStripMenuItem("关闭 HUD（托盘可再打开）");
            miHide.Click += delegate
            {
                Hide();
                if (HideRequested != null) HideRequested(this, EventArgs.Empty);
            };
            menu.Items.Add(miLock);
            menu.Items.Add(miHide);
            ContextMenuStrip = menu;

            bool drag = false; int dx = 0, dy = 0;
            MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) { drag = true; dx = Cursor.Position.X - Left; dy = Cursor.Position.Y - Top; }
            };
            MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (drag) { Left = Cursor.Position.X - dx; Top = Cursor.Position.Y - dy; }
            };
            MouseUp += delegate
            {
                if (!drag) return;
                drag = false;
                // 记住新位置，下次启动还在原地
                _cfg.hudX = Left;
                _cfg.hudY = Top;
                if (Moved != null) Moved(this, EventArgs.Empty);
            };

            var t = new System.Windows.Forms.Timer();
            t.Interval = 1000;
            t.Tick += delegate { Refresh_(); };
            t.Start();
            Shown += delegate { Refresh_(); };
        }

        /// <summary>鼠标穿透：窗口不再接收点击，需要时可由托盘菜单解除</summary>
        public void SetClickThrough(bool on)
        {
            ClickThrough = on;
            if (!IsHandleCreated) return;
            int ex = Native.GetWindowLong(Handle, -20);
            if (on) Native.SetWindowLong(Handle, -20, ex | 0x80000 | 0x20);
            else Native.SetWindowLong(Handle, -20, ex & ~0x20);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        void Refresh_()
        {
            if (!Visible) return;
            Pdh.Collect();
            _cpu = Pdh.Cpu();
            _gpu = Pdh.Gpu();
            int total, avail;
            Native.Mem(out total, out avail);
            _ramTotalMB = total;
            if (total > 0)
            {
                _ramUsedMB = total - avail;
                _ramPct = _ramUsedMB * 100.0 / total;
            }
            // Process 会缓存属性值，不 Refresh 拿到的是旧数据
            try { _self.Refresh(); _ownMB = (int)(_self.WorkingSet64 / 1048576); } catch { }
            ApplyLayered();
        }

        /* ---- 分层窗口：背景按透明度变淡，文字保持不透明 ---- */

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int CX, CY; public SIZE(int w, int h) { CX = w; CY = h; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObj);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80000;   // WS_EX_LAYERED：必须建窗时就带上，Show 时不会被 WinForms 覆盖
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int ex = Native.GetWindowLong(Handle, -20);
            Native.SetWindowLong(Handle, -20, ex | 0x80000);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        Bitmap _buf;
        Graphics _bufG;

        /// <summary>把当前画面合成到分层窗口：背景半透明，数字与文字始终不透明。</summary>
        void ApplyLayered()
        {
            if (!IsHandleCreated) return;
            int w = Width, h = Height;
            if (w <= 0 || h <= 0) return;

            // 缓冲位图复用，避免每秒刷新都堆一块新内存
            if (_buf == null || _buf.Width != w || _buf.Height != h)
            {
                if (_bufG != null) { _bufG.Dispose(); _bufG = null; }
                if (_buf != null) { _buf.Dispose(); _buf = null; }
                _buf = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                _bufG = Graphics.FromImage(_buf);
                _bufG.SmoothingMode = SmoothingMode.AntiAlias;
                // 透明底上用 ClearType 会有彩边，这里用抗锯齿灰度
                _bufG.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            }
            _bufG.Clear(Color.Transparent);
            DrawHud(_bufG);

            IntPtr screen = GetDC(IntPtr.Zero);
            IntPtr mem = CreateCompatibleDC(screen);
            IntPtr hbmp = _buf.GetHbitmap(Color.FromArgb(0));
            IntPtr old = SelectObject(mem, hbmp);
            var size = new SIZE(w, h);
            var src = new POINT(0, 0);
            var dst = new POINT(Left, Top);
            var blend = new BLENDFUNCTION();
            blend.BlendOp = 0; blend.BlendFlags = 0; blend.SourceConstantAlpha = 255; blend.AlphaFormat = 1;
            UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2);
            SelectObject(mem, old);
            DeleteObject(hbmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_bufG != null) { _bufG.Dispose(); _bufG = null; }
                if (_buf != null) { _buf.Dispose(); _buf = null; }
            }
            base.Dispose(disposing);
        }

        /// <summary>透明度滑块变化时调用：只让背景变淡，字不受影响。</summary>
        public void ApplyAlpha() { ApplyLayered(); }

        static void DrawText(Graphics g, string s, Font f, Brush br, int x, int y)
        {
            // 亮色桌面/壁纸下也能看清：先描一层淡黑再画正文
            using (var sh = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
                g.DrawString(s, f, sh, x + 1, y + 1);
            g.DrawString(s, f, br, x, y);
        }

        void DrawHud(Graphics g)
        {
            int w = Width, h = Height;
            int alpha = (int)Math.Round(255 * Math.Max(0.30, Math.Min(1.0, _cfg.hudOpacity)));

            if (_frame == null) _frame = RoundRect(new Rectangle(0, 0, w - 1, h - 1), 14);
            using (var bg = new SolidBrush(Color.FromArgb(alpha, 10, 14, 22)))
                g.FillPath(bg, _frame);
            using (var pen = new Pen(Color.FromArgb(Math.Min(255, alpha + 28), 255, 255, 255)))
                g.DrawPath(pen, _frame);
            using (var accent = new SolidBrush(Color.FromArgb(alpha, 34, 211, 238)))
                g.FillRectangle(accent, 1, 10, 3, h - 21);

            DrawText(g, "DT 监控", FTitle, BrWhite, 12, 7);
            DrawText(g, _ramTotalMB > 0 ? ("内存 " + _ramPct.ToString("0") + "%") : "内存 --", FLabel, BrDim, 12, 26);

            DrawBar(g, 82, 8, 62, 8, _cpu, Color.FromArgb(34, 211, 238), alpha);
            DrawText(g, _cpu.ToString("0") + "%", FVal, BrWhite, 150, 3);
            DrawText(g, "CPU", FLabel, BrDim, 198, 4);

            DrawBar(g, 82, 26, 62, 8, _gpu, Color.FromArgb(74, 222, 128), alpha);
            DrawText(g, _gpu.ToString("0") + "%", FVal, BrWhite, 150, 21);
            DrawText(g, "GPU", FLabel, BrDim, 198, 22);

            DrawBar(g, 12, 44, 132, 7, _ramPct, Color.FromArgb(251, 146, 60), alpha);
            DrawText(g, _ramTotalMB > 0 ? ((_ramUsedMB / 1024.0).ToString("0.0") + "G") : "--", FLabel, BrDim, 150, 40);
            DrawText(g, "RAM", FLabel, BrDim, 198, 40);

            DrawText(g, "自身 " + _ownMB + "MB", FLabel, BrDim, 12, 58);
            DrawText(g, DateTime.Now.ToString("HH:mm:ss"), FVal, BrDim, 162, 55);
        }

        static void DrawBar(Graphics g, int x, int y, int w, int h, double pct, Color color, int alpha)
        {
            using (var track = new SolidBrush(Color.FromArgb(Math.Max(20, alpha / 2), 26, 32, 46)))
                g.FillRectangle(track, x, y, w, h);
            int fw = (int)(w * Math.Max(0, Math.Min(100, pct)) / 100.0);
            if (fw <= 0) return;
            using (var bar = new SolidBrush(Color.FromArgb(alpha, color)))
                g.FillRectangle(bar, x, y, fw, h);
        }

        static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseAllFigures();
            return p;
        }
    }

    /* ============================ 主界面 ============================ */
    // 全自绘：只保留显卡伪装一个 TextBox 子控件，窗口关闭即 Dispose，
    // 所以常驻内存仍然只有托盘那一份。

    /* ============================ 全局热键 ============================ */

    class HotKeyForm : NativeWindow
    {
        public EventHandler Pressed;
        const int WM_HOTKEY = 0x0312;
        const int HotId = 0x4750;

        public bool Register()
        {
            var cp = new CreateParams();
            cp.Caption = "DTGameHelper_HotKey";
            cp.Style = unchecked((int)0x80000000); // WS_POPUP
            cp.ExStyle = 0x00000080;               // WS_EX_TOOLWINDOW，不进任务栏
            cp.X = -2000;
            cp.Y = -2000;
            cp.Width = 1;
            cp.Height = 1;
            CreateHandle(cp);
            // MOD_ALT | MOD_CONTROL + G
            return Native.RegisterHotKey(Handle, HotId, 0x0001 | 0x0002, 0x47);
        }

        public void Unregister()
        {
            try { Native.UnregisterHotKey(Handle, HotId); } catch { }
            try { DestroyHandle(); } catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && Pressed != null) Pressed(this, EventArgs.Empty);
            base.WndProc(ref m);
        }
    }

    /* ============================ 日志窗口 ============================ */

    class LogForm : Form
    {
        public LogForm(string path)
        {
            Text = "DT 运行日志";
            ClientSize = new Size(780, 560);
            Native.CenterOnPrimary(this);
            BackColor = Color.FromArgb(11, 15, 23);
            MinimizeBox = false;

            var tb = new TextBox();
            tb.Multiline = true;
            tb.ReadOnly = true;
            tb.ScrollBars = ScrollBars.Both;
            tb.WordWrap = false;
            tb.Dock = DockStyle.Fill;
            tb.BackColor = Color.FromArgb(15, 21, 31);
            tb.ForeColor = Color.FromArgb(210, 218, 232);
            tb.BorderStyle = BorderStyle.None;
            tb.Font = new Font("Consolas", 9.5f);
            try
            {
                tb.Text = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "（暂无日志）";
            }
            catch (Exception ex) { tb.Text = "读取日志失败: " + ex.Message; }
            tb.SelectionStart = tb.TextLength;
            tb.ScrollToCaret();
            Controls.Add(tb);
        }
    }

    /* ============================ 托盘主体 ============================ */

    class TrayApp : ApplicationContext
    {
        readonly string _dir;
        readonly string _dataDir;
        readonly string _cfgPath;
        readonly string _logPath;
        readonly string _backupPath;
        internal readonly TweakSet Tw;
        internal readonly GpuMask Gpu;
        Cfg _cfg = new Cfg();
        NotifyIcon _ni;
        System.Windows.Forms.Timer _watch;
        System.Windows.Forms.Timer _trim;
        HudForm _hud;
        MainForm _main;
        HotKeyForm _hot;
        Icon _icon;
        static Bitmap _iconBmp;
        readonly List<GameEntry> _games = new List<GameEntry>();
        readonly HashSet<string> _runSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string _curExe = null;
        string _curName = null;
        string _clipBackup;          // 剪贴板文本只在内存里留一份，不落盘
        ToolStripMenuItem _miStatus;
        ToolStripMenuItem _miWatch;
        ToolStripMenuItem _miHud;
        ToolStripMenuItem _miThrough;
        ToolStripMenuItem _miAuto;

        public TrayApp()
        {
            _dir = Path.GetDirectoryName(Application.ExecutablePath);
            _dataDir = Path.Combine(_dir, "data");
            _cfgPath = Path.Combine(_dataDir, "bg-config.json");
            _logPath = Path.Combine(_dataDir, "bg.log");
            _backupPath = Path.Combine(_dataDir, "bg-backup.json");
            try { Directory.CreateDirectory(_dataDir); } catch { }

            Tw = new TweakSet(_dataDir);
            Tw.OnLog = Log;
            Gpu = new GpuMask(_dataDir);
            Gpu.OnLog = Log;

            Diag.Path = Path.Combine(_dataDir, "bg-mem.log");
            Diag.T("start");

            LoadCfg();
            Diag.T("cfg");
            LoadGames();
            Diag.T("games");
            Diag.T("pdh");

            // 有设计图就用图（assets\logo.png），没有就用矢量徽标
            try { Logo.LoadPhotoAuto(AppDomain.CurrentDomain.BaseDirectory); } catch { }

            _icon = MakeIcon();
            Diag.T("icon");
            _ni = new NotifyIcon();
            _ni.Icon = _icon;
            _ni.Text = "DT 游戏助手";
            _ni.Visible = true;
            Diag.T("tray");

            // 上次优化没来得及还原（关机 / 崩溃 / 任务管理器结束），启动时先恢复系统原状
            if (File.Exists(_backupPath))
            {
                Log("检测到上次优化未还原，正在自动恢复");
                Restore(false);
            }

            // 菜单项在第一次右键时才创建（ToolStripMenuItem 很吃内存，常驻不值得）
            var menu = new ContextMenuStrip();
            _miStatus = new ToolStripMenuItem("空闲");
            _miStatus.Enabled = false;
            menu.Opening += delegate { BuildMenu(menu); };

            _ni.ContextMenuStrip = menu;
            _ni.DoubleClick += delegate { ShowMain(); };
            Diag.T("menu");

            _watch = new System.Windows.Forms.Timer();
            _watch.Interval = 3000;
            _watch.Tick += OnWatch;
            _watch.Start();

            // 每 60 秒把自己不用的物理页交还系统，让任务管理器里长期保持在低位
            _trim = new System.Windows.Forms.Timer();
            _trim.Interval = 60000;
            _trim.Tick += delegate { Native.TrimSelf(); };
            _trim.Start();

            Diag.T("timers");

            if (_cfg.hotkey) InitHotkey();
            if (_cfg.hud) ShowHud();
            Diag.T("hud");

            Log("启动：游戏数=" + _games.Count + "，监听=" + _cfg.watch + "，HUD=" + _cfg.hud + "，优化项=" + string.Join(",", _cfg.optimize.ToArray()));
            UpdateStatus();
        }

        /* ---------------- 配置 ---------------- */

        void LoadCfg()
        {
            _cfg = Cfg.Load(_cfgPath);
            if (_cfg.optimize == null) _cfg.optimize = new List<string>();
            if (_cfg.optimize.Count == 0)
            {
                bool fromWeb = false;
                string sj = Path.Combine(_dataDir, "settings.json");
                if (File.Exists(sj))
                {
                    try
                    {
                        var o = Json.Obj(Json.Parse(File.ReadAllText(sj, Encoding.UTF8)));
                        foreach (var s in Json.StrList(o, "defaultOptimize"))
                        {
                            // 只接受本程序真正实现的项，避免出现"勾了但没效果"
                            if (s == "power" || s == "priority" || s == "gamedvr" || s == "dns"
                                || s == "memtrim" || s == "closebg")
                                _cfg.optimize.Add(s);
                        }
                        fromWeb = _cfg.optimize.Count > 0;
                    }
                    catch { }
                }
                if (!fromWeb)
                {
                    _cfg.optimize.Add("power");
                    _cfg.optimize.Add("priority");
                    _cfg.optimize.Add("gamedvr");
                    _cfg.optimize.Add("closebg");   // 默认顺手清掉没用的后台
                }
            }
            if (_cfg.games == null) _cfg.games = new List<string>();
            SaveCfg();
        }

        void SaveCfg()
        {
            try { File.WriteAllText(_cfgPath, _cfg.ToJson(), new UTF8Encoding(false)); }
            catch (Exception ex) { Log("保存配置失败: " + ex.Message); }
        }

        /// 游戏来源：data/games.json > data/games.txt / exe 同目录 games.txt > bg-config.json 的 games
        void LoadGames()
        {
            _games.Clear();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string gj = Path.Combine(_dataDir, "games.json");
            if (File.Exists(gj))
            {
                try
                {
                    var root = Json.Obj(Json.Parse(File.ReadAllText(gj, Encoding.UTF8)));
                    int before = _games.Count;
                    foreach (var o in Json.Arr(root, "games"))
                    {
                        var g = Json.Obj(o);
                        if (g == null) continue;
                        string exe = Json.Str(g, "exe", "");
                        string name = Json.Str(g, "name", "");
                        if (string.IsNullOrEmpty(exe)) continue;
                        string f = Path.GetFileName(exe);
                        if (string.IsNullOrEmpty(f) || !seen.Add(f)) continue;
                        var e = new GameEntry();
                        e.exe = f;
                        e.name = name;
                        e.path = exe;
                        _games.Add(e);
                    }
                    Log("从 games.json 读取 " + (_games.Count - before) + " 个游戏");
                }
                catch (Exception ex) { Log("读取 games.json 失败: " + ex.Message); }
            }

            string gt = Path.Combine(_dataDir, "games.txt");
            if (!File.Exists(gt)) gt = Path.Combine(_dir, "games.txt");
            if (File.Exists(gt))
            {
                foreach (var raw in File.ReadAllLines(gt, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    string f = Path.GetFileName(line);
                    if (!f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) f += ".exe";
                    if (!seen.Add(f)) continue;
                    var e = new GameEntry();
                    e.exe = f;
                    e.name = Path.GetFileNameWithoutExtension(f);
                    _games.Add(e);
                }
            }

            foreach (var raw in _cfg.games)
            {
                string line = (raw ?? "").Trim();
                if (line.Length == 0) continue;
                string f = Path.GetFileName(line);
                if (!f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) f += ".exe";
                if (!seen.Add(f)) continue;
                var e = new GameEntry();
                e.exe = f;
                e.name = Path.GetFileNameWithoutExtension(f);
                _games.Add(e);
            }
        }

        /* ---------------- 监听 ---------------- */

        void OnWatch(object sender, EventArgs e)
        {
            if (!_cfg.watch) return;
            try
            {
                if (_curExe != null)
                {
                    if (IsRunning(_curExe)) return;
                    Log("游戏退出: " + _curName);
                    Restore(false);
                    _curExe = null;
                    _curName = null;
                    UpdateStatus();
                    return;
                }
                if (_games.Count == 0) return;

                var running = _runSet;
                running.Clear();
                Process[] all = Process.GetProcesses();
                foreach (var p in all)
                {
                    try { running.Add(p.ProcessName + ".exe"); }
                    catch { }
                    p.Dispose();
                }
                all = null;

                foreach (var g in _games)
                {
                    if (!running.Contains(g.exe)) continue;
                    _curExe = g.exe;
                    _curName = g.name;
                    Log("检测到游戏: " + g.name + " (" + g.exe + ")");
                    DoOptimize(g);
                    UpdateStatus();
                    Native.TrimSelf();
                    return;
                }
            }
            catch (Exception ex) { Log("监听异常: " + ex.Message); }
        }

        static bool IsRunning(string exe)
        {
            try
            {
                Process[] ps = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
                bool any = ps.Length > 0;
                foreach (var p in ps) p.Dispose();
                return any;
            }
            catch { return false; }
        }

        void ManualOptimize()
        {
            var g = new GameEntry();
            g.exe = _curExe ?? "";
            g.name = _curName ?? "手动";
            DoOptimize(g);
            UpdateStatus();
        }

        void DoOptimize(GameEntry g)
        {
            // 已经优化过时在旧备份上合并，否则第二次优化会把第一次的还原信息覆盖掉
            var b = Backup.Load(_backupPath) ?? new Backup();
            var done = new List<string>();      // 一行摘要（日志用）
            var detail = new List<string>();    // 逐条明细（弹窗用）
            var failed = new List<string>();
            int closedBg = 0;
            long freedBg = 0;
            var closedNames = new List<string>();

            try
            {
                // 电源计划沿用设置页里的选择，优化时总是切过去（还原时再切回）
                string prevPlan = ActivePlan();
                if (string.IsNullOrEmpty(b.prevPlan)) b.prevPlan = prevPlan;   // 只记第一次的原始计划
                string planName = string.IsNullOrEmpty(_cfg.powerPlan) ? "高性能" : PlanName(_cfg.powerPlan);
                if (Run("powercfg", "/setactive " + TargetPlanArg()) == 0)
                {
                    done.Add("电源计划");
                    detail.Add("电源计划：已切到「" + planName + "」");
                }
                else
                {
                    failed.Add("电源计划");
                    detail.Add("电源计划：切换失败");
                }
                if (Has("priority") && !string.IsNullOrEmpty(g.exe))
                {
                    int n = 0, total = 0;
                    try
                    {
                        Process[] ps = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(g.exe));
                        total = ps.Length;
                        foreach (var p in ps)
                        {
                            // 用 AboveNormal 而不是 High：足够拉开调度差距，又不会挤占输入/音频线程
                            try { p.PriorityClass = ProcessPriorityClass.AboveNormal; n++; }
                            catch { }
                            p.Dispose();
                        }
                    }
                    catch { }
                    if (n > 0)
                    {
                        done.Add("提升优先级");
                        detail.Add("游戏优先级：" + n + " 个进程 → AboveNormal");
                    }
                    else
                    {
                        failed.Add(total > 0 ? "优先级(需以管理员运行)" : "优先级(进程未就绪)");
                        detail.Add(total > 0 ? "游戏优先级：被拒绝，请以管理员身份运行助手" : "游戏优先级：进程尚未就绪");
                    }
                }
                else if (Has("priority"))
                {
                    detail.Add("游戏优先级：未检测到游戏进程，跳过");
                }
                if (Has("closebg"))
                {
                    closedBg = CloseBackgroundApps(b, out freedBg, closedNames);
                    if (closedBg > 0)
                    {
                        done.Add("关闭后台 " + closedBg + " 个(约 " + freedBg + "MB)");
                        detail.Add("关闭后台 " + closedBg + " 个（约 " + freedBg + "MB）：" + JoinNames(closedNames, 5) + "（还原时重新打开）");
                    }
                    else detail.Add("关闭后台：没有需要清理的程序");
                }
                if (Has("extreme"))
                {
                    var exClosed = new List<string>();
                    var exSkipped = new List<string>();
                    long exFreed = 0;
                    int exN = CloseExtreme(b, out exFreed, exClosed, exSkipped);
                    if (exN > 0)
                    {
                        done.Add("极致清理 " + exN + " 个");
                        detail.Add("极致进程优化：关闭 " + exN + " 个（约 " + exFreed + "MB）："
                            + JoinNames(exClosed, 5) + "（还原时重新打开）");
                    }
                    else detail.Add("极致进程优化：没有可关闭的程序");
                    if (exSkipped.Count > 0)
                        detail.Add("有未保存内容，没有强杀：" + JoinNames(exSkipped, 4));
                }
                if (Has("memtrim") || _cfg.trimOnGame)
                {
                    int c = TrimWorkingSets();
                    if (c > 0)
                    {
                        done.Add("整理内存(" + c + "进程)");
                        detail.Add("内存释放：整理了 " + c + " 个进程的工作集");
                    }
                    else detail.Add("内存释放：没有可回收的进程");
                }
                if (Has("wallpaper"))
                {
                    int w = CloseWallpaperEngine(b);
                    if (w > 0)
                    {
                        done.Add("关闭动态壁纸");
                        detail.Add("Wallpaper Engine：已关闭（还原时会重新启动）");
                    }
                    else detail.Add("Wallpaper Engine：未在运行");
                }
                if (Has("xboxlive"))
                {
                    if (StopSvcForGame(b, "XblAuthManager"))
                    {
                        done.Add("停止Xbox服务");
                        detail.Add("Xbox Live 身份验证：服务已停止");
                    }
                    else detail.Add("Xbox Live 身份验证：未在运行或停止失败");
                }
                if (Has("wsearch"))
                {
                    if (StopSvcForGame(b, "WSearch"))
                    {
                        done.Add("停止搜索服务");
                        detail.Add("Windows Search：服务已停止");
                    }
                    else detail.Add("Windows Search：未在运行或停止失败");
                }
                if (Has("dns"))
                {
                    if (Run("ipconfig", "/flushdns") == 0)
                    {
                        done.Add("清理DNS");
                        detail.Add("DNS 缓存：已清空");
                    }
                    else
                    {
                        failed.Add("清理DNS");
                        detail.Add("DNS 缓存：清理失败");
                    }
                }
                if (Has("clipboard"))
                {
                    // 只在内存里留一份文本：还原时若剪贴板还是空的就写回去，不覆盖客户新复制的内容
                    _clipBackup = ReadClipboardText();
                    if (ClearClipboard())
                    {
                        done.Add("清理剪贴板");
                        detail.Add("剪贴板：内容已清空" + (_clipBackup != null ? "（还原时会放回）" : ""));
                    }
                    else
                    {
                        failed.Add("清理剪贴板");
                        detail.Add("剪贴板：清空失败（可能被其他程序占用）");
                    }
                }
                if (Has("nvdrs"))
                {
                    var nvChanged = new List<string>();
                    string nvErr;
                    int nvN = ApplyNv(g, b, nvChanged, out nvErr);
                    if (nvN > 0)
                    {
                        done.Add("NVIDIA 驱动 " + nvN + " 项");
                        if (nvChanged.Count > 0)
                        {
                            foreach (string line in nvChanged) detail.Add("NVIDIA：" + line);
                            detail.Add("NVIDIA：" + nvChanged.Count + " 项有变化（共写 " + nvN + " 项），游戏结束按原值写回");
                        }
                        else
                        {
                            detail.Add("NVIDIA 驱动：写入了 " + nvN + " 项，值与原值相同，无需变化");
                        }
                    }
                    else
                    {
                        failed.Add("NVIDIA 驱动");
                        detail.Add("NVIDIA 驱动：" + (nvErr == null ? "没有可写的设置" : nvErr));
                    }
                }
                SaveBackup(b);
                string msg = "已优化: " + (done.Count > 0 ? string.Join("、", done.ToArray()) : "无");
                if (failed.Count > 0) msg += " | 未成功: " + string.Join("、", failed.ToArray());
                Log(msg);

                LastSummary = done.Count > 0
                    ? "已优化 " + done.Count + " 项" + (closedBg > 0 ? "，关闭 " + closedBg + " 个后台（约 " + freedBg + "MB）" : "")
                    : "没有可执行的优化项";

                // 右下角弹窗：逐条列出这次到底改了什么
                string head = "共完成 " + done.Count + " 项" + (failed.Count > 0 ? "，失败 " + failed.Count + " 项" : "") + "\r\n";
                string body = detail.Count > 0 ? head + string.Join("\r\n", detail.ToArray()) : "没有可执行的优化项";
                if (body.Length > 360) body = body.Substring(0, 358) + "…";
                body += "\r\n—— 游戏结束或点「一键还原」会自动恢复电源、服务，并重新打开关掉的程序";
                bool manual = string.IsNullOrEmpty(g.name) || g.name == "手动";
                Balloon(manual ? "一键优化完成" : g.name + " · 优化完成", body, 10000);
            }
            catch (Exception ex) { Log("优化失败: " + ex.Message); }
        }

        static readonly string[] WallpaperExes = { "wallpaper32", "wallpaper64" };

        /// <summary>关闭 Wallpaper Engine，并记住可执行文件路径，还原时重新打开。</summary>
        int CloseWallpaperEngine(Backup b)
        {
            int n = 0;
            foreach (string name in WallpaperExes)
            {
                Process[] ps;
                try { ps = Process.GetProcessesByName(name); }
                catch { continue; }
                foreach (var p in ps)
                {
                    try
                    {
                        string file = null;
                        try { file = p.MainModule.FileName; } catch { }
                        if (!string.IsNullOrEmpty(file) && !b.relaunch.Contains(file)) b.relaunch.Add(file);
                        p.Kill();
                        if (p.WaitForExit(1200)) n++;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            return n;
        }

        /// <summary>停服务并记进备份；服务本来没运行则返回 false，不必还原。</summary>
        bool StopSvcForGame(Backup b, string name)
        {
            if (Run("sc.exe", "stop \"" + name + "\"") != 0) return false;
            if (!b.services.Contains(name)) b.services.Add(name);
            return true;
        }

        static bool ClearClipboard()
        {
            try { Clipboard.Clear(); return true; }
            catch { }
            try { return Run("cmd.exe", "/c echo. | clip") == 0; }
            catch { return false; }
        }

        static string ReadClipboardText()
        {
            try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch { return null; }
        }

        static bool ClipboardHasAny()
        {
            try
            {
                return Clipboard.ContainsText() || Clipboard.ContainsImage()
                    || Clipboard.ContainsFileDropList() || Clipboard.ContainsAudio();
            }
            catch { return true; }   // 判断不了就当有内容，宁可不动
        }

        /* ---- 极致进程优化：只关“有可见窗口”的程序，系统 / 安全 / 驱动 / 游戏相关一律不动 ---- */

        static readonly HashSet<string> ExtremeKeep = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Windows 外壳 / 桌面 / 输入 / 系统界面
            "explorer", "dwm", "winlogon", "csrss", "lsass", "services", "wininit", "smss", "svchost",
            "taskhostw", "sihost", "fontdrvhost", "ctfmon", "runtimebroker", "shellexperiencehost",
            "startmenuexperiencehost", "searchhost", "searchapp", "textinputhost", "applicationframehost",
            "lockapp", "logonui", "useroobebroker", "backgroundtaskhost", "wudfhost", "conhost",
            // 安全
            "msmpeng", "nissrv", "securityhealthservice", "securityhealthsystray", "smartscreen",
            // 声音 / 打印 / 安装
            "audiodg", "spoolsv", "wmiprvse", "trustedinstaller", "tiworker",
            // 游戏平台 / 语音 / 直播 / 超频
            "steam", "steamwebhelper", "epicgameslauncher", "battle.net", "origin", "eadesktop",
            "ubisoftconnect", "upc", "wegame", "riotclientservices", "vgtray",
            "discord", "obs64", "obs32", "streamlabs", "xsplit", "rtss", "afterburner", "capframex",
            "voicemeeter", "voicemeeterpro", "voicemeeter8", "equalizerapo",
            // 加速器
            "uu", "uugamebooster", "xunyou", "leigod", "qiyou"
        };

        // 驱动面板 / 外设 / 杀毒 / 反作弊 / 输入法：按前缀全部放过
        static readonly string[] ExtremeKeepPrefix =
        {
            "nv", "amd", "ati", "rtk", "realtek", "igfx", "intel", "logi", "lghub", "razer", "corsair",
            "icue", "asus", "armoury", "msi", "dragon", "avast", "avg", "avp", "kaspersky", "norton",
            "mcafee", "mcshield", "bitdefender", "bdagent", "ekrn", "egui", "huorong", "360", "qqpcmgr",
            "easyanticheat", "beservice", "battleye", "vgc", "vgk", "vanguard", "nprotect", "gameguard",
            "xigncode", "sogou", "qqpinyin", "baidupinyin", "chsime", "msmpeng", "securityhealth"
        };

        static bool IsKeepProcess(string name)
        {
            if (ExtremeKeep.Contains(name)) return true;
            string lower = name.ToLowerInvariant();
            foreach (string p in ExtremeKeepPrefix)
                if (lower.StartsWith(p)) return true;
            return false;
        }

        /// <summary>
        /// 极致模式：关闭游戏之外所有“有可见窗口”的程序。
        /// 只发关闭消息，遇到保存提示等 2.5 秒仍不退出就放弃，绝不强杀。
        /// </summary>
        int CloseExtreme(Backup b, out long freedMB, List<string> closedNames, List<string> skipped)
        {
            freedMB = 0;
            int n = 0;
            if (closedNames != null) closedNames.Clear();
            if (skipped != null) skipped.Clear();

            int selfId = Process.GetCurrentProcess().Id;
            uint fgPid = 0;
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                if (fg != IntPtr.Zero) Native.GetWindowThreadProcessId(fg, out fgPid);
            }
            catch { }
            string game = string.IsNullOrEmpty(_curExe) ? null : Path.GetFileNameWithoutExtension(_curExe);

            Process[] all;
            try { all = Process.GetProcesses(); }
            catch { return 0; }

            foreach (var p in all)
            {
                try
                {
                    if (p.Id == selfId || p.Id == fgPid) continue;
                    if (p.SessionId == 0) continue;                       // 服务会话不碰
                    string name = p.ProcessName;
                    if (game != null && string.Equals(name, game, StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsKeepProcess(name)) continue;

                    IntPtr win;
                    try { win = p.MainWindowHandle; } catch { continue; }
                    if (win == IntPtr.Zero) continue;                     // 没有可见窗口的后台不动

                    string file = null;
                    try { file = p.MainModule.FileName; } catch { }
                    long ws = 0;
                    try { ws = p.WorkingSet64; } catch { }

                    bool asked = false;
                    try { asked = p.CloseMainWindow(); } catch { }
                    if (!asked) continue;

                    if (!p.WaitForExit(2500))
                    {
                        // 可能弹了“是否保存”对话框：宁可放过，也不强杀
                        if (skipped != null) skipped.Add(name);
                        continue;
                    }

                    if (file != null && b != null && !b.relaunch.Contains(file)) b.relaunch.Add(file);
                    long mb = ws / 1048576L;
                    freedMB += mb;
                    n++;
                    if (closedNames != null) closedNames.Add(name);
                    Log("极致优化关闭 " + name + "（约 " + mb + "MB）");
                }
                catch { }
                finally { p.Dispose(); }
            }
            return n;
        }

        static bool RunningExe(string exe)
        {
            try
            {
                Process[] ps = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
                bool any = ps.Length > 0;
                foreach (var p in ps) p.Dispose();
                return any;
            }
            catch { return false; }
        }

        /// <summary>浏览器按上次会话重开，客户不会以为“标签页全丢了”。</summary>
        static string RestartArgs(string exe)
        {
            switch (Path.GetFileNameWithoutExtension(exe).ToLowerInvariant())
            {
                case "chrome":
                case "msedge":
                case "brave":
                case "opera":
                case "360chrome":
                case "qqbrowser":
                    return "--restore-last-session";
                case "firefox":
                    return "-restore";
                default:
                    return "";
            }
        }

        static string JoinNames(List<string> names, int max)
        {
            if (names == null || names.Count == 0) return "无";
            var arr = new List<string>();
            for (int i = 0; i < names.Count && i < max; i++) arr.Add(names[i]);
            string s = string.Join("、", arr.ToArray());
            if (names.Count > max) s += " 等 " + names.Count + " 个";
            return s;
        }

        bool Has(string key)
        {
            foreach (var k in _cfg.optimize) if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /* ---------------- NVIDIA 驱动设置（NVAPI DRS） ---------------- */

        /// <summary>按配置写驱动设置；没写成功的项不会进备份，所以还原一定是精确的。</summary>
        int ApplyNv(GameEntry g, Backup b, List<string> changes, out string err)
        {
            string app = string.IsNullOrEmpty(g.path) ? "" : g.path;
            return NvDrs.Apply(NvDrs.Plan(_cfg), app, b.nv, changes, out err);
        }

        /// <summary>按备份写回：原来有值的写回原值，原来没有的删掉，不留残留。</summary>
        string RestoreNv(List<string> entries)
        {
            string sum = NvDrs.Restore(entries);
            if (sum != null) Log(sum);
            return sum;
        }

        /// <summary>还原优化项，返回一句客户能看懂的结果摘要。</summary>
        string Restore(bool manual)
        {
            var ok = new List<string>();
            var fail = new List<string>();
            try
            {
                if (!File.Exists(_backupPath))
                {
                    if (manual) Balloon("DT 游戏助手", "没有需要还原的项目");
                    return "没有需要还原的项目";
                }

                var b = Backup.Load(_backupPath);
                if (b != null)
                {
                    if (!string.IsNullOrEmpty(b.prevPlan))
                    {
                        if (Run("powercfg", "/setactive " + b.prevPlan) == 0) ok.Add("电源计划");
                        else fail.Add("电源计划");
                    }

                    int regN = 0;
                    foreach (var kv in b.reg)
                    {
                        string[] parts = kv.Key.Split('|');
                        if (parts.Length < 3) continue;
                        RegistryHive hive;
                        if (!TryHive(parts[0], out hive)) continue;
                        if (kv.Value == "__ABSENT__") RegDelete(parts[1], parts[2], hive);
                        else RegSet(parts[1], parts[2], kv.Value);
                        regN++;
                    }
                    if (regN > 0) ok.Add("注册表 " + regN + " 处");

                    string nvSum = RestoreNv(b.nv);
                    if (nvSum != null) ok.Add(nvSum);

                    // 服务：搜索、Xbox 这些停掉后要马上拉起来，客户不用重启电脑
                    foreach (string svc in b.services)
                    {
                        int code = Run("sc.exe", "start \"" + svc + "\"");
                        if (code == 0 || code == 1056)
                        {
                            ok.Add("服务 " + svc);
                            Log("重新启动服务: " + svc);
                        }
                        else
                        {
                            fail.Add("服务 " + svc);
                            Log("服务启动失败: " + svc + " code=" + code);
                        }
                    }

                    // 被关掉的浏览器 / 微信 / 网盘等，重新打开，避免客户以为程序坏了
                    foreach (string exe in b.relaunch)
                    {
                        if (!File.Exists(exe)) continue;
                        if (RunningExe(exe)) continue;   // 客户自己已经开过了
                        try
                        {
                            Process.Start(new ProcessStartInfo(exe)
                            {
                                UseShellExecute = true,
                                WorkingDirectory = Path.GetDirectoryName(exe),
                                Arguments = RestartArgs(exe)
                            });
                            string nm = Path.GetFileNameWithoutExtension(exe);
                            ok.Add("重新打开 " + nm);
                            Log("重新启动程序: " + exe);
                        }
                        catch
                        {
                            fail.Add("重新打开 " + Path.GetFileNameWithoutExtension(exe));
                        }
                    }
                }

                // 剪贴板：只有客户之后没复制新东西，才把原来的文本放回去
                if (!string.IsNullOrEmpty(_clipBackup))
                {
                    if (!ClipboardHasAny())
                    {
                        try { Clipboard.SetText(_clipBackup); ok.Add("剪贴板内容"); }
                        catch { }
                    }
                    _clipBackup = null;
                }

                try { File.Delete(_backupPath); } catch { }

                string summary;
                if (ok.Count == 0 && fail.Count == 0) summary = "没有需要还原的项目";
                else if (ok.Count == 0) summary = "未能还原：" + string.Join("、", fail.ToArray());
                else summary = "已还原：" + string.Join("、", ok.ToArray());
                if (ok.Count > 0 && fail.Count > 0)
                    summary += "；未能还原：" + string.Join("、", fail.ToArray());

                LastSummary = summary;
                Log((manual ? "手动还原完成：" : "已自动还原：") + summary);
                if (manual) Balloon("一键还原完成", summary, 8000);
                return summary;
            }
            catch (Exception ex)
            {
                Log("还原失败: " + ex.Message);
                return "还原失败：" + ex.Message;
            }
        }

        /* ---------------- 关闭无用后台 ---------------- */

        /// <summary>
        /// 只动“明确没用”的常驻程序（浏览器 / 网盘 / 聊天 / 播放器 / 下载器），
        /// 不碰系统进程、不碰游戏本身、不碰本程序。先发关闭消息，超时才强杀。
        /// </summary>
        static readonly HashSet<string> BloatNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // 浏览器
            "chrome", "msedge", "firefox", "opera", "brave", "360se", "360chrome",
            "qqbrowser", "sogouexplorer", "ucbrowser", "liebao",
            // 聊天 / 会议
            "qq", "wechat", "wechatappex", "tim", "dingtalk", "wxwork", "feishu", "lark",
            "teams", "ms-teams", "skype", "telegram", "whatsapp",
            // 网盘 / 同步
            "onedrive", "dropbox", "googledrivefs", "baidunetdisk", "baiduyunguanjia",
            "nutstore", "aliyundrive", "quarkclouddrive",
            // 影音
            "spotify", "cloudmusic", "qqmusic", "kugou", "iqiyi", "qqlive",
            "youkudesktop", "bilibili",
            // 下载 / 更新器
            "thunder", "thunderplatform", "xldl", "adobeipcbroker", "ccxprocess",
            "creativecloud", "wpscloudsvr", "baiduhi"
        };

        // 没有主窗口、但客户平时确实在用的托盘程序，也记下来还原时重开
        static readonly HashSet<string> ReopenTrayApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "onedrive", "baidunetdisk", "aliyundrive", "dropbox", "nutstore", "quarkclouddrive" };

        int CloseBackgroundApps(Backup b, out long freedMB, List<string> closedNames)
        {
            freedMB = 0;
            int closed = 0;
            if (closedNames != null) closedNames.Clear();

            var protect = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "explorer", "dwm", "winlogon", "csrss", "lsass", "services", "wininit",
                "smss", "svchost", "taskhostw", "sihost", "fontdrvhost", "ctfmon",
                "runtimebroker", "shellexperiencehost", "startmenuexperiencehost",
                Process.GetCurrentProcess().ProcessName
            };
            if (!string.IsNullOrEmpty(_curExe))
                protect.Add(Path.GetFileNameWithoutExtension(_curExe));

            // 正在前台使用的那个程序不动，避免关掉用户此刻正在操作的窗口
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                if (fg != IntPtr.Zero)
                {
                    uint fgPid;
                    Native.GetWindowThreadProcessId(fg, out fgPid);
                    using (var p = Process.GetProcessById((int)fgPid)) protect.Add(p.ProcessName);
                }
            }
            catch { }

            Process[] all;
            try { all = Process.GetProcesses(); }
            catch { return 0; }

            foreach (var p in all)
            {
                try
                {
                    string name = p.ProcessName;
                    if (!BloatNames.Contains(name) || protect.Contains(name)) continue;

                    long ws = 0;
                    try { ws = p.WorkingSet64; } catch { }

                    // 记下可执行文件路径，还原时好把客户平时用的程序重新打开
                    string file = null;
                    bool reopen = false;
                    try
                    {
                        file = p.MainModule.FileName;
                        reopen = p.MainWindowHandle != IntPtr.Zero || ReopenTrayApps.Contains(name);
                    }
                    catch { }

                    bool asked = false;
                    try { asked = p.CloseMainWindow(); } catch { }

                    if (asked)
                    {
                        try
                        {
                            if (!p.WaitForExit(1500))
                            {
                                p.Kill();
                                p.WaitForExit(800);
                            }
                        }
                        catch { }
                    }
                    else
                    {
                        try { p.Kill(); p.WaitForExit(800); } catch { }
                    }

                    bool gone = false;
                    try { gone = p.HasExited; } catch { }
                    if (gone)
                    {
                        closed++;
                        long mb = ws / 1048576L;
                        freedMB += mb;
                        if (closedNames != null) closedNames.Add(name);
                        if (reopen && file != null && b != null && !b.relaunch.Contains(file))
                            b.relaunch.Add(file);
                        Log("关闭 " + name + "（约 " + mb + "MB）");
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }

            if (closed > 0) Log("关闭后台 " + closed + " 个，约 " + freedMB + "MB");
            return closed;
        }

        int TrimWorkingSets()
        {
            int c = 0;
            var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Idle", "System", "Registry", "Memory Compression", "csrss", "wininit", "services", "lsass", "smss", "winlogon", "dwm", "DTGameHelper" };
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        if (!skip.Contains(p.ProcessName) && p.WorkingSet64 > 40L * 1024 * 1024)
                        {
                            IntPtr h = Native.OpenProcess(0x0100 | 0x0400, false, p.Id);
                            if (h != IntPtr.Zero)
                            {
                                if (Native.EmptyWorkingSet(h)) c++;
                                Native.CloseHandle(h);
                            }
                        }
                    }
                    catch { }
                    p.Dispose();
                }
            }
            catch { }
            return c;
        }

        /* ---------------- 注册表 / 电源 ---------------- */

        static string ActivePlan()
        {
            try
            {
                var psi = new ProcessStartInfo("powercfg", "/getactivescheme");
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.CreateNoWindow = true;
                using (var p = Process.Start(psi))
                {
                    string outp = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(4000);
                    var m = System.Text.RegularExpressions.Regex.Match(outp, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
                    if (m.Success) return m.Value;
                }
            }
            catch { }
            return "";
        }

        /* ---------------- 电源计划 ---------------- */

        /// <summary>列出系统里所有电源计划（powercfg /list）。</summary>
        internal List<PowerPlan> ListPowerPlans()
        {
            var list = new List<PowerPlan>();
            try
            {
                var psi = new ProcessStartInfo("powercfg", "/list");
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.StandardOutputEncoding = Encoding.Default;   // 中文系统是 GBK
                psi.CreateNoWindow = true;
                using (var p = Process.Start(psi))
                {
                    string outp = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(4000);
                    var mc = System.Text.RegularExpressions.Regex.Matches(outp,
                        "([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})[^\\r\\n]*");
                    foreach (System.Text.RegularExpressions.Match m in mc)
                    {
                        var pl = new PowerPlan();
                        pl.guid = m.Groups[1].Value;
                        string rest = m.Value.Substring(m.Groups[1].Length);
                        int l = rest.IndexOf('('), r = rest.LastIndexOf(')');
                        if (l >= 0 && r > l) pl.name = rest.Substring(l + 1, r - l - 1).Trim();
                        pl.active = rest.IndexOf('*') >= 0;
                        if (pl.name.EndsWith("*")) pl.name = pl.name.TrimEnd('*').Trim();
                        if (pl.name.Length == 0) pl.name = "电源计划 " + pl.guid.Substring(0, 8);
                        list.Add(pl);
                    }
                }
            }
            catch (Exception ex) { Log("读取电源计划失败: " + ex.Message); }
            return list;
        }

        internal string PlanName(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return "高性能";
            foreach (var pl in ListPowerPlans())
                if (string.Equals(pl.guid, guid, StringComparison.OrdinalIgnoreCase)) return pl.name;
            return "自定义计划";
        }

        /// <summary>立即切换电源计划并记住选择，返回 null 表示成功。</summary>
        internal string SetPowerPlan(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return "无效的电源计划";
            if (Run("powercfg", "/setactive " + guid) != 0) return "切换失败（自定义计划可能需要管理员）";
            _cfg.powerPlan = guid;
            SaveCfg();
            Log("电源计划已切换为「" + PlanName(guid) + "」");
            UpdateStatus();
            return null;
        }

        /// <summary>优化时目标计划：优先用用户选的，否则高性能。</summary>
        internal string TargetPlanArg()
        {
            return string.IsNullOrEmpty(_cfg.powerPlan) ? "SCHEME_MIN" : _cfg.powerPlan;
        }

        static bool TryHive(string s, out RegistryHive hive)
        {
            hive = RegistryHive.CurrentUser;
            if (s == "HKCU") return true;
            if (s == "HKLM") { hive = RegistryHive.LocalMachine; return true; }
            return false;
        }

        static RegistryKey OpenHive(RegistryHive hive)
        {
            return RegistryKey.OpenBaseKey(hive, RegistryView.Default);
        }

        void RegBackup(Backup b, string sub, string name)
        {
            b.reg["HKCU|" + sub + "|" + name] = RegGet(sub, name, RegistryHive.CurrentUser);
        }

        static string RegGet(string sub, string name, RegistryHive hive)
        {
            try
            {
                using (var root = OpenHive(hive))
                using (var k = root.OpenSubKey(sub))
                {
                    if (k == null) return "__ABSENT__";
                    object v = k.GetValue(name);
                    return v == null ? "__ABSENT__" : Convert.ToString(v);
                }
            }
            catch { return "__ABSENT__"; }
        }

        static void RegSet(string sub, string name, object value)
        {
            try
            {
                using (var root = OpenHive(RegistryHive.CurrentUser))
                using (var k = root.CreateSubKey(sub))
                {
                    if (k == null) return;
                    int iv;
                    if (value is int) k.SetValue(name, value, RegistryValueKind.DWord);
                    else if (value != null && int.TryParse(Convert.ToString(value), out iv)) k.SetValue(name, iv, RegistryValueKind.DWord);
                    else k.SetValue(name, Convert.ToString(value), RegistryValueKind.String);
                }
            }
            catch { }
        }

        static void RegDelete(string sub, string name, RegistryHive hive)
        {
            try
            {
                using (var root = OpenHive(hive))
                using (var k = root.OpenSubKey(sub, true))
                {
                    if (k != null) k.DeleteValue(name, false);
                }
            }
            catch { }
        }

        void SaveBackup(Backup b)
        {
            try { File.WriteAllText(_backupPath, b.ToJson(), new UTF8Encoding(false)); }
            catch (Exception ex) { Log("写备份失败: " + ex.Message); }
        }

        /* ---------------- 菜单 ---------------- */

        void BuildMenu(ContextMenuStrip menu)
        {
            if (menu.Items.Count > 0) return;
            try
            {
                menu.Items.Add(_miStatus);
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(new ToolStripMenuItem("打开主界面", null, delegate { ShowMain(); }));
                menu.Items.Add(new ToolStripSeparator());

                _miWatch = new ToolStripMenuItem("游戏监听（自动优化）", null, delegate { ToggleWatch(); });
                _miWatch.Checked = _cfg.watch;
                menu.Items.Add(_miWatch);

                _miHud = new ToolStripMenuItem("桌面 HUD（CPU/GPU/内存）", null, delegate { ToggleHud(); });
                _miHud.Checked = _cfg.hud;
                menu.Items.Add(_miHud);

                _miThrough = new ToolStripMenuItem("HUD 鼠标穿透", null, delegate { ToggleThrough(); });
                menu.Items.Add(_miThrough);

                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(new ToolStripMenuItem("一键优化当前游戏", null, delegate { ManualOptimize(); }));
                menu.Items.Add(new ToolStripMenuItem("一键还原", null, delegate { Restore(true); }));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(new ToolStripMenuItem("打开程序目录", null, delegate { OpenDir(); }));
                menu.Items.Add(new ToolStripMenuItem("查看日志", null, delegate { OpenLog(); }));
                menu.Items.Add(new ToolStripMenuItem("编辑配置", null, delegate { OpenCfg(); }));
                menu.Items.Add(new ToolStripMenuItem("重新加载配置与游戏列表", null, delegate { ReloadAll(); }));
                menu.Items.Add(new ToolStripSeparator());
                _miAuto = new ToolStripMenuItem("开机自动启动", null, delegate { ToggleAutoStart(); });
                _miAuto.Checked = IsAutoStart();
                menu.Items.Add(_miAuto);
                menu.Items.Add(new ToolStripMenuItem("退出", null, delegate { ExitApp(); }));
            }
            catch { }
        }

        void SyncChecks()
        {
            if (_miWatch != null) _miWatch.Checked = _cfg.watch;
            if (_miHud != null) _miHud.Checked = _cfg.hud;
            if (_miThrough != null) _miThrough.Checked = _hud != null && !_hud.IsDisposed && _hud.ClickThrough;
            if (_miAuto != null) _miAuto.Checked = IsAutoStart();
        }

        /// <summary>HUD 一旦开启鼠标穿透，窗体就点不到了，必须留一个托盘出口</summary>
        void ToggleThrough()
        {
            if (_hud == null || _hud.IsDisposed)
            {
                _cfg.hud = true;
                ShowHud();
            }
            if (_hud == null) return;
            bool on = !(_hud.ClickThrough);
            _hud.SetClickThrough(on);
            SaveCfg();
            SyncChecks();
            Balloon("HUD 鼠标穿透", on ? "已锁定：鼠标点击会穿透到游戏" : "已解除：可以拖动和右键了");
        }

        void ToggleWatch()
        {
            _cfg.watch = !_cfg.watch;
            if (_miWatch != null) _miWatch.Checked = _cfg.watch;
            SaveCfg();
            Log("监听=" + _cfg.watch);
            UpdateStatus();
        }

        void ToggleHud()
        {
            _cfg.hud = !_cfg.hud;
            if (_miHud != null) _miHud.Checked = _cfg.hud;
            SaveCfg();
            if (_cfg.hud) ShowHud(); else HideHud();
            SyncChecks();
        }

        void ShowHud()
        {
            if (_hud == null || _hud.IsDisposed)
            {
                Pdh.Init();
                _hud = new HudForm(_cfg);
                _hud.Moved += delegate { SaveCfg(); };
                _hud.HideRequested += delegate
                {
                    _cfg.hud = false;
                    SaveCfg();
                    SyncChecks();
                    UpdateStatus();
                };
            }
            _hud.Show();
            _hud.BringToFront();
            SyncChecks();
        }

        void HideHud()
        {
            if (_hud != null && !_hud.IsDisposed) _hud.Hide();
        }

        string BuildStatus()
        {
            if (!_cfg.watch) return "监听已关闭";
            if (_curExe != null) return "游戏中: " + _curName + "（已优化）";
            return "空闲 · 监听 " + _games.Count + " 个游戏";
        }

        void UpdateStatus()
        {
            string s = BuildStatus();
            if (_miStatus != null) _miStatus.Text = s;
            _ni.Text = "DT 游戏助手 - " + s;
            if (_main != null && !_main.IsDisposed) _main.SyncStatus();
        }

        /* ---------------- 主界面入口 ---------------- */

        internal void ShowMain()
        {
            if (_main == null || _main.IsDisposed)
            {
                _main = new MainForm(this);
                _main.FormClosed += delegate
                {
                    _main = null;
                    // 释放窗口与字体，把私有内存还给系统
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                };
            }
            _main.Show();
            if (_main.WindowState == FormWindowState.Minimized) _main.WindowState = FormWindowState.Normal;
            _main.Activate();
        }

        internal Cfg Cfg { get { return _cfg; } }
        internal bool InGame { get { return _curExe != null; } }
        internal string StatusLine { get { return BuildStatus(); } }
        internal bool AutoStartOn { get { return IsAutoStart(); } }
        internal List<GameEntry> Games { get { return _games; } }
        internal void SaveCfgNow() { SaveCfg(); SyncChecks(); UpdateStatus(); }
        internal string LastSummary = "已按当前配置执行一次优化";
        internal void DoManualOptimize() { ManualOptimize(); }
        internal string DoRestore() { return Restore(true); }
        internal void ToggleHudFromGui() { ToggleHud(); }
        internal void ToggleAutoStartFromGui() { ToggleAutoStart(); SyncChecks(); }
        internal void OpenLogFile() { OpenLog(); }
        internal void OpenDirPath() { OpenDir(); }

        /// <summary>主界面点「完全退出」时走完整退出流程（会先还原优化项）。</summary>
        internal void ExitFromGui() { ExitApp(); }

        /// <summary>设置页循环切换关闭按钮行为：每次询问 → 最小化 → 退出。</summary>
        internal void CycleCloseAction()
        {
            if (string.IsNullOrEmpty(_cfg.closeAction)) _cfg.closeAction = "min";
            else if (_cfg.closeAction == "min") _cfg.closeAction = "exit";
            else _cfg.closeAction = "";
            SaveCfg();
            SyncChecks();
        }

        internal void ToggleHotkeyFromGui()
        {
            _cfg.hotkey = !_cfg.hotkey;
            if (_cfg.hotkey) InitHotkey(); else ReleaseHotkey();
            SaveCfg();
        }

        /// <summary>拖动滑块时实时应用，松手再落盘，避免拖动过程频繁写配置。</summary>
        internal void SetHudOpacity(double v)
        {
            _cfg.hudOpacity = Math.Max(0.30, Math.Min(1.0, v));
            if (_hud != null && !_hud.IsDisposed) _hud.ApplyAlpha();
        }

        internal void ResetHudPosition()
        {
            _cfg.hudX = 40;
            _cfg.hudY = 140;
            if (_hud != null && !_hud.IsDisposed) { _hud.Left = 40; _hud.Top = 140; }
            SaveCfg();
        }

        internal void OpenLogWindow()
        {
            try
            {
                var f = new LogForm(_logPath);
                f.Show();
            }
            catch (Exception ex) { Log("打开日志窗口失败: " + ex.Message); }
        }

        internal void OpenRiskWindow()
        {
            try
            {
                var f = new RiskForm();
                f.Show();
                f.Activate();
            }
            catch (Exception ex) { Log("打开风险说明失败: " + ex.Message); }
        }

        /* ---------------- 游戏库 ---------------- */

        /// <summary>返回 null 表示成功，否则是错误说明</summary>
        internal string AddGamePath(string fullPath)
        {
            try
            {
                if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath)) return "文件不存在";
                string f = Path.GetFileName(fullPath);
                if (string.IsNullOrEmpty(f)) return "文件名无效";
                foreach (var g in _games)
                    if (string.Equals(g.exe, f, StringComparison.OrdinalIgnoreCase)) return "该程序已在列表里";
                var e = new GameEntry();
                e.exe = f;
                e.path = fullPath;
                e.name = Path.GetFileNameWithoutExtension(fullPath);
                _games.Add(e);
                SaveGames();
                UpdateStatus();
                Log("添加游戏: " + e.name + " (" + f + ")");
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        internal void RemoveGame(GameEntry g)
        {
            if (g == null) return;
            _games.Remove(g);
            if (_curExe != null && string.Equals(_curExe, g.exe, StringComparison.OrdinalIgnoreCase))
            {
                _curExe = null;
                _curName = null;
            }
            SaveGames();
            UpdateStatus();
            Log("移除游戏: " + g.name);
        }

        internal bool LaunchGame(GameEntry g)
        {
            try
            {
                if (g == null || string.IsNullOrEmpty(g.path) || !File.Exists(g.path)) return false;
                var psi = new ProcessStartInfo(g.path);
                psi.WorkingDirectory = Path.GetDirectoryName(g.path);
                psi.UseShellExecute = true;
                Process.Start(psi);
                Log("启动游戏: " + g.name);
                return true;
            }
            catch (Exception ex) { Log("启动游戏失败: " + ex.Message); return false; }
        }

        void SaveGames()
        {
            try
            {
                string p = Path.Combine(_dataDir, "games.json");
                var sb = new StringBuilder();
                sb.Append("{\r\n  \"games\": [");
                for (int i = 0; i < _games.Count; i++)
                {
                    var g = _games[i];
                    sb.Append(i == 0 ? "\r\n" : ",\r\n");
                    sb.Append("    { \"name\": \"").Append(Json.Esc(g.name == null ? "" : g.name))
                      .Append("\", \"exe\": \"").Append(Json.Esc(g.path == null ? g.exe : g.path))
                      .Append("\" }");
                }
                sb.Append(_games.Count > 0 ? "\r\n  ]\r\n}\r\n" : "]\r\n}\r\n");
                File.WriteAllText(p, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log("保存游戏列表失败: " + ex.Message); }
        }

        /* ---------------- 全局热键 ---------------- */

        void InitHotkey()
        {
            if (_hot != null) return;
            try
            {
                _hot = new HotKeyForm();
                _hot.Pressed += delegate { ShowMain(); };
                if (_hot.Register()) Log("全局热键 Ctrl+Alt+G 已启用");
                else { Log("全局热键注册失败（可能被其他程序占用）"); _hot = null; }
            }
            catch (Exception ex) { _hot = null; Log("热键初始化失败: " + ex.Message); }
        }

        void ReleaseHotkey()
        {
            try
            {
                if (_hot != null) { _hot.Unregister(); _hot = null; }
            }
            catch { }
        }

        void OpenDir()
        {
            try { Process.Start("explorer.exe", "\"" + _dir + "\""); }
            catch { }
        }

        void OpenLog()
        {
            try
            {
                if (!File.Exists(_logPath)) File.WriteAllText(_logPath, "", Encoding.UTF8);
                Process.Start("notepad.exe", _logPath);
            }
            catch { }
        }

        void OpenCfg()
        {
            try
            {
                if (!File.Exists(_cfgPath)) SaveCfg();
                Process.Start("notepad.exe", _cfgPath);
            }
            catch { }
        }

        void ReloadAll()
        {
            LoadCfg();
            LoadGames();
            SyncChecks();
            Log("重新加载：游戏数=" + _games.Count + "，优化项=" + string.Join(",", _cfg.optimize.ToArray()));
            UpdateStatus();
        }

        void ToggleAutoStart()
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (k == null) return;
                    if (IsAutoStart())
                    {
                        k.DeleteValue("DTGameHelper", false);
                        k.DeleteValue("GPXBG", false);   // 兼容旧版本留下的键
                        if (_miAuto != null) _miAuto.Checked = false;
                        Log("已关闭开机自启");
                    }
                    else
                    {
                        k.SetValue("DTGameHelper", "\"" + Application.ExecutablePath + "\" --tray");
                        if (_miAuto != null) _miAuto.Checked = true;
                        Log("已开启开机自启");
                    }
                }
            }
            catch (Exception ex) { Log("自启设置失败: " + ex.Message); }
        }

        static bool IsAutoStart()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (k == null) return false;
                    return k.GetValue("DTGameHelper") != null || k.GetValue("GPXBG") != null;
                }
            }
            catch { return false; }
        }

        void ExitApp()
        {
            try { if (File.Exists(_backupPath)) Restore(false); } catch { }
            try { ReleaseHotkey(); } catch { }
            try { _watch.Stop(); } catch { }
            try { _trim.Stop(); } catch { }
            try { if (_hud != null) { _hud.Dispose(); _hud = null; } } catch { }
            try { if (_main != null) { _main.Dispose(); _main = null; } } catch { }
            if (_ni != null) { _ni.Visible = false; _ni.Dispose(); }
            Log("退出");
            ExitThread();
        }

        /* ---------------- 工具 ---------------- */

        static int Run(string exe, string args)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (var p = Process.Start(psi))
                {
                    if (!p.WaitForExit(8000)) { try { p.Kill(); } catch { } return -1; }
                    return p.ExitCode;
                }
            }
            catch { return -1; }
        }

        void Balloon(string title, string text)
        {
            Balloon(title, text, 2200);
        }

        void Balloon(string title, string text, int ms)
        {
            try { _ni.ShowBalloonTip(ms, title, text, ToolTipIcon.Info); }
            catch { }
        }

        void Log(string msg)
        {
            try
            {
                File.AppendAllText(_logPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine, Encoding.UTF8);
                var fi = new FileInfo(_logPath);
                if (fi.Exists && fi.Length > 512 * 1024)
                {
                    string oldTxt = File.ReadAllText(_logPath, Encoding.UTF8);
                    File.WriteAllText(_logPath, oldTxt.Substring(oldTxt.Length / 2), Encoding.UTF8);
                }
            }
            catch { }
        }

        static Icon MakeIcon()
        {
            // 优先用嵌入的多尺寸 app.ico，托盘在 100%/125%/150% 缩放下都能取到合适的一档
            try
            {
                using (var st = typeof(TrayApp).Assembly.GetManifestResourceStream("app.ico"))
                {
                    if (st != null)
                    {
                        using (var ico = new Icon(st))
                            return new Icon(ico, SystemInformation.SmallIconSize);
                    }
                }
            }
            catch { }

            // 兜底：直接画一个（资源缺失时也不会没图标）
            var bmp = new Bitmap(32, 32);
            _iconBmp = bmp;
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                Logo.DrawMark(g, new RectangleF(0, 0, 32, 32));
            }
            return Icon.FromHandle(bmp.GetHicon());
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool created = false;
            using (var mutex = new Mutex(true, "DTGameHelper_SingleInstance_v1", out created))
            {
                if (!created)
                {
                    MessageBox.Show("DT 游戏助手已经在运行（见任务栏右下角托盘图标，双击即可打开主界面）。", "DT 游戏助手",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                // 兜底：托盘程序最怕静默崩掉，异常至少留个记录
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Fatal(e.Exception); };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Fatal(e.ExceptionObject as Exception); };

                // 本程序只需要输入英文进程名，禁用 IME 可避免输入法 DLL 注入
                // （实测搜狗注入 SogouPY.ime + SogouTSF.ime 会多吃 30MB 私有内存）
                try { Native.ImmDisableIME(-1); } catch { }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                var app = new TrayApp();

                // 开机自启带 --tray，只在托盘待命；手动双击则先走一遍加载动画再弹主界面
                bool trayOnly = false;
                bool noSplash = false;
                if (args != null)
                    foreach (string a in args)
                    {
                        if (string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase)) trayOnly = true;
                        if (string.Equals(a, "--nosplash", StringComparison.OrdinalIgnoreCase)) noSplash = true;
                    }

                if (!trayOnly && !noSplash)
                {
                    var splash = new SplashForm();
                    splash.Done += delegate { app.ShowMain(); };
                    splash.Show();
                }
                else if (!trayOnly) app.ShowMain();

                Application.Run(app);
            }
        }

        static void Fatal(Exception ex)
        {
            if (ex == null) return;
            try
            {
                string log = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "data", "crash.log");
                Directory.CreateDirectory(Path.GetDirectoryName(log));
                File.AppendAllText(log, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine + ex + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
    }
}

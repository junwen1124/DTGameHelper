// 优化项引擎：每个优化项都是「可检测 / 可应用 / 可恢复」的，全部基于注册表或系统命令，
// 不做注入、不联网。首次改动前把原值写进 data\bg-tweak-backup.txt，恢复时按原值写回。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace GpxBg
{
    class TweakPair
    {
        public string hive;      // HKCU / HKLM
        public string sub;
        public string name;
        public object value;     // int → DWORD，string → SZ
        public bool isString;
    }

    class Tweak
    {
        public string Key;
        public string Group;
        public string Name;
        public string Desc;
        public int Level;        // 1 轻度 / 2 深度 / 3 极限
        public bool Restart;     // 需要重启才完全生效
        public bool Admin;       // 需要管理员权限
        public string Cmd;       // 非注册表类的应用命令
        public string CmdUndo;   // 对应的恢复命令
        public string Svc;       // 服务类项目：逗号分隔的服务名，应用后停掉、恢复后拉起
        public readonly List<TweakPair> Pairs = new List<TweakPair>();

        /// <summary>休眠这类项目没有注册表可查，用命令结果判断。</summary>
        public Func<bool> Probe;
    }

    class TweakSet
    {
        public Action<string> OnLog;

        public static readonly string[] GroupKeys = { "system", "service", "gpu", "net", "privacy", "game" };
        public static readonly string[] GroupNames = { "系统优化", "服务优化", "显卡/GPU", "网络 / TCP", "隐私保护", "游戏调度" };
        public static readonly string[] LevelNames = { "轻度优化", "深度优化", "极限优化" };
        public static readonly string[] LevelDescs = {
            "只做零风险的常规优化，随时可恢复",
            "再关掉后台服务与索引，性能更彻底",
            "含需重启项，追求极限帧数与延迟"
        };

        public readonly List<Tweak> All = new List<Tweak>();
        readonly string _bkPath;
        readonly Dictionary<string, string> _backup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public TweakSet(string dataDir)
        {
            _bkPath = Path.Combine(dataDir, "bg-tweak-backup.txt");
            LoadBackup();
            Build();
        }

        /* ---------------- 对外查询 ---------------- */

        public bool Applied(Tweak t)
        {
            if (t.Probe != null) return t.Probe();
            if (t.Pairs.Count == 0) return false;
            foreach (var p in t.Pairs)
                if (!PairMatch(p)) return false;
            return true;
        }

        public int CountLevel(int level)
        {
            int n = 0;
            foreach (var t in All) if (t.Level <= level) n++;
            return n;
        }

        public int CountLevelApplied(int level)
        {
            int n = 0;
            foreach (var t in All) if (t.Level <= level && Applied(t)) n++;
            return n;
        }

        public int CountGroup(string group, out int applied)
        {
            applied = 0;
            int n = 0;
            foreach (var t in All)
            {
                if (!string.Equals(t.Group, group, StringComparison.OrdinalIgnoreCase)) continue;
                n++;
                if (Applied(t)) applied++;
            }
            return n;
        }

        public int TotalApplied()
        {
            int a = 0;
            foreach (var t in All) if (Applied(t)) a++;
            return a;
        }

        public List<Tweak> InGroup(string group)
        {
            var list = new List<Tweak>();
            foreach (var t in All)
                if (string.Equals(t.Group, group, StringComparison.OrdinalIgnoreCase)) list.Add(t);
            return list;
        }

        /* ---------------- 应用 / 恢复 ---------------- */

        public string Apply(Tweak t)
        {
            var written = new List<TweakPair>();
            try
            {
                foreach (var p in t.Pairs)
                {
                    BackupOnce(t.Key, p);
                    string err = RegWrite(p);
                    if (err != null)
                    {
                        // 一项里有多个值时不留半截：把本项刚写过的恢复原样
                        foreach (var q in written) RestorePair(t.Key, q);
                        return err;
                    }
                    written.Add(p);
                }

                // 注册表要禁用的服务，改完启动类型后顺手停掉，免得等重启
                StopSvcs(t.Svc, false);

                if (!string.IsNullOrEmpty(t.Cmd) && !Run(t.Cmd))
                {
                    // 命令失败就把本项注册表恢复原样，并把刚停掉的服务拉回来
                    foreach (var q in written) RestorePair(t.Key, q);
                    StopSvcs(t.Svc, true);
                    return "命令执行失败（可能需管理员）";
                }

                if (OnLog != null) OnLog("优化项已应用：" + t.Name);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>服务类优化项：改完启动类型后顺手把正在跑的服务停掉（失败也不影响，重启后生效）。</summary>
        void StopSvcs(string list, bool start)
        {
            if (string.IsNullOrEmpty(list)) return;
            foreach (string raw in list.Split(','))
            {
                string name = raw.Trim();
                if (name.Length == 0) continue;
                int code = RunSc(start ? "start" : "stop", name);
                // 1056 = 服务已在运行，1062 = 服务未启动，这两种都不用提示
                if (code != 0 && code != 1056 && code != 1062 && OnLog != null)
                    OnLog((start ? "服务未能启动：" : "服务未能停止：") + name + "（重启后按启动类型生效）");
            }
        }

        void RestorePair(string key, TweakPair p)
        {
            string orig;
            if (!_backup.TryGetValue(BkKey(key, p), out orig)) { RegDelete(p); return; }
            if (orig == "__ABSENT__") { RegDelete(p); return; }
            var q = new TweakPair();
            q.hive = p.hive; q.sub = p.sub; q.name = p.name;
            q.value = orig; q.isString = !IsInt(orig);
            RegWrite(q);
        }

        public string Revert(Tweak t)
        {
            try
            {
                // 先把启动类型恢复成原值，再拉服务，否则禁用状态的服务起不来
                foreach (var p in t.Pairs) RestorePair(t.Key, p);
                StopSvcs(t.Svc, true);

                if (!string.IsNullOrEmpty(t.CmdUndo) && !Run(t.CmdUndo))
                    return "命令执行失败（可能需管理员）";

                if (OnLog != null) OnLog("优化项已恢复：" + t.Name);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>批量应用某一档位，返回成功数量；失败项写进 failed。</summary>
        public int ApplyLevel(int level, List<string> failed)
        {
            int ok = 0;
            foreach (var t in All)
            {
                if (t.Level > level) continue;
                if (Applied(t)) continue;
                string err = Apply(t);
                if (err == null) ok++;
                else if (failed != null) failed.Add(t.Name);
            }
            return ok;
        }

        public int RevertLevel(int level, List<string> failed)
        {
            int ok = 0;
            foreach (var t in All)
            {
                if (t.Level > level) continue;
                if (!Applied(t)) continue;
                string err = Revert(t);
                if (err == null) ok++;
                else if (failed != null) failed.Add(t.Name);
            }
            return ok;
        }

        public int ApplyKeys(List<Tweak> items, List<string> failed)
        {
            int ok = 0;
            foreach (var t in items)
            {
                string err = Apply(t);
                if (err == null) ok++;
                else if (failed != null) failed.Add(t.Name);
            }
            return ok;
        }

        public int RevertKeys(List<Tweak> items, List<string> failed)
        {
            int ok = 0;
            foreach (var t in items)
            {
                string err = Revert(t);
                if (err == null) ok++;
                else if (failed != null) failed.Add(t.Name);
            }
            return ok;
        }

        /* ---------------- 注册表底层 ---------------- */

        static bool IsInt(string s)
        {
            int v;
            return int.TryParse(s, out v);
        }

        static RegistryKey Open(string hive, RegistryView view)
        {
            RegistryHive h = string.Equals(hive, "HKLM", StringComparison.OrdinalIgnoreCase)
                ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
            return RegistryKey.OpenBaseKey(h, view);
        }

        string RegRead(TweakPair p, out bool exists)
        {
            exists = false;
            try
            {
                foreach (RegistryView view in new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    using (var root = Open(p.hive, view))
                    using (var k = root.OpenSubKey(p.sub))
                    {
                        if (k == null) continue;
                        object v = k.GetValue(p.name);
                        if (v == null) continue;
                        exists = true;
                        return Convert.ToString(v);
                    }
                }
            }
            catch { }
            return null;
        }

        bool PairMatch(TweakPair p)
        {
            bool exists;
            string cur = RegRead(p, out exists);
            if (!exists) return false;
            string want = Convert.ToString(p.value);
            return string.Equals(cur, want, StringComparison.OrdinalIgnoreCase);
        }

        string RegWrite(TweakPair p)
        {
            try
            {
                // 统一写 64 位视图；32 位系统上 Registry64 == Registry32
                using (var root = Open(p.hive, RegistryView.Registry64))
                using (var k = root.CreateSubKey(p.sub))
                {
                    if (k == null) return "无法打开注册表键：" + p.sub;
                    if (p.isString) k.SetValue(p.name, Convert.ToString(p.value), RegistryValueKind.String);
                    else k.SetValue(p.name, Convert.ToInt32(p.value), RegistryValueKind.DWord);
                }
                return null;
            }
            catch (UnauthorizedAccessException) { return "需要管理员权限"; }
            catch (Exception ex) { return ex.Message; }
        }

        void RegDelete(TweakPair p)
        {
            try
            {
                using (var root = Open(p.hive, RegistryView.Registry64))
                using (var k = root.OpenSubKey(p.sub, true))
                {
                    if (k != null) k.DeleteValue(p.name, false);
                }
            }
            catch { }
        }

        /* ---------------- 备份 ---------------- */

        static string BkKey(string key, TweakPair p)
        {
            return key + "|" + p.hive + "|" + p.sub + "|" + p.name;
        }

        void BackupOnce(string key, TweakPair p)
        {
            string k = BkKey(key, p);
            if (_backup.ContainsKey(k)) return;
            bool exists;
            string cur = RegRead(p, out exists);
            _backup[k] = exists ? cur : "__ABSENT__";
            SaveBackup();
        }

        void LoadBackup()
        {
            try
            {
                if (!File.Exists(_bkPath)) return;
                foreach (string line in File.ReadAllLines(_bkPath, Encoding.UTF8))
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    int i = line.LastIndexOf('|');
                    if (i <= 0) continue;
                    _backup[line.Substring(0, i)] = line.Substring(i + 1);
                }
            }
            catch { }
        }

        void SaveBackup()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# 优化前的原始值，勿手工删改：key|hive|sub|name|原值");
                foreach (var kv in _backup) sb.AppendLine(kv.Key + "|" + kv.Value);
                File.WriteAllText(_bkPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        public static bool IsAdmin()
        {
            try
            {
                var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                var pr = new System.Security.Principal.WindowsPrincipal(id);
                return pr.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        static bool Run(string command)
        {
            try
            {
                int sp = command.IndexOf(' ');
                string exe = sp < 0 ? command : command.Substring(0, sp);
                string args = sp < 0 ? "" : command.Substring(sp + 1);
                var psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (var p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    p.WaitForExit(8000);
                    return p.HasExited && p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        /// <summary>执行 sc 命令并返回退出码；1056/1062 这类“本来就是这样”的码交给调用方判断。</summary>
        static int RunSc(string verb, string name)
        {
            try
            {
                var psi = new ProcessStartInfo("sc.exe", verb + " \"" + name + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (var p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    p.WaitForExit(15000);
                    return p.HasExited ? p.ExitCode : -1;
                }
            }
            catch { return -1; }
        }

        /* ---------------- 优化项定义 ---------------- */

        Tweak Reg(string key, string group, int level, string name, string desc)
        {
            var t = new Tweak();
            t.Key = key; t.Group = group; t.Level = level; t.Name = name; t.Desc = desc;
            All.Add(t);
            return t;
        }

        static void D(Tweak t, string hive, string sub, string name, int value)
        {
            var p = new TweakPair();
            p.hive = hive; p.sub = sub; p.name = name; p.value = value; p.isString = false;
            t.Pairs.Add(p);
        }

        static void Sz(Tweak t, string hive, string sub, string name, string value)
        {
            var p = new TweakPair();
            p.hive = hive; p.sub = sub; p.name = name; p.value = value; p.isString = true;
            t.Pairs.Add(p);
        }

        void Build()
        {
            const string CUR = "HKCU";
            const string LM = "HKLM";
            Tweak t;

            /* ---- 系统优化基础 ---- */
            t = Reg("mouse_accel", "system", 1, "禁用鼠标加速", "去掉指针加速度，移动更线性，适合 FPS");
            D(t, CUR, @"Control Panel\Mouse", "MouseSpeed", 0);
            D(t, CUR, @"Control Panel\Mouse", "MouseThreshold1", 0);
            D(t, CUR, @"Control Panel\Mouse", "MouseThreshold2", 0);

            t = Reg("gamedvr", "system", 1, "禁用 GameDVR 录制", "关闭系统后台录制，省下编码开销");
            D(t, CUR, @"System\GameConfigStore", "GameDVR_Enabled", 0);
            D(t, CUR, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0);

            t = Reg("gamebar", "system", 1, "禁用 Xbox 游戏栏", "减少 GameBar 常驻占用");
            D(t, CUR, @"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 0);
            D(t, CUR, @"Software\Microsoft\GameBar", "ShowStartupPanel", 0);

            t = Reg("menu_delay", "system", 1, "桌面响应优化", "菜单与列表弹出零延迟");
            Sz(t, CUR, @"Control Panel\Desktop", "MenuShowDelay", "0");

            t = Reg("visual_fx", "system", 1, "视觉效果最佳性能", "关闭窗口动画与阴影特效");
            D(t, CUR, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2);

            t = Reg("file_ext", "system", 1, "显示文件扩展名", "资源管理器里直接看到 .exe/.dll");
            D(t, CUR, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 0);

            t = Reg("launch_this_pc", "system", 1, "资源管理器打开此电脑", "打开即是此电脑，不再进快速访问");
            D(t, CUR, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo", 1);

            t = Reg("no_search_suggest", "system", 1, "搜索去除联网建议", "不再回传搜索词并显示 Bing 热点");
            D(t, CUR, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1);

            t = Reg("desktop_qos", "system", 2, "关闭后台应用运行", "阻止商店应用留在后台吃内存");
            D(t, CUR, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1);

            t = Reg("no_hibernate", "system", 2, "禁用休眠", "省下与内存等大的磁盘空间，减少状态切换");
            t.Cmd = "powercfg /h off";
            t.CmdUndo = "powercfg /h on";
            t.Restart = false;
            t.Probe = delegate { return !File.Exists(@"C:\hiberfil.sys"); };

            t = Reg("auto_maintenance", "system", 2, "禁用自动维护", "阻止系统在后台跑维护任务");
            t.Admin = true;
            D(t, LM, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\Maintenance", "MaintenanceDisabled", 1);

            t = Reg("fast_startup", "system", 2, "禁用快速启动", "解决少数游戏的启动与显卡兼容问题");
            t.Admin = true;
            D(t, LM, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0);

            t = Reg("no_auto_reboot", "system", 2, "更新时不自动重启", "有程序在跑时不因 Windows 更新重启");
            t.Admin = true;
            D(t, LM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers", 1);

            /* ---- 服务优化 ---- */
            t = Reg("svc_wsearch", "service", 2, "关闭 Windows 搜索索引", "停止后台索引，减少磁盘随机读");
            t.Admin = true;
            t.Svc = "WSearch";
            D(t, LM, @"SYSTEM\CurrentControlSet\Services\WSearch", "Start", 4);

            t = Reg("svc_sysmain", "service", 2, "关闭 SysMain 预读", "SSD 上收益有限，关掉省内存");
            t.Admin = true;
            t.Svc = "SysMain";
            D(t, LM, @"SYSTEM\CurrentControlSet\Services\SysMain", "Start", 4);

            t = Reg("svc_diagtrack", "service", 2, "关闭遥测服务", "DiagTrack 停止上报与上传");
            t.Admin = true;
            t.Svc = "DiagTrack";
            D(t, LM, @"SYSTEM\CurrentControlSet\Services\DiagTrack", "Start", 4);

            t = Reg("svc_xbox", "service", 2, "关闭 Xbox 相关服务", "不玩 Xbox 游戏时纯属常驻");
            t.Admin = true;
            t.Svc = "XblAuthManager,XblGameSave,XboxNetApiSvc";
            D(t, LM, @"SYSTEM\CurrentControlSet\Services\XblAuthManager", "Start", 4);
            D(t, LM, @"SYSTEM\CurrentControlSet\Services\XblGameSave", "Start", 4);
            D(t, LM, @"SYSTEM\CurrentControlSet\Services\XboxNetApiSvc", "Start", 4);

            t = Reg("svc_fax", "service", 1, "关闭传真服务", "传真功能基本无人使用");
            t.Admin = true;
            t.Svc = "Fax";
            D(t, LM, @"SYSTEM\CurrentControlSet\Services\Fax", "Start", 4);

            t = Reg("svc_remote_registry", "service", 1, "关闭远程注册表", "减少一个可被远程访问的服务");
            t.Admin = true;
            t.Svc = "RemoteRegistry";
            D(t, LM, @"SYSTEM\CurrentControlSet\Services\RemoteRegistry", "Start", 4);

            t = Reg("svc_retail_demo", "service", 1, "关闭零售演示模式", "零售机演示服务，普通用户用不到");
            t.Admin = true;
            t.Svc = "RetailDemo";
            D(t, LM, @"SYSTEM\CurrentControlSet\Services\RetailDemo", "Start", 4);

            /* ---- 显卡 / GPU ---- */
            t = Reg("hags", "gpu", 3, "开启 GPU 硬件加速调度", "HAGS，降低渲染调度延迟，需重启");
            t.Admin = true;
            t.Restart = true;
            D(t, LM, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2);

            t = Reg("ulps", "gpu", 3, "禁用显卡超低功耗", "不让显卡在空闲时降到待机电压，减少起帧抖动");
            t.Admin = true;
            t.Restart = true;
            D(t, LM, @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0000", "EnableUlps", 0);

            t = Reg("mpo_off", "gpu", 3, "关闭 MPO 多平面覆盖", "解决部分机器全屏游戏闪烁 / 掉帧");
            t.Admin = true;
            t.Restart = true;
            D(t, LM, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5);

            /* ---- 网络 / TCP ---- */
            t = Reg("qos_reserve", "net", 2, "释放 QoS 预留带宽", "默认预留 20% 带宽，这里放回给游戏");
            t.Admin = true;
            D(t, LM, @"SOFTWARE\Policies\Microsoft\Windows\Psched", "NonBestEffortLimit", 0);

            t = Reg("nagle", "net", 3, "关闭 Nagle 算法", "小包立即发送，降低联机延迟（需逐网卡写入）");
            t.Admin = true;
            BuildNagle(t);

            t = Reg("tcp_fast_open", "net", 2, "开启 TCP 快速打开", "减少握手往返，进服更快");
            t.Admin = true;
            D(t, LM, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "EnableTCPA", 1);

            /* ---- 隐私保护 ---- */
            t = Reg("ad_id", "privacy", 1, "禁用广告标识符", "关闭广告 ID 与个性化广告跟踪");
            D(t, CUR, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0);

            t = Reg("activity_history", "privacy", 1, "关闭活动历史记录", "不再记录与上传时间线活动");
            D(t, CUR, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "PublishUserActivities", 0);

            t = Reg("input_personal", "privacy", 1, "关闭输入个性化收集", "不上传输入法文本与墨迹数据");
            D(t, CUR, @"Software\Microsoft\Input\TIPC", "Enabled", 0);

            t = Reg("start_track", "privacy", 1, "关闭应用启动跟踪", "不记录常用程序启动轨迹");
            D(t, CUR, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackProgs", 0);

            t = Reg("telemetry", "privacy", 2, "关闭诊断数据上报", "遥测级别降到最低");
            t.Admin = true;
            D(t, LM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0);

            t = Reg("content_delivery", "privacy", 1, "关闭开始菜单推荐", "不再推送推荐应用与推广内容");
            D(t, CUR, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", 0);
            D(t, CUR, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338388Enabled", 0);

            /* ---- 游戏调度 ---- */
            t = Reg("game_mode", "game", 1, "开启 Windows 游戏模式", "系统优先保障游戏线程与显存");
            D(t, CUR, @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1);
            D(t, CUR, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1);

            t = Reg("disable_fse", "game", 2, "关闭全屏优化", "避免 DWM 合成带来的额外延迟");
            D(t, CUR, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", 2);
            D(t, CUR, @"System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode", 1);

            t = Reg("cpu_throttle", "game", 3, "禁止 CPU 降频", "保持最高主频，笔记本注意温度");
            t.Admin = true;
            D(t, LM, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1);
        }

        /// <summary>Nagle 是按网卡 GUID 存的，需要枚举所有接口分别写入。</summary>
        void BuildNagle(Tweak t)
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var ifs = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces"))
                {
                    if (ifs != null)
                    {
                        foreach (string g in ifs.GetSubKeyNames())
                        {
                            string sub = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + g;
                            D(t, "HKLM", sub, "TcpAckFrequency", 1);
                            D(t, "HKLM", sub, "TCPNoDelay", 1);
                        }
                    }
                }
            }
            catch { }
        }
    }
}

// 显卡伪装：只改写注册表里的设备显示名称（DriverDesc / AdapterString / ChipType），
// 不动驱动文件、不改硬件 ID，首次改动前备份原值，可一键还原。
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace GpxBg
{
    class GpuAdapter
    {
        public string sub = "";
        public string name = "";
        public string driver = "";
        public string vendor = "";
    }

    class GpuMask
    {
        public Action<string> OnLog;

        const string ClassRoot = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

        static readonly string[] Fields = {
            "DriverDesc",
            "HardwareInformation.AdapterString",
            "HardwareInformation.ChipType"
        };

        public static readonly string[] Presets = {
            "NVIDIA GeForce GTX 650",
            "NVIDIA GeForce GTX 1050 Ti",
            "NVIDIA GeForce RTX 3060",
            "NVIDIA GeForce GTX 560",
            "AMD Radeon R7 240"
        };

        readonly string _bkPath;

        public GpuMask(string dataDir)
        {
            _bkPath = Path.Combine(dataDir, "bg-gpu-backup.txt");
        }

        public bool AdminOk { get { return TweakSet.IsAdmin(); } }

        /// <summary>是否处于伪装状态（有备份即说明改过）。</summary>
        public bool Masked()
        {
            try
            {
                if (!File.Exists(_bkPath)) return false;
                foreach (string line in File.ReadAllLines(_bkPath, Encoding.UTF8))
                    if (line.Length > 0 && line[0] != '#') return true;
            }
            catch { }
            return false;
        }

        /// <summary>当前显卡（第一张带名称的适配器）。</summary>
        public List<GpuAdapter> Adapters()
        {
            var list = new List<GpuAdapter>();
            try
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = root.OpenSubKey(ClassRoot))
                {
                    if (k == null) return list;
                    foreach (string sub in k.GetSubKeyNames())
                    {
                        if (sub.Length != 4) continue;   // 只看 0000 / 0001
                        using (var d = k.OpenSubKey(sub))
                        {
                            if (d == null) continue;
                            string desc = Convert.ToString(d.GetValue("DriverDesc", ""));
                            if (desc.Length == 0) continue;
                            var a = new GpuAdapter();
                            a.sub = sub;
                            a.name = desc;
                            a.driver = Convert.ToString(d.GetValue("DriverVersion", ""));
                            a.vendor = Convert.ToString(d.GetValue("ProviderName", ""));
                            list.Add(a);
                        }
                    }
                }
            }
            catch { }
            return list;
        }

        public string CurrentName()
        {
            var ads = Adapters();
            return ads.Count == 0 ? "(未读取到显卡)" : ads[0].name;
        }

        /// <summary>把显示名改成 model，返回 null 表示成功。</summary>
        public string Apply(string model)
        {
            if (string.IsNullOrEmpty(model)) return "请先选择要伪装的型号";
            if (!AdminOk) return "需要管理员权限（右键程序 → 以管理员身份运行）";

            var ads = Adapters();
            if (ads.Count == 0) return "读不到显卡注册表项（需要管理员权限）";

            int n = 0;
            foreach (var a in ads)
            {
                foreach (string f in Fields)
                {
                    string cur = ReadValue(a.sub, f);
                    if (cur == null) continue;          // 这张卡没有该字段就跳过
                    BackupOnce(a.sub, f, cur);
                    string err = SetValue(a.sub, f, model);
                    if (err != null) return err;
                    n++;
                }
            }
            if (n == 0) return "没有找到可改写的显卡字段";
            if (OnLog != null) OnLog("显卡伪装已应用：" + model + "（" + ads.Count + " 张卡 / " + n + " 个字段）");
            return null;
        }

        /// <summary>还原伪装前的名称。</summary>
        public string Revert()
        {
            if (!Masked()) return "当前没有伪装记录";
            if (!AdminOk) return "需要管理员权限（右键程序 → 以管理员身份运行）";
            try
            {
                foreach (string line in File.ReadAllLines(_bkPath, Encoding.UTF8))
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    int a = line.IndexOf('|');
                    if (a <= 0) continue;
                    int b = line.IndexOf('|', a + 1);
                    if (b <= 0) continue;
                    string sub = line.Substring(0, a);
                    string field = line.Substring(a + 1, b - a - 1);
                    string val = line.Substring(b + 1);
                    if (val == "__ABSENT__") DeleteValue(sub, field);
                    else
                    {
                        string err = SetValue(sub, field, val);
                        if (err != null) return err;
                    }
                }
                File.Delete(_bkPath);
                if (OnLog != null) OnLog("显卡名称已恢复原样");
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        /* ---------------- 注册表 ---------------- */

        static RegistryKey OpenAdapter(string sub, bool writable)
        {
            // root 故意不释放：子键要在调用方 using 期间一直有效，root 交给 GC
            RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            return root.OpenSubKey(ClassRoot + "\\" + sub, writable);
        }

        static string ReadValue(string sub, string field)
        {
            try
            {
                using (var k = OpenAdapter(sub, false))
                {
                    if (k == null) return null;
                    object v = k.GetValue(field);
                    return v == null ? null : Convert.ToString(v);
                }
            }
            catch { return null; }
        }

        static string SetValue(string sub, string field, string val)
        {
            try
            {
                using (var k = OpenAdapter(sub, true))
                {
                    if (k == null) return "无法写入显卡注册表（需要管理员权限）";
                    k.SetValue(field, val, RegistryValueKind.String);
                }
                return null;
            }
            catch (UnauthorizedAccessException) { return "需要管理员权限（右键程序 → 以管理员身份运行）"; }
            catch (Exception ex) { return ex.Message; }
        }

        static void DeleteValue(string sub, string field)
        {
            try
            {
                using (var k = OpenAdapter(sub, true))
                {
                    if (k != null) k.DeleteValue(field, false);
                }
            }
            catch { }
        }

        /* ---------------- 备份 ---------------- */

        bool HasBackup(string sub, string field)
        {
            try
            {
                if (!File.Exists(_bkPath)) return false;
                string prefix = sub + "|" + field + "|";
                foreach (string line in File.ReadAllLines(_bkPath, Encoding.UTF8))
                    if (line.StartsWith(prefix, StringComparison.Ordinal)) return true;
            }
            catch { }
            return false;
        }

        void BackupOnce(string sub, string field, string cur)
        {
            if (HasBackup(sub, field)) return;
            try
            {
                var sb = new StringBuilder();
                if (!File.Exists(_bkPath)) sb.AppendLine("# 伪装前的显卡名称，勿手工删改：子键|字段|原值");
                sb.AppendLine(sub + "|" + field + "|" + cur);
                File.AppendAllText(_bkPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}

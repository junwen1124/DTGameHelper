// NVIDIA 驱动设置（NVAPI DRS）直连封装：只 P/Invoke 系统自带的 nvapi64.dll，不依赖任何 SDK。
// 全部操作走「读原值 → 写临时值 → 存盘」，还原时按原值写回、原来没有的删掉，改动可以精确回滚。
//
// 几个关键常量不是猜的：NVDRS_SETTING 的布局、结构体版本号、设置项 ID 都与
// NVIDIA 驱动设置库（nvidiaProfileInspector 的 ESetting 枚举）逐项核对过。
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace GpxBg
{
    static class NvDrs
    {
        /* ================= 设置项 ID（驱动设置库里的原始 ID） ================= */
        public const uint IdPState    = 0x1057EB71;   // 电源管理模式 PREFERRED_PSTATE
        public const uint IdVSyncMode = 0x00A879CF;   // 垂直同步 VSYNCMODE
        public const uint IdPreRender = 0x007BA09E;   // 最大预渲染帧 PRERENDERLIMIT
        public const uint IdFrlFps    = 0x10835002;   // 帧率限制 V3 的 FRL_FPS
        public const uint IdVrrApp    = 0x10A879CF;   // G-SYNC 应用覆盖 VRR_APP_OVERRIDE
        public const uint IdCudaFb    = 0x10ECECC9;   // CUDA - 系统内存回退策略（驱动 546.01+）
        public const uint IdLodBias   = 0x0019BB68;   // 纹理过滤 - 负 LOD 偏移 PS_TEXFILTER_NO_NEG_LODBIAS
        public const uint IdTrilinOpt = 0x002ECAF2;   // 纹理过滤 - 三线性优化 PS_TEXFILTER_DISABLE_TRILIN_SLOPE
        public const uint IdAnisoOpt  = 0x00E73211;   // 纹理过滤 - 各向异性采样优化 PS_TEXFILTER_ANISO_OPTS2
        public const uint IdTexQuality= 0x00CE2691;   // 纹理过滤 - 质量 QUALITY_ENHANCEMENTS
        public const uint IdThreadOpt = 0x20C1221E;   // 线程优化 OGL_THREAD_CONTROL

        /* ---------------- 取值（同样是驱动里定义的原始值） ---------------- */
        public const uint VSyncForceOff = 0x08416747;
        public const uint VSyncForceOn  = 0x47814940;
        public const uint VSyncDefault  = 0x60925292;

        public const uint PStateAdaptive = 0;         // 自适应
        public const uint PStateMaxPerf  = 1;         // 最高性能
        public const uint PStateOptimal  = 5;         // 最佳功率

        /* ================= NVAPI 函数 ID ================= */
        const uint FnInitialize      = 0x0150E828;    // NvAPI_Initialize
        const uint FnCreateSession   = 0x0694D52E;    // NvAPI_DRS_CreateSession
        const uint FnDestroySession  = 0xDAD9CFF8;    // NvAPI_DRS_DestroySession
        const uint FnLoadSettings    = 0x375DBD6B;    // NvAPI_DRS_LoadSettings
        const uint FnSaveSettings    = 0xFCBC7E14;    // NvAPI_DRS_SaveSettings
        const uint FnGetGlobalProf   = 0x617BFF9F;    // NvAPI_DRS_GetCurrentGlobalProfile
        const uint FnFindAppByName   = 0xEEE566B2;    // NvAPI_DRS_FindApplicationByName
        const uint FnGetSetting      = 0x73BF8338;    // NvAPI_DRS_GetSetting
        const uint FnSetSetting      = 0x577DD202;    // NvAPI_DRS_SetSetting
        const uint FnDelSetting      = 0xE4A26362;    // NvAPI_DRS_DeleteProfileSetting

        /* ================= 原生结构 ================= */
        const int UStrMax = 2048;                     // NVAPI_UNICODE_STRING_MAX
        const int BinMax  = 4096;                     // NVAPI_BINARY_DATA_MAX
        const uint SettingVer = 0x00013020;           // sizeof(NVDRS_SETTING_V1) | 1<<16
        const uint AppVer     = 0x0004500C;           // NVDRS_APPLICATION_VER_V4
        static readonly int AppSize = 0x500C;         // sizeof(NVDRS_APPLICATION_V4)

        // NVDRS_SETTING 平铺版：union 的头 4 字节就是 DWORD 设置项的值（二进制设置时才是长度），
        // 后面 4096 字节留给二进制数据。整体必须正好等于 NVDRS_SETTING_VER 里的长度（0x3020）。
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct Setting
        {
            public uint version;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = UStrMax)] public ushort[] name;
            public uint id;
            public uint type;
            public uint location;
            public uint isCurrentPredefined;
            public uint isPredefinedValid;
            public uint preU32;                 // predefinedValue 的前 4 字节
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = BinMax)] public byte[] preData;
            public uint curU32;                 // currentValue 的前 4 字节 = DWORD 设置的当前值
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = BinMax)] public byte[] curData;

            public void Init()
            {
                version = SettingVer;
                name = new ushort[UStrMax];
                preData = new byte[BinMax];
                curData = new byte[BinMax];
            }
        }

        /* ================= 原生函数签名（全部 __cdecl） ================= */
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate IntPtr QueryInterface(uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int FnInit();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int FnSession(out IntPtr session);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int FnSessionArg(IntPtr session);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int FnProfile(IntPtr session, out IntPtr profile);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int FnFindApp(IntPtr session, ushort[] appName, out IntPtr profile, byte[] app);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int FnGet(IntPtr session, IntPtr profile, uint id, ref Setting setting);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int FnSet(IntPtr session, IntPtr profile, ref Setting setting);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int FnDel(IntPtr session, IntPtr profile, uint id);

        /* ================= 加载状态 ================= */
        public static string Error = "";
        static bool _tried, _ok;
        static IntPtr _dll;
        static QueryInterface _qi;
        static FnInit _init;
        static FnSession _create;
        static FnSessionArg _destroy, _load, _save;
        static FnProfile _global;
        static FnFindApp _findApp;
        static FnGet _get;
        static FnSet _set;
        static FnDel _del;

        /// <summary>把 NVAPI 当前错误码翻成人话，日志用。</summary>
        public static string Text(int code)
        {
            switch (code)
            {
                case 0: return "成功";
                case -1: return "驱动返回错误(-1)";
                case -2: return "找不到 nvapi 动态库";
                case -3: return "驱动不支持该功能(-3)";
                case -4: return "NVAPI 未初始化(-4)";
                case -5: return "参数无效(-5)";
                case -6: return "没有 NVIDIA 显卡(-6)";
                case -8: return "句柄无效(-8)";
                case -9: return "驱动不支持该结构版本(-9)";
                case -14: return "空指针(-14)";
                default: return "驱动返回错误(" + code + ")";
            }
        }

        /// <summary>nvapi64.dll 是否可用（可用返回 true，err 给失败原因）。</summary>
        public static bool Ready(out string err)
        {
            if (!_tried) Init();
            err = Error;
            return _ok;
        }

        static void Init()
        {
            _tried = true;
            try
            {
                _dll = LoadLibrary(IntPtr.Size == 8 ? "nvapi64.dll" : "nvapi.dll");
                if (_dll == IntPtr.Zero) { Error = "没有找到 NVIDIA 驱动（nvapi 未安装）"; return; }

                IntPtr p = GetProcAddress(_dll, "nvapi_QueryInterface");
                if (p == IntPtr.Zero) { Error = "NVIDIA 驱动没有导出查询接口"; return; }
                _qi = (QueryInterface)Marshal.GetDelegateForFunctionPointer(p, typeof(QueryInterface));

                _init = Q<FnInit>(FnInitialize);
                _create = Q<FnSession>(FnCreateSession);
                _destroy = Q<FnSessionArg>(FnDestroySession);
                _load = Q<FnSessionArg>(FnLoadSettings);
                _save = Q<FnSessionArg>(FnSaveSettings);
                _global = Q<FnProfile>(FnGetGlobalProf);
                _findApp = Q<FnFindApp>(FnFindAppByName);
                _get = Q<FnGet>(FnGetSetting);
                _set = Q<FnSet>(FnSetSetting);
                _del = Q<FnDel>(FnDelSetting);

                if (_init == null || _create == null || _load == null || _save == null
                    || _get == null || _set == null || _global == null)
                {
                    Error = "NVAPI 接口不完整（驱动过旧或不是 NVIDIA 显卡）";
                    return;
                }

                int st = _init();
                if (st != 0) { Error = "NVAPI 初始化失败：" + Text(st); return; }
                _ok = true;
            }
            catch (Exception ex)
            {
                Error = "NVAPI 加载异常：" + ex.Message;
            }
        }

        static T Q<T>(uint id) where T : class
        {
            try
            {
                IntPtr p = _qi(id);
                if (p == IntPtr.Zero) return null;
                return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
            }
            catch { return null; }
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibrary(string file);
        [DllImport("kernel32", CharSet = CharSet.Ansi, SetLastError = true)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);

        /* ================= 会话 ================= */

        /// <summary>
        /// 一次读写会话。settings 必须落在某个 profile 里：
        /// 有游戏完整路径且驱动里已有它的 profile 就写那一份，否则写当前全局 profile。
        /// </summary>
        public sealed class Session : IDisposable
        {
            IntPtr _session;
            IntPtr _profile;
            public bool AppProfile;   // true = 写的是该游戏自己的 profile

            public static Session Open(string appPath)
            {
                string err;
                if (!Ready(out err)) return null;

                var s = new Session();
                if (_create(out s._session) != 0 || s._session == IntPtr.Zero)
                {
                    Error = "创建 DRS 会话失败";
                    return null;
                }
                if (_load(s._session) != 0)
                {
                    s.Dispose();
                    Error = "读取驱动设置失败";
                    return null;
                }

                if (!string.IsNullOrEmpty(appPath) && _findApp != null)
                {
                    try
                    {
                        var buf = new byte[AppSize];
                        BitConverter.GetBytes(AppVer).CopyTo(buf, 0);
                        var name = new ushort[UStrMax];
                        WriteStr(name, appPath);
                        IntPtr prof;
                        if (_findApp(s._session, name, out prof, buf) == 0 && prof != IntPtr.Zero)
                        {
                            s._profile = prof;
                            s.AppProfile = true;
                        }
                    }
                    catch { }
                }

                if (s._profile == IntPtr.Zero)
                {
                    IntPtr prof;
                    if (_global(s._session, out prof) != 0 || prof == IntPtr.Zero)
                    {
                        s.Dispose();
                        Error = "取不到驱动配置文件（可能是权限问题）";
                        return null;
                    }
                    s._profile = prof;
                    s.AppProfile = false;
                }
                return s;
            }

            static void WriteStr(ushort[] dst, string s)
            {
                for (int i = 0; i < dst.Length; i++) dst[i] = 0;
                if (string.IsNullOrEmpty(s)) return;
                int n = Math.Min(s.Length, dst.Length - 1);
                for (int i = 0; i < n; i++) dst[i] = s[i];
            }

            /// <summary>读一个 DWORD 设置。exists = 该值由当前 profile 显式定义（可以据此判断要不要删）。</summary>
            public int Get(uint id, out uint value, out bool exists)
            {
                value = 0;
                exists = false;
                try
                {
                    var st = new Setting();
                    st.Init();
                    int r = _get(_session, _profile, id, ref st);
                    if (r != 0) return r;
                    exists = st.location == 0;      // 0 = 当前 profile 自己定义；其它是继承来的（改完要删掉覆盖）
                    value = st.curU32;              // DWORD 设置：union 头 4 字节就是值
                    return 0;
                }
                catch (Exception ex) { Error = ex.Message; return -1; }
            }

            public int Set(uint id, uint value)
            {
                try
                {
                    var st = new Setting();
                    st.Init();
                    st.id = id;
                    st.type = 0;                    // NVDRS_DWORD_TYPE
                    st.location = 0;                // NVDRS_CURRENT_PROFILE_LOCATION
                    st.curU32 = value;              // DWORD 设置只写 union 头 4 字节
                    return _set(_session, _profile, ref st);
                }
                catch (Exception ex) { Error = ex.Message; return -1; }
            }

            public int Delete(uint id)
            {
                try { return _del(_session, _profile, id); }
                catch (Exception ex) { Error = ex.Message; return -1; }
            }

            /// <summary>把会话里的改动写回驱动数据库；不调用等于什么都没做。</summary>
            public int Save()
            {
                try { return _save(_session); }
                catch (Exception ex) { Error = ex.Message; return -1; }
            }

            public void Dispose()
            {
                try
                {
                    if (_session != IntPtr.Zero && _destroy != null) _destroy(_session);
                }
                catch { }
                _session = IntPtr.Zero;
                _profile = IntPtr.Zero;
            }
        }

        /* ================= 配置 → 要写的值 ================= */

        /// <summary>按配置拼出这次要写的设置。值是 -1 的项表示「不动」。</summary>
        public static Dictionary<uint, uint> Plan(Cfg cfg)
        {
            var d = new Dictionary<uint, uint>();
            if (cfg.nvPstate >= 0)
            {
                if (cfg.nvPstate == 0) d[IdPState] = PStateAdaptive;
                else if (cfg.nvPstate == 5) d[IdPState] = PStateOptimal;
                else d[IdPState] = PStateMaxPerf;
            }
            if (cfg.nvVsync >= 0)
            {
                if (cfg.nvVsync == 0) d[IdVSyncMode] = VSyncForceOff;
                else if (cfg.nvVsync == 1) d[IdVSyncMode] = VSyncForceOn;
                else d[IdVSyncMode] = VSyncDefault;
            }
            if (cfg.nvPrerender >= 0) d[IdPreRender] = (uint)Math.Max(0, Math.Min(255, cfg.nvPrerender));
            if (cfg.nvFps >= 0) d[IdFrlFps] = (uint)Math.Max(0, Math.Min(1023, cfg.nvFps));
            if (cfg.nvGsync >= 0) d[IdVrrApp] = cfg.nvGsync == 0 ? 0u : 1u;
            if (cfg.nvCudaFb >= 0) d[IdCudaFb] = (uint)Math.Min(2, cfg.nvCudaFb);
            if (cfg.nvLod >= 0) d[IdLodBias] = cfg.nvLod == 0 ? 0u : 1u;
            if (cfg.nvTrilin >= 0) d[IdTrilinOpt] = cfg.nvTrilin == 0 ? 0u : 1u;
            if (cfg.nvAnisoOpt >= 0) d[IdAnisoOpt] = cfg.nvAnisoOpt == 0 ? 0u : 1u;
            if (cfg.nvTexQuality >= 0)
            {
                // 0=质量 10=性能 20=高性能，驱动里的「高质量」是 0xFFFFFFF6，配置里用 -10 表示
                d[IdTexQuality] = cfg.nvTexQuality == -10 ? 0xFFFFFFF6u : (uint)Math.Min(20, cfg.nvTexQuality);
            }
            if (cfg.nvThreadOpt >= 0) d[IdThreadOpt] = (uint)Math.Min(2, cfg.nvThreadOpt);
            return d;
        }

        /* ================= 应用 / 还原 ================= */

        /// <summary>
        /// 按计划写驱动设置。写成功一项就往 backup 里记一条原始值，所以还原一定是精确的。
        /// 任何一项读不到原值就跳过它，绝不写一个没法回滚的值。
        /// changes 会收到「名称：旧值 → 新值」的清单，只包含真正发生变化的项。
        /// </summary>
        public static int Apply(Dictionary<uint, uint> plan, string appPath, List<string> backup,
            List<string> changes, out string err)
        {
            err = null;
            try
            {
                string loadErr;
                if (!Ready(out loadErr)) { err = loadErr; return 0; }
                if (plan == null || plan.Count == 0) { err = "配置里没有要改的项目"; return 0; }

                string app = appPath == null ? "" : appPath;
                var s = Session.Open(app.Length == 0 ? null : app);
                if (s == null) { err = Error; return 0; }

                var saved = new List<string>();
                var changed = changes == null ? null : new List<string>();
                int applied = 0;
                try
                {
                    foreach (var kv in plan)
                    {
                        uint old;
                        bool had;
                        if (s.Get(kv.Key, out old, out had) != 0) continue;   // 驱动不认识这一项
                        if (s.Set(kv.Key, kv.Value) != 0) continue;
                        applied++;
                        if (changed != null && old != kv.Value)
                            changed.Add(Title(kv.Key) + "：" + ValueText(kv.Key, old) + " → " + ValueText(kv.Key, kv.Value));

                        // 同一次游戏里重复点「一键优化」时，保留最先记下的原始值，不能把改过的值当原值
                        string prefix = app + "|" + kv.Key.ToString("X8") + "|";
                        bool known = false;
                        foreach (string e in backup)
                        {
                            if (e.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { known = true; break; }
                        }
                        if (!known) saved.Add(prefix + (had ? "1" : "0") + "|" + old);
                    }

                    if (applied > 0 && s.Save() != 0)
                    {
                        err = "驱动数据库写入失败（可能被安全软件拦截）";
                        return 0;
                    }
                }
                finally { s.Dispose(); }

                if (applied == 0) { err = "驱动没有接受任何设置（不是 NVIDIA 显卡或驱动太旧）"; return 0; }
                backup.AddRange(saved);
                if (changed != null) changes.AddRange(changed.ToArray());
                return applied;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return 0;
            }
        }

        /// <summary>按备份写回：原来有值的写回原值，原来没有的删掉，不留覆盖项。</summary>
        public static string Restore(List<string> entries)
        {
            if (entries == null || entries.Count == 0) return null;

            int ok = 0, fail = 0;
            try
            {
                // 同一个 profile 只开一次会话，按游戏路径分组（空 = 全局 profile）
                var groups = new Dictionary<string, List<string[]>>();
                foreach (string raw in entries)
                {
                    string[] p = raw.Split('|');
                    if (p.Length < 4) continue;
                    List<string[]> list;
                    if (!groups.TryGetValue(p[0], out list))
                    {
                        list = new List<string[]>();
                        groups[p[0]] = list;
                    }
                    list.Add(p);
                }

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in groups)
                {
                    var s = Session.Open(kv.Key.Length == 0 ? null : kv.Key);
                    if (s == null) { fail += kv.Value.Count; continue; }
                    bool touched = false;
                    try
                    {
                        foreach (string[] p in kv.Value)
                        {
                            uint id;
                            if (!uint.TryParse(p[1], System.Globalization.NumberStyles.HexNumber,
                                    System.Globalization.CultureInfo.InvariantCulture, out id)) continue;
                            if (!seen.Add(p[0] + "|" + p[1])) continue;   // 同一项只写回一次，防止旧备份里的重复记录互相覆盖

                            if (p[2] == "1")
                            {
                                uint v;
                                if (!uint.TryParse(p[3], out v)) continue;
                                if (s.Set(id, v) == 0) { ok++; touched = true; }
                                else fail++;
                            }
                            else
                            {
                                if (s.Delete(id) == 0) { ok++; touched = true; }
                                else fail++;
                            }
                        }
                        if (touched && s.Save() != 0) fail++;
                    }
                    finally { s.Dispose(); }
                }
            }
            catch (Exception ex)
            {
                return "驱动设置还原异常：" + ex.Message;
            }

            if (ok == 0 && fail == 0) return null;
            return "NVIDIA 驱动设置 " + ok + " 项" + (fail > 0 ? "（" + fail + " 项失败）" : "");
        }

        /// <summary>设置项 ID 的中文名，日志与弹窗用。</summary>
        public static string Title(uint id)
        {
            if (id == IdPState) return "电源管理模式";
            if (id == IdVSyncMode) return "垂直同步";
            if (id == IdPreRender) return "最大预渲染帧";
            if (id == IdFrlFps) return "帧率限制";
            if (id == IdVrrApp) return "G-SYNC 覆盖";
            if (id == IdCudaFb) return "CUDA 系统内存回退";
            if (id == IdLodBias) return "纹理过滤-负 LOD 偏移";
            if (id == IdTrilinOpt) return "纹理过滤-三线性优化";
            if (id == IdAnisoOpt) return "纹理过滤-各向异性采样优化";
            if (id == IdTexQuality) return "纹理过滤-质量";
            if (id == IdThreadOpt) return "线程优化";
            return "设置 0x" + id.ToString("X8");
        }

        /// <summary>把设置值翻成人话，改动提示用；认不出的值原样显示十六进制。</summary>
        public static string ValueText(uint id, uint v)
        {
            if (id == IdPState)
            {
                if (v == PStateAdaptive) return "自适应";
                if (v == PStateMaxPerf) return "最高性能";
                if (v == 2) return "驱动控制";
                if (v == 3) return "一致性能";
                if (v == 4) return "最低";
                if (v == PStateOptimal) return "最佳功率";
            }
            else if (id == IdVSyncMode)
            {
                if (v == VSyncForceOff) return "强制关闭";
                if (v == VSyncForceOn) return "强制开启";
                if (v == VSyncDefault) return "跟随应用";
            }
            else if (id == IdPreRender)
            {
                return v == 0 ? "应用控制" : v + " 帧";
            }
            else if (id == IdFrlFps)
            {
                return v == 0 ? "不限帧" : v + " FPS";
            }
            else if (id == IdVrrApp)
            {
                if (v == 0) return "允许";
                if (v == 1) return "强制关闭";
                if (v == 2) return "禁止";
                if (v == 3) return "ULMB";
                if (v == 4) return "固定刷新率";
            }
            else if (id == IdCudaFb)
            {
                if (v == 0) return "驱动默认";
                if (v == 1) return "偏好无系统内存回退";
                if (v == 2) return "偏好系统内存回退";
            }
            else if (id == IdLodBias)
            {
                return v == 0 ? "允许" : "禁止";
            }
            else if (id == IdTrilinOpt || id == IdAnisoOpt)
            {
                return v == 0 ? "关" : "开";
            }
            else if (id == IdTexQuality)
            {
                if (v == 0) return "质量";
                if (v == 10) return "性能";
                if (v == 20) return "高性能";
                if (v == 0xFFFFFFF6u) return "高质量";
            }
            else if (id == IdThreadOpt)
            {
                if (v == 0) return "默认";
                if (v == 1) return "开";
                if (v == 2) return "关";
            }
            return "0x" + v.ToString("X8");
        }

        /* ================= GPU 监测（只读，不碰驱动设置） ================= */

        /// <summary>用 NVAPI 读 GPU 温度，报告窗体用。拿不到返回 -1。</summary>
        public static class Mon
        {
            const uint FnEnumPhys = 0xE5AC921F;   // NvAPI_EnumPhysicalGPUs
            const uint FnThermal  = 0xE3640A56;   // NvAPI_GPU_GetThermalSettings

            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            delegate int FnEnumGpus(IntPtr[] handles, out uint count);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            delegate int FnThermalGet(IntPtr gpu, uint target, ref ThermalInfo info);

            // NV_GPU_THERMAL_SETTINGS_V1：version + sensorCount + 3 组 sensor，共 68 字节。
            // 每个 sensor 的字段顺序是：controller / defaultMinTemp / defaultMaxTemp / currentTemp / target。
            // 旧代码把第 4 个字段（currentTemp）误当成第 3 个，读到的其实是 defaultMaxTemp（一个固定阈值）。
            [StructLayout(LayoutKind.Sequential)]
            struct ThermalInfo
            {
                public uint version;
                public uint sensorCount;
                public uint s0controller, s0min, s0max, s0current, s0target;
                public uint s1controller, s1min, s1max, s1current, s1target;
                public uint s2controller, s2min, s2max, s2current, s2target;
            }
            const uint ThermalVer = 68u | (1u << 16);   // 0x10044

            static FnEnumGpus _enum;
            static FnThermalGet _thermal;
            static bool _tried;
            static uint _gpuCount;
            readonly static IntPtr[] _handles = new IntPtr[64];

            /// <summary>GPU 当前温度（摄氏度），多卡取最高。NVAPI 不可用或读不到返回 -1。</summary>
            public static int Temperature()
            {
                if (!_tried) Setup();
                if (_thermal == null || _gpuCount == 0) return -1;

                int max = -1;
                for (uint i = 0; i < _gpuCount; i++)
                {
                    var t = new ThermalInfo();
                    t.version = ThermalVer;
                    if (_thermal(_handles[i], 1 /*NVAPI_THERMAL_TARGET_GPU*/, ref t) != 0) continue;
                    if (t.sensorCount == 0) continue;
                    int c = (int)t.s0current;   // currentTemp，实时温度
                    if (c > 0 && c < 125 && c > max) max = c;
                }
                return max;
            }

            static void Setup()
            {
                _tried = true;
                _enum = Q<FnEnumGpus>(FnEnumPhys);
                _thermal = Q<FnThermalGet>(FnThermal);
                if (_enum == null || _thermal == null) return;
                uint n;
                if (_enum(_handles, out n) != 0 || n == 0) return;
                _gpuCount = n > 64u ? 64u : n;
            }
        }
    }
}

# DT 游戏助手（DTGameHelper）

单文件 exe 的游戏优化常驻工具：**托盘不倒，游戏一启动就自动优化，退出自动还原**。

零第三方依赖，只用到 Windows 自带的 .NET Framework 4.x；不注入任何进程，不联网，不上传任何数据。

---

## 1. 快速开始

双击 `DTGameHelper.exe`，直接弹出主界面，同时托盘区出现程序徽标（标题栏左侧、托盘、exe 图标共用同一张图）。

> 徽标优先读取 `assets\logo.png`（设计图）；文件不存在时回退到内置矢量徽标（月牙 + 发光树 + 星环）。换图后跑一次 `_build.ps1` 即可重新生成 `src\app.ico`。

| 操作 | 效果 |
| --- | --- |
| 双击托盘图标 | 打开主界面 |
| 右键托盘图标 | 全部菜单（主界面、监听、HUD、立即优化、还原、自启、退出…） |
| 关闭主界面 | 只关界面，助手继续在托盘后台工作 |
| 再次双击 exe | 会提示「已经在运行」，不会起第二份 |

开机自启：右下角胶囊或托盘菜单里的 **开机自动启动**（写 `HKCU\...\CurrentVersion\Run`，带 `--tray` 参数，开机时静默驻留托盘、不弹窗）。

---

## 2. 它会做什么

| 功能 | 实现方式 |
| --- | --- |
| 游戏进程监听 | 3 秒轮询进程列表，命中 `data/games.json` 里的 exe 就触发优化 |
| 自动优化 | 按 `optimize` 列表逐项执行，执行前把原值写进 `data/bg-backup.json` |
| 自动还原 | 游戏进程退出后按备份精确回滚（原来不存在的注册表值会被删除，而不是写成默认值） |
| 桌面 HUD | 无边框置顶半透明窗，显示 CPU / GPU / 内存 / 自身占用，1 秒刷新 |
| HUD 位置记忆 | 拖动后立即写入 `bg-config.json`，下次启动还在原地 |
| 鼠标穿透 | HUD 右键或托盘菜单切换，锁定后点击直接落到游戏上 |
| 内存自收敛 | 每 60 秒 `EmptyWorkingSet` 自己一次，避免工作集虚高 |
| 单实例 | 命名 Mutex 互斥 |
| 异常兜底 | 未捕获异常写 `data/crash.log`，不会静默消失 |
| 主界面监控 | CPU / GPU / 内存 / 磁盘读写 / 网络上下行，1 秒刷新；关掉界面即释放 |

实测占用（本机）：仅托盘待命 **WS 6\~13MB / 私有 22.6MB**；打开主界面或 HUD **WS 10\~18MB / 私有 29\~30MB**；CPU ≈ 0.2%，线程 7\~10 个。

主界面和 HUD 不是常驻负担：两者都按需创建，关闭后窗口、字体一起释放，内存回到托盘水平。

> 程序启动时调用了 `ImmDisableIME(-1)`。原因是实测发现：窗口一旦获得焦点，搜狗输入法会注入 `SogouPY.ime`(28MB) + `SogouTSF.ime`(5MB)，私有内存直接从 27MB 涨到 63MB。本程序只需要输入英文进程名，禁用 IME 后这笔开销就没有了。副作用是这个窗口里打不了中文，其余程序不受影响。

---

## 2.1 主界面

打开后分三块：

**顶部状态条** —— 当前是"空闲 · 监听 N 个游戏"还是"游戏中: xxx（已优化）"，右侧两个胶囊分别开关 `桌面 HUD` 和 `开机自启`。

**实时监测** —— 5 张卡片，均为 PDH 同源采样（与任务管理器口径一致）：

| 卡片 | 数据来源 |
| --- | --- |
| CPU | `\Processor(_Total)\% Processor Time` |
| GPU | `\GPU Engine(*)\Utilization Percentage`，按引擎归并取最大（接近任务管理器「3D」列） |
| 内存 | `GlobalMemoryStatusEx`，已用 / 总量 |
| 磁盘 | `\PhysicalDisk(_Total)\Disk Read/Write Bytes/sec` |
| 网络 | `\Network Interface(*)\Bytes Received/Sent/sec`，排除 Loopback / isatap |

字典里没有的指标（例如 CPU 温度、游戏内 FPS）不会编造，需要注入才能拿到的数据本项目一律不做。

**优化项目** —— 6 个勾选项，勾完点右下角 `应用配置` 写入 `bg-config.json`，游戏下次启动时生效：

| 勾选项 | 对应 key | 动作 |
| --- | --- | --- |
| 高性能电源 | `power` | `powercfg /setactive SCHEME_MIN` |
| 关闭后台录制 | `gamedvr` | 注册表关 GameDVR |
| 提升游戏优先级 | `priority` | 进程优先级提到 `AboveNormal` |
| 刷新 DNS 缓存 | `dns` | `ipconfig /flushdns` |
| 结束后台进程 | `killbg` | 结束下方输入框里的进程 |
| 关闭无用后台 | `closebg` | 退出浏览器 / 网盘 / 聊天 / 播放器 / 下载器（先发关闭消息，1.5 秒未退出才强杀），不碰系统进程与游戏本身 |
| 整理内存工作集 | `memtrim` | `EmptyWorkingSet` 其他大进程 |
| NVIDIA 驱动优化 | `nvdrs` | 经 `nvapi64.dll` 写驱动设置（垂直同步 / 电源管理模式 / 预渲染帧…），按原值还原 |

另外三个按钮：`立即优化`（不等游戏启动，立刻按当前配置跑一遍）、`一键还原`（按 `bg-backup.json` 精确回滚）、`应用配置`（保存勾选）。

`优化时同时整理内存工作集` 等价于配置里的 `trimOnGame`。

---

## 3. 优化项

`bg-config.json` 的 `optimize` 数组决定启用哪些，全部为真实系统操作。

| key | 动作 | 需管理员 |
| --- | --- | --- |
| `power` | `powercfg /setactive SCHEME_MIN`（高性能电源计划） | 否 |
| `gamedvr` | 注册表关闭后台录制（`GameDVR_Enabled=0`、`AppCaptureEnabled=0`） | 否 |
| `priority` | 游戏进程优先级提到 `AboveNormal`（用 High 会挤占输入/音频线程，故不采用） | 视游戏权限 |
| `dns` | `ipconfig /flushdns` | 否 |
| `killbg` | 结束 `killList` 里列出的进程 | 否 |
| `memtrim` | 整理其他大进程的工作集（跳过系统关键进程） | 否 |
| `closebg` | 退出浏览器 / 网盘 / 聊天 / 播放器 / 下载器等无用后台，释放内存 | 否 |
| `nvdrs` | 直连 `nvapi64.dll` 的 NVAPI 驱动设置接口（DRS），写垂直同步 / 电源管理模式 / 最大预渲染帧 / 帧率限制 / G-SYNC 覆盖，见第 3.1 节 | 否 |

`priority` 常见失败原因：游戏以管理员身份启动、而本助手是普通权限，此时日志会写「优先级(需以管理员运行)」。右键 exe → 以管理员身份运行即可。

---

## 3.1 NVIDIA 驱动优化（`nvdrs`）

不装 Profile Inspector、不依赖 NVAPI SDK，直接 `LoadLibrary("nvapi64.dll")` +
`nvapi_QueryInterface` 拿到 DRS 函数，按 ID 读写驱动设置库。用到的都是驱动自己
定义的原始 ID（与 Profile Inspector 同源）：

| 设置 | ID | 说明 |
| --- | --- | --- |
| 电源管理模式 | `0x1057EB71` | PREFERRED_PSTATE：0 自适应 / 1 最高性能 / 5 最佳功率 |
| 垂直同步 | `0x00A879CF` | VSYNCMODE：强制关闭 / 强制开启 / 跟随应用 |
| 最大预渲染帧 | `0x007BA09E` | PRERENDERLIMIT：0 应用控制 / 1~4 |
| 帧率限制 | `0x10835002` | FRL_FPS：0 不限帧 / 其它 = 帧数上限（最大 1023） |
| G-SYNC 覆盖 | `0x10A879CF` | VRR_APP_OVERRIDE：0 允许 / 1 强制关闭 |
| CUDA 系统内存回退 | `0x10ECECC9` | CUDASYSMEMFALLBACK：0 默认 / 1 偏好无回退 / 2 偏好回退；**只在新驱动的 DRS 库里存在**，不在的驱动上自动跳过 |
| 纹理过滤-负 LOD 偏移 | `0x0019BB68` | PS_TEXFILTER_NO_NEG_LODBIAS：0 允许 / 1 禁止 |
| 纹理过滤-三线性优化 | `0x002ECAF2` | PS_TEXFILTER_DISABLE_TRILIN_SLOPE：0 关 / 1 开 |
| 纹理过滤-各向异性采样优化 | `0x00E73211` | PS_TEXFILTER_ANISO_OPTS2：0 关 / 1 开 |
| 纹理过滤-质量 | `0x00CE2691` | QUALITY_ENHANCEMENTS：0 质量 / 10 性能 / 20 高性能 / -10 高质量 |
| 线程优化 | `0x20C1221E` | OGL_THREAD_CONTROL：0 默认 / 1 开 / 2 关 |

流程与还原方式：

1. 打开会话（`DRS_CreateSession` → `DRS_LoadSettings`）。游戏有完整路径、且驱动里已有它的
   profile 就写那一份，否则写当前全局 profile。
2. 每一项都先 `DRS_GetSetting` 读原值；**读不到原值的项直接跳过**，绝不写一个没法回滚的值。
3. 写值 → `DRS_SaveSettings` 落盘 → 把「原值 / 原本没有」记进 `bg-backup.json`。
4. 游戏退出或点「一键还原」时按记录写回：原来有值的写回原值，原来没有的删掉，不留覆盖项。

注意：

- 只对 NVIDIA 显卡有效，其他显卡这一项会显示「未检测到 NVIDIA 驱动」并自动跳过。
- 修改只影响本机当前用户，不改驱动文件、不改注册表，不会触发反作弊。
- 驱动数据库被安全软件锁住时 `SaveSettings` 会失败，此时日志里会出现「驱动数据库写入失败」，
  已写入的值不会生效，备份也不会留下假记录。

---

## 4. 文件说明

```
GamePPX/
├─ DTGameHelper.exe           编译产物
├─ build-exe.cmd              用系统自带 csc.exe 编译，不需要 VS/SDK
├─ _build.ps1                 同上（PowerShell 版），顺带重新生成图标并启动程序
├─ _icon.ps1                  只重绘图标（调徽标时秒级迭代）
├─ assets/
│  └─ logo.png                徽标设计图（放这里就优先用图，不放则用矢量版）
├─ src/
│  ├─ GPXBG.cs                全部逻辑（主循环 / 托盘 / 优化动作 / 后台清理）
│  ├─ NvDrs.cs                NVIDIA 驱动设置（NVAPI DRS）读写与还原
│  ├─ Gui.cs                  主界面绘制与交互
│  ├─ Logo.cs                 徽标：外部图优先，矢量版（月牙 / 发光树 / 星环）兜底
│  ├─ app.ico                 多尺寸图标（16~256），编译时嵌入 exe
│  └─ app.manifest            DPI 感知 / 兼容性声明
├─ tools/
│  ├─ MakeIcon.cs             把 Logo 渲染成 app.ico 的小工具
│  └─ MakeIcon.exe            编译产物（开发用）
├─ _mem.ps1 / _mem2.ps1       内存自查脚本（开发用，可删）
└─ data/                      运行时生成
   ├─ bg-config.json          配置
   ├─ bg-backup.json          优化前的系统状态（用于还原）
   ├─ bg.log                  运行日志（>512KB 自动截半）
   ├─ crash.log               仅在崩溃时出现
   └─ games.json              游戏列表（name + exe 路径）
```

`games.json` 格式：

```json
{ "games": [ { "name": "Grand Theft Auto V", "exe": "D:\\Games\\GTA5\\GTA5.exe" } ] }
```

只写文件名也能识别（`"exe": "GTA5.exe"`），助手只比对进程名。没有该文件时会回退到 `games.txt`（每行一个 exe）。

---

## 5. 配置项

`data/bg-config.json`：

| 字段 | 含义 |
| --- | --- |
| `watch` | 是否监听游戏进程 |
| `hud` | 是否显示桌面 HUD |
| `hudOpacity` | HUD 不透明度（0.1\~1.0） |
| `hudX` / `hudY` | HUD 位置（拖动后自动写回） |
| `trimOnGame` | 优化时是否整理内存工作集 |
| `optimize` | 启用的优化项 key 列表 |
| `nvPstate` | NVIDIA 电源管理模式：-1 不改 / 0 自适应 / 1 最高性能 / 5 最佳功率（默认 1） |
| `nvVsync` | NVIDIA 垂直同步：-1 不改 / 0 强制关闭 / 1 强制开启 / 2 跟随应用（默认 0） |
| `nvPrerender` | 最大预渲染帧：-1 不改 / 0 应用控制 / 1~4（默认 1） |
| `nvFps` | 帧率限制：-1 不改 / 0 不限帧 / 其它=帧数上限（默认 -1） |
| `nvGsync` | G-SYNC 覆盖：-1 不改 / 0 允许 / 1 强制关闭（默认 0） |
| `nvCudaFb` | CUDA 系统内存回退：-1 不改 / 0 驱动默认 / 1 偏好无回退 / 2 偏好回退（默认 1；驱动不支持时自动跳过） |
| `nvLod` | 纹理过滤-负 LOD 偏移：-1 不改 / 0 允许 / 1 禁止（默认 0） |
| `nvTrilin` | 纹理过滤-三线性优化：-1 不改 / 0 关 / 1 开（默认 1） |
| `nvAnisoOpt` | 纹理过滤-各向异性采样优化：-1 不改 / 0 关 / 1 开（默认 0） |
| `nvTexQuality` | 纹理过滤-质量：-1 不改 / 0 质量 / 10 性能 / 20 高性能 / -10 高质量（默认 0） |
| `nvThreadOpt` | 线程优化：-1 不改 / 0 默认 / 1 开 / 2 关（默认 1） |
| `killList` | `killbg` 要结束的进程名 |
| `games` | 兜底游戏列表（优先级低于 `games.json`） |

改完配置后：托盘 → **重新加载配置与游戏列表**，不用重启。

---

## 6. 重新编译

```bat
build-exe.cmd
```

或（会自动结束旧进程、重生成图标、编译并启动）：

```powershell
powershell -ExecutionPolicy Bypass -File _build.ps1
```

只依赖 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`（Windows 10/11 自带）。`tools\MakeIcon.exe` 把徽标渲染成 `src\app.ico`（16/20/24/32/40/48/64/128/256 共九档），再通过 `/win32icon:` 嵌进 exe、通过 `/resource:` 供界面与托盘读取。徽标来源有两级：`assets\logo.png` 存在就用图（裁掉底部文字、圆形遮罩），否则用 `src\Logo.cs` 的矢量画法。

需要排查内存时：`set GPXBG_TRACE=1` 再启动，各初始化阶段的占用会写进 `data/bg-mem.log`。

---

## 7. 已知边界

- **独占全屏游戏里看不到 HUD**：HUD 是普通置顶窗口，不注入游戏。用无边框窗口或窗口化即可见。
- **不做游戏内 FPS / Overlay / 滤镜 / 显卡超频**：这些都需要注入或厂商 SDK，本项目坚持不注入。
- **优先级提升可能失败**：见第 3 节的权限说明。
- 停用 HUD 后 `Pdh`（GPU 计数器）不会初始化，这也是 HUD 关闭时内存更低的原因。
- **主界面里打不了中文**：见 2.1 末尾的说明，是为省 30MB 输入法内存做的取舍。
- **NVIDIA 驱动优化有前提**：需要 NVIDIA 显卡与官方驱动；写的是「当前登录用户」的驱动设置库，
  多账号登录同一台电脑时各账号互不影响。没有 N 卡时该项显示「未检测到 NVIDIA 驱动」并跳过。
- **低延迟模式（Reflex）不在支持范围**：该项没有稳定的设置项 ID，冒然写会写坏驱动数据库，
  因此只提供「最大预渲染帧」这个等效的传统延迟开关。

# AudioMon3tr 音频管家 · 项目总文档

> 这份文档是**主干基线**：一个从没接触过这个项目的人（或一个新开的 AI 会话/团队成员）
> 读完就能改代码、能编译、能打包、能部署、知道哪里会炸。
>
> 老文档 `HANDOVER.md`（2026-11-04，还叫 HotkeysPro）只作历史参考；
> 冲突时**以本文档为准**。最后更新：2026-11-24。

---

## 0. 30 秒现状快照

| 项 | 值 |
|---|---|
| 产品名 / 版本 | AudioMon3tr 音频管家 `1.0.0`（AssemblyName `AudioMon3tr`） |
| 源码仓库 | `F:\DSH\workpace\HotkeysPro-src\`（目录名是历史遗留，代码里没有 HotkeysPro 了） |
| 分支 / HEAD | `feat-fluent-widget` @ `782a504`（2026-11-17 18:31）+ 2026-11-24 的 `--uninstall-silent` 修复与本文档 |
| 技术栈 | C# / .NET 10（`net10.0-windows10.0.19041.0`）WinForms 单文件，唯一 NuGet 依赖 **NAudio 2.3.0** |
| 代码量 | `src/` 48 个 `.cs`，约 16,335 行 |
| 安装版部署目录 | `F:\自制切音频\AudioMon3tr\`（用户实际在用的那份） |
| 运行时配置 | `F:\自制切音频\AudioMon3tr\audiomon3tr.txt`（UTF-8 **带 BOM**，格式 `# @key=value`） |
| 运行时日志 | `F:\自制切音频\AudioMon3tr\AudioMon3tr.log` |
| 安装包 A（自制向导） | `installer\AudioMon3tr-Setup.exe` ≈ 319 MB（自包含 .NET 运行时） |
| 安装包 B（Inno Setup） | `installer\out\AudioMon3tr-Setup-Inno.exe` ≈ 178 MB（同样自包含，体积更小、向导更标准） |
| 代码签名 | 自签名证书 `installer\certs\AudioMon3tr-CodeSign.pfx`，两个包签名状态 `Valid` |
| 当前输出 / 麦克风 | `扬声器 (花再 Halo PixelBar)` / `麦克风 (花再 Halo PixelBar)`（三个角色都设） |
| 当前调音链路 | **② 内置官方 DSP（VST）**：EAPO → `fxdsp_vst.dll`，预设 `demo7` |
| 当前小组件 | 外部 FluentFlyout（`@tbSource=1`），不是内置那套 |

**用户最在意的三件事**（改动时不要破坏）：
1. 切音频**必须真的切过去**，不能弹"成功"但设备没变；
2. 任何操作**不能卡鼠标/键盘**（输入延迟是这个项目的历史重灾区）；
3. 声音**不能闷**（EAPO 是否真的挂到花再、插件是否真在跑，都要用数据证明）。

---

## 1. 代码地图（`src/`，按职责分组）

| 文件 | 行数 | 职责 |
|---|---|---|
| `Program.cs` | ~800 | 入口、单实例互斥体、全部命令行开关、`--extract-only`（安装包自检） |
| `MainForm.cs` | 642 | 主窗体、9 个标签页装配、启动流程、开机把默认设备还回 |
| `MainForm.Tuning.cs` | 1738 | 「调音」页：四链路、预设、输出锁 `OutputLockTick`、音频守护 `AudioGuardWork`、`SetGameMode`、`StartUiWatchdog` |
| `MainForm.Actions.cs` | 676 | 热键动作执行（`RunUserHotkey`）、`VerifySwitchSoon` |
| `MainForm.Items.cs` | 412 | 「热键项」列表（增删改、上下移、一键配对麦克风、执行选中） |
| `MainForm.Games.cs` | 770 | 「游戏」页：扫描、跟随、快照保存/还原、`RefreshProcSnapshot` 后台进程扫描 |
| `MainForm.Widget.cs` | 299 | 「小组件」页：位置/宽度/透明度/波浪/来源（内置 or 外部 FF） |
| `MainForm.Dlc.cs` | 321 | 「DLC」页：旋钮映射、歌词条、迷你面板 |
| `MainForm.Obs.cs` | 532 | OBS 热键桥：OBS WebSocket 客户端、自动回退热键、开机自启 |
| `MainForm.Settings.cs` | 343 | 「设置」页、开机自启、卸载按钮 |
| `MainForm.Tray.cs` | 340 | 托盘菜单、Toast 入口 |
| `MainForm.Edifier.cs` | 59 | 花再时钟同步调度（启动 3 分钟后首次，之后每 `@edifierHours` 一次） |
| `MainForm.FxUi.cs` | 250 | FxSound 面板 UI |
| `AudioEndpoints.cs` | 1140 | 三角色切设备、`IPolicyConfig`/`IPolicyConfigVista`、防漂移、外部切换（`--set-default-sta`）、`CoInitMta` |
| `Tuning.cs` | 731 | 四链路状态机、EAPO 配置生成、DSP 参数写入、预设模型 |
| `EqualizerApo.cs` | 287 | EAPO 安装/路径/Include 管理（会清理老 `HotkeysPro.txt`） |
| `FxSound.cs` | 1045 | FxSound 进程/预设/自启/守护 |
| `TaskbarWidget.cs` | 550 | 内置任务栏小组件（`UpdateLayeredWindow` 逐像素透明） |
| `LyricsWidget.cs` / `LyricStore.cs` / `MediaProbe.cs` | 305/224/158 | 歌词条 + LRC 解析 + SMTC 取歌 |
| `DlcController.cs` | 385 | 旋钮输入：25ms `GetAsyncKeyState` 轮询 + Raw Input（**不用低级钩子**） |
| `HotkeyUtil.cs` | 310 | `RegisterHotKey` 封装、冲突检测、`Dump()`/`Probe()` |
| `Uninstaller.cs` | 263 | 卸载器（Preview/Run/FinalDelete），清两套名字的残留 |
| `EdifierSync.cs` | 201 | 启动 TempoHub → 隐藏窗口 → 等同步 → 只杀自己启动的 PID |
| `Config.cs` | 421 | `audiomon3tr.txt` 解析/保存 |
| `Migration.cs` | 76 | 从 HotkeysPro 迁移配置/数据目录（只跑一次标记） |
| `Measure.cs` / `Sweep.cs` | 156/140 | 调音测量工具（见 §7） |
| `GameScanner.cs` / `GameProfile.cs` / `GameProfileDialog.cs` | 222/124/191 | Steam 库扫描、游戏配置 |
| `AudioVisualizer.cs` / `LitePanel.cs` / `WallpaperEngine.cs` | 187/231/91 | 电平条/迷你面板/壁纸引擎联动 |
| `ObsClient.cs` / `DesktopFreeze.cs` / `Toast.cs` / `TrayIcons.cs` / `EditItemDialog.cs` / `AppIcon.cs` / `Log.cs` / `Volume.cs` / `EapoCheck.cs` / `MainForm.SelfCheck.cs` | 435/245/157/172/455/61/48/26/85/49 | 其余支撑 |

**标签页顺序**：热键项 → FxSound → 调音 → 游戏 → DLC → 小组件 → 托盘 → 设置 → 说明。

---

## 2. 运行架构

### 2.1 启动顺序（`Program.Main`）

```
解析命令行（--tray / --set-default= / --measure / --uninstall … 命中就直接执行并退出）
  → 单实例互斥体 AudioMon3tr.SingleInstance.v1（已存在则激活旧窗口退出）
  → Migration.RunOnce()（复制老 %APPDATA%\HotkeysPro → AudioMon3tr，只跑一次）
  → Application.Run(new MainForm())
       加载配置 audiomon3tr.txt → 建 9 个标签页 → 挂热键（日志「挂载热键: 成功 N 条」）
       → StartOutputLock()（输出锁心跳）
       → StartAudioGuard()（音频守护）
       → StartUiWatchdog()（UI 卡顿探针）
       → StartEdifierSync()（可选）
       → 开机时把默认设备还回上次那台（避免开机被 FxSound/Steam 抢走）
```

### 2.2 线程规则（**违反就会卡鼠标**）

| 规则 | 说明 |
|---|---|
| UI 线程只做轻活 | 枚举设备可以（毫秒级），**起子进程、`WaitForExit`、`Thread.Sleep` 一律不行** |
| 切设备走后台 | `Task.Run(...)`；热键动作在 `Task.Run` 里跑（`MainForm.Items.cs` 的 `RunUserHotkey`） |
| 每个后台线程自己 CoInitialize | `AudioEndpoints.CoInitMta()`；否则 `MMDeviceEnumerator` 返回空列表（曾导致误报"目标设备不在列表里"） |
| 跨线程报告用 `Report()` | 内部 `InvokeRequired → BeginInvoke`，可以直接从后台线程调 |
| 不用低级输入钩子 | `WH_KEYBOARD_LL`/`WH_MOUSE_LL` 是全局的，UI 一阻塞全机输入卡死；DLC 已改 Raw Input + 轮询 |

### 2.3 UI 卡顿探针

`MainForm.Tuning.cs` 的 `StartUiWatchdog()`：120ms `System.Windows.Forms.Timer`，发现两次触发间隔 ≥180ms 就写日志：

```
UI 卡顿 343ms（本程序消息循环被占住 → 这次卡顿可能是我们的）
```

**没有这行**说明卡顿不在我们进程里（去查 NVIDIA Overlay / Nahimic / Steam Overlay）。

---

## 3. 音频核心

### 3.1 切设备

- 三个角色一起设：console（默认）、multimedia、communications；`@micAllRoles=1` 时麦克风也三角色。
- `SetDefaultByNameRetry(name, flow, allRoles, attempts, gapMs)`：带重试 + **切后校验**（重新枚举，确认"切换后"== 目标）。
- 外部切换（`--set-default-sta` 子进程）参数**必须带引号**：`"--set-default=" + "\"" + name + "\""`；
  不加引号会被按空格拆成 4 个参数，子进程宽松匹配到"含扬声器的第一台设备"（Realtek/XIBERIA/Steam）然后**自报成功**。
- 子进程返回码 + `切换后:` 行双重校验，不一致就返回失败，日志：
  `子进程切换 失败: 扬声器 (花再 Halo PixelBar)（退出码 0，切换后=扬声器 (Realtek(R) Audio)，结果: 成功）`
- `SetByNameFast()`：热键路径用的无重试版本。

### 3.2 输出锁与音频守护

| 组件 | 周期 | 作用 |
|---|---|---|
| `OutputLockTick()` | 2s（UI 线程，只做 1 次枚举） | 发现默认设备漂移就后台切回 `@lastOutput`；`@lockOutput=1` 才启用 |
| `AudioGuardWork()` | 15s（后台） | 内置链路上，把被 FxSound 抢走的默认设备**还回**上次物理设备；游戏内只检查 FxSound |
| `VerifySwitchSoon()` | 3s 后 | 热键切完再确认一次，真被抢回来就报错；游戏模式跳过 |

游戏模式下（`SetGameMode(true)`）**暂停**：小组件、输出锁、切后校验、Toast —— 避免和游戏抢资源。

### 3.3 四条音频链路（「调音」页互斥按钮）

| # | 名称 | 实现 |
|---|---|---|
| ① | 内置 EQ | 程序算的 10 段 EQ → 生成 EAPO 配置 |
| ② | 内置官方 DSP（VST） | FxSound DSP 移植成 `fxdsp_vst.dll`，EAPO `VSTPlugin:` 挂载 |
| ③ | 外部 FxSound | 控制 FxSound 进程/预设（选中即启动，守护负责拉活） |
| ④ | 自由 VST | 用户指定 dll 链 |

**当前 ②**：`@tuneEngine=builtin`、`@fxDsp=1`、`@freeVst=0`。

> ⚠️ **EAPO 是按设备挂的**：`C:\Program Files\EqualizerAPO\config\AudioMon3tr.txt` 里只有花再那一段
> `Device: {GUID}` + `VSTPlugin: …fxdsp_vst.dll`，其它设备走 `Device: all` 空分支。
> **默认输出不在花再 → ② 完全不过链**，听到的是没处理的声音（历史"闷"的第一大原因）。

### 3.4 Equalizer APO 的两个坑（2026-11-17 血泪）

1. **双链叠加**：`config.txt` 同时 `Include: HotkeysPro.txt`（老的 13 段 EQ + ReaComp）和
   `Include: AudioMon3tr.txt`（新链路）→ 两套 EQ 串起来，声音又闷又怪。
   现在 `EqualizerApo.Write` 会自动删旧 Include，并把老文件改名 `.legacy-bak`。
2. **设备 GUID 变了，EAPO 没跟上**：USB 端点 GUID 从 `{f70f1bcd-6eb3-421d-9bca-955e81775a5e}` 变成
   `{7893fb18-13e3-4da7-b846-cb480cfac444}`，`HKLM\SOFTWARE\EqualizerAPO\Child APOs` 里还是老 GUID，
   设备的 FxProperties 里没有 EAPO 的 CLSID →
   **最稳的修法是静默重跑 EAPO 安装器**：`%APPDATA%\AudioMon3tr\EqualizerAPO-x64-1.4.2.exe /S`
   （它会重新挂载所有设备，并补回丢失的 `qt\platforms\qwindows.dll`；那个键 SYSTEM 独占，手改会被拒）。
   验证方法：临时写 `Preamp: -20 dB`，`--measure` 电平应从 -8.6 掉到 -28 左右。

### 3.5 `fxdsp_vst.dll`（VST2，FxSound DSP 的移植）

| 项 | 值 |
|---|---|
| 源码 | `tools\fxsound-dsp\fxdsp_vst.cpp` + `fxdsp.def`；静态库来自 `dsp\DfxDsp.vcxproj`、`audiopassthru\audiopassthru.vcxproj` |
| 构建 | VS2022 Build Tools：`msbuild dsp\DfxDsp.vcxproj /p:Configuration=Release /p:Platform=x64`（先编静态库）→ `cl /LD /MT /utf-8 /std:c++17` 编壳并链接 |
| 产物 | `C:\Program Files\EqualizerAPO\VSTPlugins\fxdsp_vst.dll`（约 447 KB），仓库备份在 `F:\DSH\workpace\fxdsp_build` |
| 参数文件 | `C:\ProgramData\AudioMon3tr\fxdsp-params.txt`（**同时**写老路径 `…\HotkeysPro\…`，因为 dll 里硬编码过；另设机器级环境变量 `FX_DSP_PARAMS` 指新路径） |
| 心跳日志 | `C:\Users\Public\fxdsp-vst.log`：`rmsIn / rmsOut / gain / fx=五个效果量`，用来证明插件真在跑 |
| 重点 | 采样率 **钳到 ≥44100**（低于此 13 kHz 会被切到 -30 dB，Nyquist 不够）；效果量 UI 值要先 ×10 再写文件 |

### 3.6 当前预设 demo7（用户认可的曲线）

| Hz | 62.5 | 115 | 250 | 450 | 630 | 1250 | 2700 | 5300 | 7500 | 13000 |
|---|---|---|---|---|---|---|---|---|---|---|
| dB | -4 | -3.5 | -2.5 | -0.5 | +0.5 | +1.5 | +3 | +1.5 | +0.5 | -1 |

`Preamp -3 dB`、`MainVol +1.3 dB`（补插件内部 -1.3 dB）、五个效果量全 0。
绑定在热键项「花再音响输出」的 `FxPreset=demo7`。

---

## 4. 功能面速览

| 功能 | 要点 |
|---|---|
| **热键** | `RegisterHotKey` 全局热键；冲突时日志告警并尝试回退；每个热键项 = 输出设备/麦克风/预设/链路的组合动作 |
| **游戏跟随** | 扫 Steam 库（`GameScanner`）；游戏启动自动套配置、退出还原快照；进程扫描在后台 `RefreshProcSnapshot`，**不在 UI 线程扫** |
| **DLC 旋钮** | 25ms 轮询 `GetAsyncKeyState` + Raw Input（`RIDEV_INPUTSINK`），**永不拦截**输入；支持滚轮/左键拖拽/右键 |
| **小组件** | 两套：内置（`@tbSource=0`，逐像素 alpha，文字必须 `AntiAliasGridFit`，1px 暗色阴影）与外部 FluentFlyout（`@tbSource=1`）；同时开会互相收掉 |
| **OBS 桥** | WebSocket 控制 OBS；热键被占用自动回退到 `Ctrl+Alt+F9`（日志有说明）；开机自启走**启动文件夹 .lnk**（必须带 WorkingDirectory，否则 OBS 报 `locale/en-US.ini` 找不到） |
| **花再时钟** | 屏上时间只能由 EDIFIER TempoHub 连设备时下发；`EdifierSync` 最小化启动它 → 隐藏所有窗口 → 后台常驻，每 `@edifierHours`（默认 4）小时静默重启一次重新下发；检测到 TempoHub 有可见窗口（用户自己在用）就跳过；只杀自己启动的 PID |
| **迁移** | `Migration.RunOnce()`：老 `%APPDATA%\HotkeysPro`、`%ProgramData%\HotkeysPro` 复制到新名字；配置找同级/上级目录的老 `hotkeyspro.txt` |
| **卸载** | `Uninstaller.cs`，三个入口见 §7；清两套名字的自启/快捷方式/卸载登记/EAPO 链路文件/老目录，`--purge` 连用户数据一起删 |

---

## 5. 配置与数据

### 5.1 配置文件

`<程序目录>\audiomon3tr.txt`，UTF-8 **带 BOM**，**每行必须 `# @key=value`**（不写 `#` 会被静默丢弃，历史大坑）。
改完必须重启程序。

主要键（默认值见 `Config.cs`）：

```
@lockOutput=1                 锁定默认输出，漂移自动切回
@fallbackOutput=…             目标设备不在时回退到谁
@lastOutput=…                 上次的输出设备
@tuneEngine=builtin           链路：builtin / fxdsp / fxsound / freevst
@fxDsp=1                      ② 内置官方 DSP 开关
@fxPreset=demo7               当前预设
@micAllRoles=1                麦克风也设三个角色
@obsEnabled/@obsHotkey/@obsKeepAlive   OBS 桥
@edifierSync/@edifierExe/@edifierHours 花再时钟（0/1、exe 路径、间隔小时）
@tbSource=0/1                 小组件来源：内置 / 外部 FluentFlyout
@tbPos/@tbWidth/@tbOpacity/@tbOnTaskbar/@taskbarIcon/…   小组件外观
@startMinimized=1             开机最小化到托盘
```

### 5.2 运行时文件

| 路径 | 内容 |
|---|---|
| `<程序目录>\audiomon3tr.txt` | 配置 |
| `<程序目录>\AudioMon3tr.log` | 运行日志（排障第一入口） |
| `<程序目录>\games.txt` | 已跟随游戏列表 |
| `<程序目录>\AudioMon3tr.cli.txt` | 最近一次命令行输出 |
| `%APPDATA%\AudioMon3tr\` | 用户数据（EAPO 安装器缓存、预设、歌词） |
| `C:\ProgramData\AudioMon3tr\` | `fxdsp-params.txt`、共享数据 |
| `C:\Program Files\EqualizerAPO\config\AudioMon3tr.txt` | EAPO 链路文件（Device + VSTPlugin） |
| `C:\Program Files\EqualizerAPO\VSTPlugins\fxdsp_vst.dll` | VST 插件 |

---

## 6. 构建 / 部署 / 打包 / 签名

### 6.1 一键（推荐）

```powershell
cd F:\DSH\workpace\HotkeysPro-src
powershell -NoProfile -ExecutionPolicy Bypass -File installer\build.ps1
```

六步：① 自包含发布主程序 → ② 收载荷（主程序 / 两个 VST 插件 / EAPO 安装器 / FluentFlyout 整目录 / FxSound 安装器 / install.ps1）→ ③ 打 payload.zip → ④ 编自制向导（内嵌 zip）→ ④.4 签主程序 → ④.5 编 Inno 包 → ④.6 签两个包 → ⑤ 自检（`--extract-only` 解包校验）。

### 6.2 只编主程序

```powershell
$env:NUGET_PACKAGES='F:/DSH/workpace/.nuget'
$env:DOTNET_CLI_HOME='F:/DSH/workpace/.dotnethome'
dotnet publish src\AudioMon3tr.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:DebugType=none -p:UseSharedCompilation=false -o release
```

### 6.3 部署到用户那份

```powershell
$dst = 'F:\自制切音频\AudioMon3tr'
Stop-Process -Name AudioMon3tr -Force -EA SilentlyContinue
Start-Sleep -Seconds 3
Copy-Item .\release\AudioMon3tr.exe "$dst\AudioMon3tr.exe" -Force
Start-Process "$dst\AudioMon3tr.exe" -ArgumentList '--tray' -WorkingDirectory $dst
```

部署后**必须比对 md5**：`md5sum release/AudioMon3tr.exe "/f/自制切音频/AudioMon3tr/AudioMon3tr.exe"`。

### 6.4 签名

```powershell
powershell -File installer\sign.ps1 -Files @('release\AudioMon3tr.exe')
```

- 证书：`installer\certs\AudioMon3tr-CodeSign.pfx`（口令 `AudioMon3tr-2026`，自签 5 年，**不入库**）
- signtool：`C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe`
- 时间戳：`http://timestamp.digicert.com`
- 自签名只在**导入过该证书**的机器上不报警（已导入 LocalMachine\Root 与 TrustedPublisher）；
  要给所有人用不报警，需要买 OV/EV 证书或 Azure Trusted Signing / SignPath。

### 6.5 Inno 编译（单独）

```
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\inno\AudioMon3tr.iss
→ installer\out\AudioMon3tr-Setup-Inno.exe
```

### 6.6 PowerShell 脚本的编码坑

仓库里所有 `.ps1` **必须是 UTF-8 带 BOM**。PowerShell 5.1 会把无 BOM 的当 GBK 读，
中文字符串变乱码后直接语法错误（`edit` 工具保存会去 BOM —— 改完 `.ps1` 记得补回来）。

---

## 7. 验收与自检

### 7.1 命令行

```
AudioMon3tr.exe --help                 用法
--list / --roles / --default           列出设备 / 三角色现状 / 当前默认
--set-default=设备名 / --set-mic=设备名 / --set-output=设备名
--volume / --volume-up / --volume-down / --volume-set=百分比
--unify                                统一三个角色
--fx / --fx-on / --fx-off / --fx-toggle / --fx-preset=名 / --fx-effects=…
--tray-list / --tray-show / --tray-hide
--games / --games-scan / --suggest
--wall=路径
--tuning                              链路状态
--obs                                  OBS 状态
--selftest                            自检（配置/设备/EAPO/插件）
--measure=秒 [--dev=花再]              双音测电平（100Hz + 8kHz）
--sweep [--dev=花再]                   按预设 10 个频点扫频，报相对 1kHz
--sync-edifier[=秒]                    手动同步花再时钟（默认等 20s）
--uninstall                           交互式卸载
--uninstall-silent                    静默卸载（设置页按钮用，无对话框）
--cleanup-only                        只清残留不删自己（给安装包卸载器调）
--uninstall-final <目录>               自删除收尾
```

### 7.2 日志健康标准

```
挂载热键: 成功 11 条
启动链路: 内置官方 DSP（VST）(tuneEngine=builtin, fxDsp=1, freeVst=0)
任务栏媒体控件: 外部 FluentFlyout 模式
花再时钟: 已启用（后台静默常驻，每 4 小时静默重启一次以重新下发时间；手动同步在托盘菜单）
```

异常指纹：

| 日志 | 含义 |
|---|---|
| `UI 卡顿 Xms（本程序消息循环被占住…）` | UI 线程被阻塞，要查我们的代码 |
| `子进程切换 失败: …（退出码 0，切换后=…）` | 切设备假成功 |
| `目标「…」不在设备列表里` | 后台线程没 CoInitialize 或设备被禁用 |
| `OBS 热键自动改用 Ctrl+Alt+F9` | 原热键被占用（正常回退，不是故障） |

### 7.3 音频链路是否真的生效

```powershell
# 1) 花再当前 GUID
Get-PnpDevice -Class AudioEndpoint | Where-Object FriendlyName -like '*花再*' | Select InstanceId
# 2) EAPO 注册了哪些设备
reg query "HKLM\SOFTWARE\EqualizerAPO\Child APOs"
# 3) 设备 FxProperties 有没有 EAPO 的 CLSID（{EACD2258-…} / {EC1CC9CE-…}）
# 4) 电平测试：--measure=2.4 前后对比，或临时加 Preamp: -20 dB 看掉不掉 20 dB
# 5) 插件心跳：C:\Users\Public\fxdsp-vst.log 里 fx= 五个值 + gain
```

---

## 8. 踩过的坑（按主题，别再踩）

| # | 坑 | 根因 → 修法 |
|---|---|---|
| 1 | 切音频弹"成功"但没切 | 参数按空格拆 → 加引号 + 切后校验（§3.1） |
| 2 | 默认设备每分钟被抢 | Steam Streaming Speakers（禁用设备 + 驱动 StartMode=Disabled）、XIBERIA Audio Center（exe 改名 .bak） |
| 3 | 鼠标卡 / 按键不回弹 / 顿一下闪现 | 全局低级钩子 + UI 线程干重活 → Raw Input + 轮询 + 全部后台化 |
| 4 | 声音闷（三个根因） | EAPO 双 Include 叠加、EAPO 没挂到花再（GUID 变）、VST 采样率太低（§3.4/3.5） |
| 5 | 插件"切预设没反应" | dll 硬编码参数路径 → 双写 + 环境变量 `FX_DSP_PARAMS` |
| 6 | OBS 报 `Failed to find locale/en-US.ini` | 自启缺工作目录 → 改启动文件夹 .lnk 带 WorkingDirectory |
| 7 | 配置改了不生效 | 必须 `# @key=value`；文件要 BOM；改完重启 |
| 8 | 后台线程枚举设备为空 | COM 没初始化 → `CoInitMta()` |
| 9 | 安装包重建后外置小组件丢了 | payload 被 `Remove-Item` 清掉后只拷了 exe+dll → build.ps1 用 robocopy 收整目录（必须含 coreclr.dll） |
| 10 | `.ps1` 改完报语法错 | 丢了 UTF-8 BOM（PowerShell 5.1 按 GBK 读） |
| 11 | 覆盖安装时"文件被占用" | 先 `Stop-Process` 再复制；Inno 用了 AppMutex + CloseApplications |
| 12 | 开机先清楚几秒再变闷 | FxSound 还在跑 → 先把默认设备挪走，再杀它，再确认，最后关它的自启 |

---

## 9. 已知问题 / 待办

| 优先级 | 项 | 状态 |
|---|---|---|
| 高 | 设置页「卸载本程序…」传 `--uninstall-silent`，但 CLI 没这个分支 | **已修并部署**（2026-11-24，`Program.cs` 新增该分支；新 exe md5 `6412DF59…`） |
| 中 | 日志里每分钟整点（:24）一次 `UI 卡顿 180–470ms` | 规律性，疑似某个 60s 定时器/托盘刷新在 UI 线程；需定位（先看 `MainForm.*` 里 60s 级 Timer） |
| 中 | 自签名证书只在本机受信 | 要走分发需换 OV/EV 或 Azure Trusted Signing |
| 低 | 两个安装包体积 319 MB / 178 MB | 自包含 .NET 运行时所致；瘦身版需要目标机装 .NET 10 Desktop Runtime（约 70 MB） |
| 低 | `HANDOVER.md` 仍是 11-04 的 HotkeysPro 版本 | 已被本文档取代，可考虑归档 |

---

## 10. 怎么并行开发（主干 + 从属 的协作契约）

这个项目适合"**一个主干 + 若干独立功能**"的结构，因为它的功能边界很清楚（见 §1 的模块表）。

### 10.1 角色

| 角色 | 负责 | 不该做 |
|---|---|---|
| **主干（Lead / 主程序会话）** | 主窗体与启动流程、`AudioEndpoints`、`Tuning`、`Config`、构建/签名/打包/部署、最终验收、合并与回归 | 不亲自去写边角功能，避免主线被搅乱 |
| **从属（功能会话 / 队友）** | 一个功能一个目录：小组件外观、歌词、OBS、游戏跟随、花再同步、托盘/Toast、安装包 UI、测量工具… | 不碰主干文件、不改 `Config` 键名、不自己打包发布 |

### 10.2 硬性规则（防止互相踩）

1. **写作用域不重叠**：每个任务在任务板上写清 `write_scopes`（如 `src/TaskbarWidget.cs`、`src/LyricsWidget.cs`）；
   主干文件（`MainForm.cs`、`Program.cs`、`Config.cs`、`Tuning.cs`、`AudioEndpoints.cs`）只由主干改。
2. **新功能尽量新增文件 + 一处注册**：`Foo.cs` + 在 `MainForm` 里一行装配；配置键由主干统一分配。
3. **接口先行**：从属需要主干能力时，先约定签名（方法名/参数/返回），主干实现，从属调用。
4. **从属不打包**：`installer\*` 与签名只由主干执行，避免两个进程同时写 `payload`/`out`。
5. **提交粒度**：一个功能一个 commit，消息写"现象 → 根因 → 修法"，方便回滚。
6. **验收门槛**（主干合并前必须过）：
   - `dotnet build` 0 警告 0 错误；
   - `--selftest` 通过；
   - 日志没有新增 `UI 卡顿` / 切设备失败；
   - 部署后 md5 一致、`--help` 能跑；
   - 涉及音频的改动要附 `--measure` / `--sweep` 数据。

### 10.3 给从属会话的环境说明（每个新会话开场就贴这段）

```
项目：AudioMon3tr 音频管家（C# .NET 10 WinForms）
源码：F:\DSH\workpace\HotkeysPro-src
必读：F:\DSH\workpace\HotkeysPro-src\PROJECT-SUMMARY.md
部署：F:\自制切音频\AudioMon3tr\（日志 AudioMon3tr.log，配置 audiomon3tr.txt）
构建：powershell -File installer\build.ps1（只编主程序见 §6.2）
禁止：改 MainForm.cs / Program.cs / Config.cs / Tuning.cs / AudioEndpoints.cs（主干保留）
      不自己打包、不改安装目录里的运行中程序
要求：结论要有证据（日志行、md5、测量数字）；改 .ps1 记得保留 UTF-8 BOM
```

### 10.4 典型拆分（可以直接照抄成任务）

| 任务 | 写作用域 | 依赖 |
|---|---|---|
| 小组件新皮肤/圆角/字体 | `src/TaskbarWidget.cs`、`src/MainForm.Widget.cs` | 无 |
| 歌词源增强（网易云/QQ 音乐） | `src/LyricStore.cs`、`src/LyricsWidget.cs` | 无 |
| OBS 场景联动 | `src/ObsClient.cs`、`src/MainForm.Obs.cs` | 无 |
| 新游戏平台扫描（Epic/Xbox） | `src/GameScanner.cs` | 主干给接口 |
| 托盘菜单重构 | `src/MainForm.Tray.cs`、`src/TrayIcons.cs` | 无 |
| 测量工具加瀑布图 | `src/Measure.cs`、`src/Sweep.cs` | 无 |
| 安装包文案/多语言 | `installer\inno\*`、`installer\Setup\*` | 主干打包 |

---

## 11. 新会话开场模板

**接主干**：

> 读 `F:\DSH\workpace\HotkeysPro-src\PROJECT-SUMMARY.md`，接手主干。先跑 §7.2 的日志健康检查，再报告当前状态。

**接功能**（在 §10.3 那段后面加一行）：

> 你的任务：<功能描述>。只改 <文件清单>，改完编译通过、给出验证证据，不要打包。

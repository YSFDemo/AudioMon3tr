# HotkeysPro 交接文档（2026-11-04，**已过期**）

> ⚠️ 本文档写于项目还叫 HotkeysPro 的时候，很多路径/名字已变。
> **现行基线请看 [`PROJECT-SUMMARY.md`](PROJECT-SUMMARY.md)**（2026-11-24，AudioMon3tr）；
> 本文只作历史参考。

> **新会话第一句就说这句**：
> 「读 `F:\DSH\workpace\HotkeysPro\HANDOVER.md`，接手继续。」
>
> 这份文档是唯一入口：代码在哪、怎么编、怎么部署、哪里踩雷、还有什么没做完。
> 旧记录归档在 `HANDOVER-2026-10-26.md`（AHK 迁移阶段），只在追历史时翻。
> 仓库：`F:\DSH\workpace\HotkeysPro\`　分支：`feat-fluent-widget`（最新提交看 `git log -1`）

---

## 0. 30 秒自检（新会话先跑这四条）

| 看什么 | 命令 | 2026-11-04 18:51 的实测值 |
|---|---|---|
| 进程在不在 | `Get-Process HotkeysPro,FluentFlyout` | HotkeysPro 在跑（18:51 重启）；FluentFlyout **不在**（已切回内置小组件） |
| 跑的是不是最新构建 | `md5sum release/HotkeysPro.exe "F:/自制切音频/HotkeysPro/HotkeysPro.exe"` | 两边一致（只比 md5，别只看时间） |
| 现在哪条链路 | 日志尾部找 `启动链路:` | `内置官方 DSP（VST）(tuneEngine=builtin, fxDsp=1, freeVst=0)` = **②** |
| 小组件谁在显示 | 日志尾部找 `任务栏媒体控件:` | `任务栏媒体控件: 开`（`@tbSource=0` = 内置那套，背景全透明） |

```bash
tail -40 "/f/自制切音频/HotkeysPro/HotkeysPro.log"
```

> 日志健康的标准（这次就是）：`挂载热键: 成功 11 条`、`启动链路: 内置官方 DSP（VST）`、
> `任务栏媒体控件: 开`；OBS 那行现在是 `OBS 热键自动改用 Ctrl+Alt+F9（原 Alt+F9 被占用…）`，
> 不再是失败告警（见 §11）。

---

## 0.1 一句话现状

Windows 音频管家（C#/.NET 10 WinForms 单文件）+ 自研安装包。
四条音频链路（含 FxSound DSP 移植成 VST2）、热键切设备、游戏跟随、DLC 旋钮接管、
任务栏歌词条、FxSound 风格迷你面板、**任务栏媒体小组件（两套：内置逐像素透明 / 外部 FluentFlyout）**。
安装包 **60.4 MB**，已内置 Equalizer APO + VST 插件 + **打过补丁的 FluentFlyout 本体**。

**当前用法**：链路走 ②；任务栏小组件走**外部 FluentFlyout**（`@tbSource=1`，内置那套不显示）。

---

## 1. 仓库与分支

| 项 | 值 |
|---|---|
| 当前分支 | `feat-fluent-widget` @ `32776e7`（HEAD 是文档提交） |
| `main` | `03157a0`（落后当前分支很多，别急着合） |
| 其它分支 | `feat-lyrics-widget`、`feat-tuning-panel`、`good-2026-10-29` |

```
32776e7 docs: 写 2026-11-04 交接文档，旧的归档为 HANDOVER-2026-10-26.md
7f8dfc3 feat(widget): 内置小组件加透明度/自定义位置像素，FluentFlyout 打进安装包
ae815e2 docs(tools): 记录 FluentFlyout 本地补丁
d4866ac fix(widget): 右贴靠改成紧贴系统托盘左边
f367ebf feat(widget): 新增「小组件」设置页
81eff3a feat(widget): 任务栏小组件重写（逐像素透明）
3d7f932 revert(widget): 回退到可见可用版本，潜入任务栏实验撤下
```

**回滚点**：小组件出问题就 `git checkout 3d7f932 -- src/TaskbarWidget.cs`
（那是"浮在任务栏上方但能显示"的稳定版）。

---

## 2. 关键路径

### 部署位置（用户实际在用的）

```
F:\自制切音频\HotkeysPro\
├── HotkeysPro.exe            主程序（= release\HotkeysPro.exe，md5 一致）
├── hotkeyspro.txt            配置（和 exe 同目录，UTF-8 BOM）
├── HotkeysPro.log            运行日志（排查问题第一站）
├── HotkeysPro.cli.txt        `--xxx` 命令行诊断的落盘副本（每次调用覆盖）
├── games.txt                 扫到的游戏
└── HotkeysPro.exe.bak-*      旧版本备份
```

### 配置与数据

| 内容 | 路径 |
|---|---|
| 主配置 | `F:\自制切音频\HotkeysPro\hotkeyspro.txt` |
| 调音预设 | `%APPDATA%\HotkeysPro\tuning.txt` |
| DSP 实时参数 | `C:\ProgramData\HotkeysPro\fxdsp-params.txt` |
| EAPO 链（含 `Device:` 归属） | `C:\Program Files\EqualizerAPO\config\HotkeysPro.txt` |
| EAPO 主入口 | `C:\Program Files\EqualizerAPO\config\config.txt`（就一行 `Include: HotkeysPro.txt`） |
| DSP 插件 | `C:\Program Files\EqualizerAPO\VSTPlugins\fxdsp_vst.dll` |
| 歌词缓存 | `%APPDATA%\HotkeysPro\lyrics\` |
| **新机器装完的默认位置** | `%LOCALAPPDATA%\Programs\HotkeysPro`（`install.ps1 -InstallDir` 可改） |

### 外部组件

| 组件 | 路径 |
|---|---|
| FluentFlyout（改过的） | `F:\任务栏切歌\FluentFlyout.exe`（+ `FluentFlyout.dll` 一起换） |
| 它的原版备份 | `F:\任务栏切歌\_原始备份_20261104_013216\` |
| 它的源码 | `F:\DSH\flu\FluentFlyout-master` |
| 补丁说明 | `tools\fluentflyout-patch\README.md` |

---

## 3. 构建命令

环境变量三条（每个新 shell 都要设）：

```powershell
$env:NUGET_PACKAGES='F:/DSH/workpace/.nuget'
$env:DOTNET_CLI_HOME='F:/DSH/workpace/.dotnethome'
$env:DOTNET_NOLOGO='1'
```

### ① 主程序（日常改代码就这一条）

```powershell
cd F:\DSH\workpace\HotkeysPro
dotnet publish src\HotkeysPro.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:DebugType=none -p:UseSharedCompilation=false -o release
```

部署（**必须先杀进程**，否则 `Device or resource busy`）：

```powershell
Get-Process HotkeysPro -EA SilentlyContinue | ForEach-Object { $_.Kill() }
Start-Sleep -Seconds 3
Copy-Item 'release\HotkeysPro.exe' 'F:\自制切音频\HotkeysPro\HotkeysPro.exe' -Force
Start-Process 'F:\自制切音频\HotkeysPro\HotkeysPro.exe' -ArgumentList '--tray' -WorkingDirectory 'F:\自制切音频\HotkeysPro'
```

> 先启动再拷贝会静默失败（文件被占用）。启动后再跑一次 `Start-Process` 只是"激活已有窗口"，
> 不是重启 —— 要真重启必须先 `Kill()`。

### ② FxSound DSP 插件

```powershell
powershell -ExecutionPolicy Bypass -File tools\fxsound-dsp\build-fxdsp.ps1
```

MinGW 在 `F:\Homework\system\MinGW-w64`；launcher 需要 `-municode`。

### ③ 安装包（一条命令搞定，2026-11-05 已改成标准安装向导）

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

产物 `installer\HotkeysPro-Setup.exe`（**169.7 MB**）。5 步：自包含发布主程序 → 收载荷 →
zip → **发布安装向导（payload.zip 当内嵌资源）** → `--extract-only` 解包自检。

向导本体是 `installer\Setup\`（WinForms，manifest 要管理员，自包含单文件）：

```
欢迎  →  安装选项（目录 / Equalizer APO / 开机自启 / 桌面快捷方式）  →  进度（实时显示 install.ps1 输出）  →  完成
```

- 装完写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\HotkeysPro` → 出现在「设置 → 应用」里；
- 本 exe 会复制成 `<安装目录>\Uninstall.exe`，带 `--uninstall` 运行就是卸载器
  （自己删文件/快捷方式/注册表，不弹 PowerShell 黑框；音频设置保留）；
- 安装动作仍然复用 `install.ps1`，所以 EAPO/VST/FluentFlyout 那些逻辑没变。

**三个必须知道的前提**：

- 旧的 `launcher.exe + payload.zip + HKPZ 尾巴` 拼装方式**已废弃**（`installer/launcher.cpp` 还在但 build.ps1 不用）。
- 体积取舍：向导自包含（不依赖机器上装没装 .NET）所以 169.7 MB；想瘦到 ~70 MB 就得 framework-dependent
  （目标机需要 .NET 10 Desktop Runtime）。
- `build.ps1` 把 `F:\自制切音频\HotkeysPro\hotkeyspro.txt` 和 `%APPDATA%\HotkeysPro\tuning.txt`
  **原样当出厂默认**打进去 —— 给别人装会把你的 11 条热键和你的设备名一起带过去。
- Equalizer APO 安装器要先在 `%APPDATA%\HotkeysPro\EqualizerAPO-x64-1.4.2.exe`（或仓库根）存在，
  否则只会 `Write-Warning`，出来的包装到干净机上没有 APO。

> 已验证：欢迎页/选项页截图正常、`--extract-only` 自检通过、`install.ps1 -InstallDir <测试目录> -SkipEapo -SkipAutostart -NoPrompt`
> 能完整产出 HotkeysPro.exe + 配置。**完整点「安装」那一步没在真机跑**（避免再装一份）。

---

## 4. 代码地图（`src\*.cs` 共 14,224 行）

```
src/
├── Program.cs                706  入口、单实例、--tray / --default / --roles 等命令行
├── MainForm.cs               617  主窗体、标签页装配、启动流程（含"开机默认设备还回"）
├── Config.cs                     hotkeyspro.txt 解析/保存（# @ 指令）
│
├── AudioEndpoints.cs        1036  三个角色切设备、防漂移、外部切换
├── Tuning.cs                 722  EAPO 配置生成、四链路、DSP 参数写入
├── EqualizerApo.cs               EAPO 安装/路径
├── FxSound.cs               1045  FxSound 原程序集成
├── AudioVisualizer.cs            WASAPI loopback + FFT（小组件波浪）
│
├── MainForm.Tuning.cs       1426  「调音」页：四链路按钮、预设、设备映射、音频守护
├── MainForm.Widget.cs            「小组件」页：位置/长度/透明度/波浪/来源
├── MainForm.Dlc.cs               「DLC」页：旋钮接管、歌词条、迷你面板
├── MainForm.Games.cs         691  「游戏」页：扫描、跟随后切设备
├── MainForm.Actions.cs       635  热键动作执行
├── MainForm.Items.cs         399  「热键项」列表
├── MainForm.Settings.cs / Tray.cs / Obs.cs   设置/托盘/OBS
│
├── TaskbarWidget.cs          503  任务栏媒体小组件（内置那套，逐像素透明）
├── LitePanel.cs                  FxSound 风格迷你面板
├── LyricsWidget.cs / LyricStore.cs / MediaProbe.cs   歌词条 + LRC + SMTC
├── DlcController.cs / DesktopFreeze.cs               旋钮状态机、冻结桌面
└── Log.cs / HotkeyUtil.cs / AppIcon.cs / EditItemDialog.cs / GameProfileDialog.cs
```

标签页顺序：`热键项 → FxSound → 调音 → 游戏 → DLC → 小组件 → 托盘 → 设置 → 说明`

---

## 5. 四条音频链路

| # | 名称 | 实现 |
|---|---|---|
| ① | 内置 EQ | 自己算的 EQ → EAPO |
| ② | 内置官方 DSP（VST） | FxSound DSP 移植成 `fxdsp_vst.dll`，EAPO 用 `VSTPlugin:` 挂 |
| ③ | 外部 FxSound | 控制 FxSound 进程/预设 |
| ④ | 自由 VST | 用户指定 dll 链 |

「调音」页四个平铺按钮互斥（全局默认），每台设备可挂自己的预设。

**当前 = ②**（`@tuneEngine=builtin` `@fxDsp=1` `@freeVst=0`）。

> ⚠️ **EAPO 是"按设备"挂的**：`C:\Program Files\EqualizerAPO\config\HotkeysPro.txt` 里只有一段
> `Device: {f70f1bcd-…-955e81775a5e}`（= **花再 Halo PixelBar**）下面跟 `VSTPlugin: …fxdsp_vst.dll`，
> 其余设备走 `Device: all` 的空白分支。
> **所以：默认输出不在花再时，② 的 VST 完全不过链**，听到的是未处理的声音。
> 内置模式下「调音」页的音频守护每 15 秒也会把被 FxSound 抢走的默认设备**还回上次那台物理设备**。

---

## 6. 任务栏小组件（现在有**两套**）

| | 内置那套 | 外部 FluentFlyout |
|---|---|---|
| 代码 | 本仓库 `src\TaskbarWidget.cs` | `F:\DSH\flu\FluentFlyout-master`（本地补丁版） |
| 开关 | `@tbSource=0` | `@tbSource=1` |
| 透明度/偏移/长度 | 全在「小组件」页 | 它自己的设置页 + 本程序写进它的 `@fluentExe` 路径 |
| 当前 | **在用**（日志 `任务栏媒体控件: 开`） | 进程没在跑 |

两套同时开只会叠出两条，切换时程序会把另一套收掉。

### 内置那套的实现要点

- 窗口：顶层 + `TopMost` + `WS_EX_LAYERED|TOOLWINDOW|NOACTIVATE`
- 透明：`UpdateLayeredWindow` 逐像素 alpha（32bpp ARGB 每帧推送）
- **文字必须用灰度抗锯齿 `TextRenderingHint.AntiAliasGridFit`**：`ClearTypeGridFit` 是给
  不透明底设计的，画在透明层上会算出红蓝彩边 + 半透明晕影，肉眼就是"字体糊成马赛克"
  （2026-11-04 截图放大 4 倍确认：每个字边缘都是红/蓝像素）。
- 文字带 1px 暗影（`Color.FromArgb(150,0,0,0)`，偏移 1,1）：背景全透明时白字压在亮壁纸上才读得清
- 定位：`FindWindowEx(Shell_TrayWnd, 0, "TrayNotifyWnd", 0)` → `x = trayLeft - Width - 6 - OffsetX`
- 层级：每 900ms `SetWindowPos(HWND_TOPMOST)` 抢一次
- 布局：`[封面 36px][标题(省略号)][⏮⏸⏭][音频波浪]`
- 波浪：18 根柱、45ms/帧、峰值保持（衰减 0.82）
- 交互：按钮走 SMTC；滚轮调音量；空白处拖动

### 设置项（「小组件」页）

| 控件 | 键 | 说明 |
|---|---|---|
| 启用 | `@taskbarWidget` | 总开关 |
| 任务栏位置 | `@tbPos` | 0=左 1=中 2=右 |
| 自定义位置 | `@tbOffsetX` | **相对托盘左边界**，正=往左 |
| 透明度 | `@tbOpacity` | 10~100（`SourceConstantAlpha`） |
| 自定义长度 | `@tbFixedWidth` / `@tbWidth` | 200~900（不勾=420） |
| **背景** | **`@tbBlur`** | **不勾 = 完全透明（默认）= 不画任何底色**；勾了才有一层 as 38 的圆角深色底 |
| 控制按钮 | `@tbControls` / `@tbControlsRight` | |
| 音频波浪 | `@tbVisualizer` / `@tbWaveWidth` | 40~200 |
| 歌名滚动 | `@tbScrolling` | 不勾=省略号 |
| 静默隐藏 / 暂停变暗 | `@tbHideWhenIdle` / `@tbPauseOverlay` | |
| **来源** | **`@tbSource`** | **0=内置 1=外部 FluentFlyout（当前=0）** |
| 它的路径 | `@fluentExe` | 安装时写入 `F:\任务栏切歌\FluentFlyout.exe` |

> 「背景」这个勾两个页面都有：**「小组件」页**（新）和 **「DLC」页**那句"背景底（不勾=全透明）"，
> 改的是同一个 `@tbBlur`。

---

## 7. FluentFlyout 补丁

源码 `F:\DSH\flu\FluentFlyout-master`，改 3 个文件：

1. `ViewModels/UserSettings.cs` — 加 `TaskbarWidgetCustomOffset` + `TaskbarWidgetCustomOffsetText`
2. `Windows/TaskbarWindow.xaml.cs` — 托盘间距 `-6`→`-2`；末尾叠加自定义偏移
3. `Pages/TaskbarWidgetPage.xaml` — 位置下拉框右边加 px 输入框

```powershell
cd F:\DSH\flu\FluentFlyout-master\FluentFlyoutWPF
dotnet build FluentFlyout.csproj -c Release
$src='F:\DSH\flu\FluentFlyout-master\FluentFlyoutWPF\bin\Release\net10.0-windows10.0.22000.0'
Get-Process FluentFlyout -EA SilentlyContinue | ForEach-Object { $_.Kill() }
Copy-Item "$src\FluentFlyout.exe","$src\FluentFlyout.dll" 'F:\任务栏切歌\' -Force
Start-Process 'F:\任务栏切歌\FluentFlyout.exe'
```

> 只换 exe 不换 dll（或反过来）会起不来 —— 两个一起复制。
> 改之前原版已备份在 `F:\任务栏切歌\_原始备份_20261104_013216\`（2026-11-04 01:32 打的包）。

---

## 8. 安装包内容

```
HotkeysPro-Setup.exe  60.4 MB (63,352,939 B)
├── launcher.exe (193 KB，MinGW 原生，用系统 tar.exe 解包 → ShellExecute "runas")
└── payload.zip (60.2 MB)
    ├── HotkeysPro.exe                自包含单文件（133.9 MB 解压后）
    ├── install.ps1 / uninstall.ps1
    ├── FluentFlyout/{exe,dll}        改过的版本
    ├── EqualizerAPO-x64-1.4.2.exe
    ├── plugins/{fxdsp_vst.dll, reacomp-standalone.dll}
    └── defaults/{hotkeyspro.txt, tuning.txt}   ← 从作者机拷的活配置
```

`install.ps1` 参数：`-InstallDir` `-SkipEapo` `-SkipAutostart` `-NoPrompt`。
流程：复制 → 装 EAPO（轮询 ≤150s）→ 拷 VST → 装 FluentFlyout 并写 `# @fluentExe=` → 写自启 → 启动。
默认装到 `%LOCALAPPDATA%\Programs\HotkeysPro`，**不是** `F:\自制切音频\HotkeysPro`（那是作者机手工部署）。

---

## 8.5 Equalizer APO 的设备挂载（2026-11-17 血泪）

**症状**：链路文件写得再好，声音一点变化都没有；`audiodg.exe` 里只加载了 `EqualizerAPO.dll`（给别的设备的），
**没有 `fxdsp_vst.dll`**；`C:\Users\Public\fxdsp-vst.log` 一直没有心跳；改参数测出来的曲线纹丝不动。

**原因**：花再是 USB 设备，**端点 GUID 会变**（重新枚举/驱动重装）：老的是 `{f70f1bcd-6eb3-421d-9bca-955e81775a5e}`，
现在是 `{7893fb18-13e3-4da7-b846-cb480cfac444}`。Equalizer APO 的注册还挂在老 GUID 上，
新端点的 `FxProperties` 里没有 EAPO 的 CLSID → **APO 压根没装到这个设备上**。

**判定方法**（30 秒）：

```powershell
# 1) 设备当前 GUID
.\release\AudioMon3tr.exe --roles          # 输出里带 {……}
# 2) EAPO 注册过哪些设备
(Get-ChildItem 'HKLM:\SOFTWARE\EqualizerAPO\Child APOs').PSChildName
# 3) 设备 FxProperties 里有没有 EAPO 的两个 CLSID
$p='HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{当前GUID}\FxProperties'
(Get-Item $p).Property | ? { $_ -match 'd04e05a6' } | % { "$_ = " + (Get-ItemProperty $p -Name $_).$_ }
# 应该看到 {EACD2258-FCAC-4FF4-B36D-419E924A6D79} 和 {EC1CC9CE-FAED-4822-828A-82A81A6F018F}
```

**修复**：重跑 EAPO 安装器（静默）就会给所有设备重新挂 APO：

```powershell
Start-Process "$env:APPDATA\HotkeysPro\EqualizerAPO-x64-1.4.2.exe" -ArgumentList '/S' -Wait
```

**注意**：
- `MMDevices\...\FxProperties` 这个键 **SYSTEM 独占**，管理员直接写也会被拒（`reg add` / `TakeOwnership` 都不行），
  别浪费时间硬改，直接重跑安装器。
- 安装器会把 **Qt 插件**（`qt\platforms\qwindows.dll`）也补回来；这台机器之前这个文件丢了，
  导致 EAPO 的 `Configurator.exe` / `DeviceSelector.exe` 一启动报 "no Qt platform plugin" ——
  **这就是"想手动勾设备却打不开"的原因**。
- 验证真生效：写一条 `Preamp: -20 dB` 的测试链，用 `--measure` 看电平是否正好掉 20 dB
  （实测 −8.6 → −28.4 dBFS 才算通）。

## 8.6 调音测量工具（2026-11-17 新增）

```
AudioMon3tr.exe --measure=2.4 --dev=花再    # 100Hz/8kHz 双音，报 RMS 与高低频差
AudioMon3tr.exe --sweep --dev=花再          # 按预设 10 个频点逐个播放，报每个频点相对 1kHz 的响应
```

两者都**从物理设备抓 loopback**（捕获的是送进设备的数字信号，不含房间声学），
用途是验证"我们的 DSP 到底做了什么"。
`--sweep` 用滑动窗取最大值，10 个音轮流播放即可自动对齐。

**demo7**（2026-11-17，用户认可）：62.5 −4 / 115 −3.5 / 250 −2.5 / 450 −0.5 / 630 +0.5 /
1250 +1.5 / 2700 +3 / 5300 +1.5 / 7500 +0.5 / 13000 −1，Preamp −3，效果量全 0（不加引擎低音）。
实测曲线：低频 −6.6 dB、2.7 kHz +2.6 dB。

## 9. 踩过的坑（别再踩）

### 配置文件的三个硬规矩

1. **指令行的 `#` 不是注释，是格式的一部分**。`Config.Save` 每条都写成 `# @key=value`，
   `Config.Load` **只**认以 `#` 开头的行里的 `@`。
2. 所以手写 `@tbSource=0`（不带 `# `）**会被当成数据行静默丢掉**——不报错、不生效，最坑。
   正确写法：`# @tbSource=0`。
3. 文件编码 UTF-8 **带 BOM**（`new UTF8Encoding(true)`）。记事本改不会坏，PowerShell 5.1
   脚本另存则必须留 BOM（否则按 GBK 解析中文报错）。手工改完配置要**重启程序**才重新读。

### FxSound DSP

| 现象 | 原因 | 解法 |
|---|---|---|
| audiodg 挂死 | `processAudio` < 480 帧 | 分块 **512 帧** |
| audiodg 挂死 | `setEffectValue(Ambience,>0)` | **强制 ambience=0** |
| 退出卡死 | `DfxDsp` 析构死锁 | **进程级单例，永不析构** |
| 挂死 | `loadPreset` 做文件 IO | 不用它，直接 `setEffectValue` |

### 透明与层级

- `TransparencyKey` + 抗锯齿文字 → **品红边缘**，不能用
- `SetParent(Shell_TrayWnd)` + `WS_CHILD` → 被 Explorer 天气/托盘内容盖住
- **图层窗口上的文字只能用灰度抗锯齿**（`AntiAliasGridFit`）：`ClearTypeGridFit` 会出红蓝彩边
  （放大看每个字边缘都是红/蓝像素），用户原话"字体糊成马赛克"
- 正解：`UpdateLayeredWindow` + 定期 `HWND_TOPMOST`

### 日志 / 弹窗为什么会"乱填"（2026-11-04 修）

用户看到弹窗写 `麦克风 → 麦克风 (花再)` 但系统里并不是它，于是问"日志乱填的？"。真相分两半：

1. **麦克风那条以前确实是假的**：`--set-mic` 分支（`Program.cs`）只打印"已生效/没生效"，
   **从不设置 `Environment.ExitCode`** → 父进程 `TryExternalSwitch` 只看退出码 → 永远记成功。
   现在子进程会打印 `结果: 成功/失败` 并设退出码，父进程日志还带 `切换后=<子进程读回的真名>`。
2. **输出那条不是编的**：20:24:13 的子进程核对了三个角色才报"结果: 成功"；但 20:25:48
   用 `--default` 实测已经是 `耳机扬声器 (XIBERIA S21 MAX)`，中间 95 秒没有任何本程序日志
   —— 是**外部**改的（Windows 默认设备策略 / USB 耳机重新激活 / Nahimic 这类中间件都干得出来）。

所以现在加了两个"留证据"的探针（都只写日志，不抢设备）：

- 切完 **3 秒**用子进程复核：`⚠ 切到「X」3 秒后，默认输出变成「Y」（不是本程序切的）`
- 音频守护每 **15 秒**比对一次：`⚠ 默认输出被外部改掉：「X」→「Y」`

> 排查这类问题的正确顺序：先在这些 ⚠ 行里看**时间点**，再对照同一秒 Windows 事件/设备插拔，
> 别再从弹窗文案猜。

### DLC 旋钮接管：已彻底去掉全局钩子（2026-11-05 重构）

老实现：`WH_KEYBOARD_LL` 常驻 + 接管期间 `WH_MOUSE_LL`。系统级钩子的回调必须回到本进程 UI 线程，
UI 一忙（音频枚举/起子进程）就拖住全机输入 → **"鼠标划不动、按键下压没有回弹、顿一秒再跳到新位置"**；
鼠标钩子还会吞左键/滚轮，松手顺序一乱就卡键。

新实现（`src/DlcController.cs` 已重写）：

| 功能 | 老做法 | 新做法 |
|---|---|---|
| 按住热键判定 | 键盘钩子 | **25ms 轮询 `GetAsyncKeyState`**（纯读） |
| 滚轮调速 | 鼠标钩子拦截 | **Raw Input（RIDEV_INPUTSINK）只监听** |
| 左键拖动微调 | 钩子吞左键 + 读绝对坐标 | Raw Input 的相对位移 `lLastY` |
| 右键退出 | 钩子拦截 | Raw Input 的 button flags |
| 吞掉单键字符 | 是（吞掉再补发） | **不再吞**（按住时会照常输入该字符） |

验证方式（不需要真的握住旋钮）：用 `keybd_event` 注入 `` ` `` 按住 800ms + `mouse_event` 滚轮，日志应出现
`DLC: 接管开始，音量=56%` → 音量变成 60% → `DLC: 接管结束，音量=60%`。

> 还剩一处 `WH_MOUSE_LL`：`LyricsWidget.WheelHook`（歌词条上滚轮调音量），**只在歌词条打开时才装**，
> 默认 `@lyricsWidget=0` 所以不生效。要用歌词条时把它也改成 Raw Input 即可。

### 游戏里"每隔几秒卡一下、鼠标丢一下"（2026-11-04 处理）

用户报：打 CS2 时每隔几秒鼠标不动、画面锁一下，再跳到新位置。怀疑对象是本程序的周期性动作
（小组件 40ms 重绘 / 900ms 抢 `HWND_TOPMOST` / 1.2s 媒体轮询 / 15s 守护 / 2s 输出锁定 / 切后 3s 复核子进程），
以及"默认设备每 2 秒被抢来抢去"（每次设备切换都让游戏卡一下）。

处理：新增**游戏模式**（`MainForm.SetGameMode`，`GameTimer_Tick` 每 2 秒判定一次）——
只要有配置里的游戏在跑，就 `_tbWidget.SetSuspended(true)` 停掉重绘/抢顶层/媒体轮询，
并让 `OutputLockTick` 和 `VerifySwitchSoon` 直接返回；退出游戏立刻恢复。日志会写：

```
游戏模式: 暂停小组件 / 输出锁定 / 媒体轮询（退出游戏自动恢复）
游戏模式: 已恢复（小组件、输出锁定、媒体轮询重新上岗）
```

> 如果游戏里还卡，就看日志有没有 `输出锁定` / `子进程切换` 的时间戳和卡顿时间对得上 ——
> 对得上就是"设备被别人抢 + 我们抢回"造成的，对不上就不是本程序。

### 默认设备的两个"劫持者"（实测，都不是 Windows 干的）

| 谁 | 证据 |
|---|---|
| `XIBERIA Audio Center` | 自带配置 `F:\xiboliyaS21max\CPL\FactoryDefault.xml` 里明写 `Set speaker as default device`（`DefaultDeviceControl=1`，输出/通信/麦克风三处）；自启在 `HKLM\...\Run` 的 `{44B4586B-…}`，参数 `/h /d /i`（隐藏启动）。它活着时切花再 1 秒内被改成 XIBERIA |
| `Steam Streaming Speakers` | **最顽固的一个**：22:54 起每 **14 秒**把默认输出抢走一次，日志成串 `子进程切换 失败: 扬声器 (花再…)（切换后=扬声器 (Steam Streaming Speakers)…）`。Steam 远程同乐的虚拟声卡，由驱动 `SteamStreamingSpeakers` 提供 |

**处置（2026-11-04 22:56 已做）**：

```powershell
# XIBERIA：直接改名，Run 里那条自启就失效了（可随时改回）
Rename-Item 'F:\xiboliyaS21max\CPL\XIBERIA Audio Center XX.exe' 'XIBERIA Audio Center XX.exe.bak-20261104'
# Steam 串流声卡：设备禁用 + 驱动禁止启动（停止被驱动拒绝，重启后才彻底卸载）
Disable-PnpDevice -InstanceId 'SWD\MMDEVAPI\{0.0.0.00000000}.{7B8952AF-149B-45AB-835C-530991DA18DD}' -Confirm:$false
sc.exe config SteamStreamingSpeakers start= disabled
# 要用 Steam 远程同乐时改回来：
# sc.exe config SteamStreamingSpeakers start= demand
```

处置后实测：默认输出连续 2 分钟稳在花再，`⚠` 抢占记录为零。

对策：关 Steam 远程同乐 / 禁用该虚拟设备；`XIBERIA Audio Center` 别让它自启（声卡驱动不受影响，
没的只是它的控制台界面）。本程序这边用「设置 → 锁定输出」每 2 秒抢回（`@lockOutput=1`，游戏期间 10 秒一次）。

### 音频

- 三角色必须**逐个**设，只设 eConsole 会"虚空锁定"（Windows 设置里仍显示旧设备）
- 设完要校验（`RolesDrifted`），系统可能单独指走通信角色
- `IPolicyConfig` 会"报成功但没生效" → 程序自动退到 `IPolicyConfigVista` 重试（日志里能看到）
- 子进程加 `AllocConsole()` 会闪黑框 → 只在 `!Console.IsOutputRedirected` 时调

### 切设备：为什么以前按一下要等 2~4 秒（2026-11-04 已修）

**★ 最要命的 bug（23:38 定位、23:41 修复）**：`TryExternalSwitch` 拼命令行时**没给设备名加引号**：

```csharp
string arg = "--set-default=" + deviceName;      // 错
```

`ProcessStartInfo` 按空格切分参数，于是 `--set-default=扬声器 (花再 Halo PixelBar)` 被切成
`--set-default=扬声器` + `(花再` + `Halo` + `PixelBar)`；子进程拿"扬声器"做模糊匹配，命中
**第一个含"扬声器"的端点**（Realtek 扬声器 / 耳机扬声器(XIBERIA) 都可能），切到别的设备还自报
`结果: 成功`，父进程再拿它跟目标比对 → **永远显示"设置默认输出失败"**。日志指纹：

```
子进程切换 失败: 扬声器 (花再 Halo PixelBar)（退出码 0，切换后=扬声器 (Realtek(R) Audio)，结果: 成功）
```

修法：`"--set-default=" + "\"" + deviceName + "\""`。修完实测：故意把默认设备改成 Realtek，
**1 秒内**被锁定抢回花再，日志里没有"（这次没抢回来）"。

> 教训：凡是把**含空格的设备名**拼进命令行的地方都要加引号；`Value()` 会 Trim 掉引号，所以两端都不用改别的。

老代码：本进程一次不生效 → 8 次 × 400ms 重试 → 再起子进程，日志里就是三段：

```
执行 [花再音响输出] ...
IPolicyConfig 报成功但没生效，改用 IPolicyConfigVista 再试 [...]（此刻: 控制台=xxx}/<名字读不到> ...）
子进程切换 成功: 扬声器 (花再 Halo PixelBar)（退出码 0，结果: 成功）
```

`<名字读不到>` 就是"本进程的音频代理过期了"的指纹：ID 读得到、名字读不到、设置返回成功但不生效。
**新进程一切正常**，所以子进程那步永远成功 —— 代价是 2~4 秒，用户会以为没响应而反复按。

现在是 `SetByNameFast()`（`src\AudioEndpoints.cs`）：

1. 命中"刚失败过"冷却期（15 分钟）→ **直接起子进程**（实测整条 241ms 起，~0.4s 完成）
2. 否则本进程试一次 + Vista 一次
3. 都不行 → 立刻子进程，并进入冷却期

麦克风也走这条路（`SetByNameFast(eCapture, ...)`）。之前麦克风"设置失败"大多是**读回失效误报**：
`AudioEndpoints.GetDefaultName()` 在本进程返回空串，代码就判失败。现在以**子进程自己的判定**为准。

### 其它

- `Program Files` 不可写 → DSP 参数放 `C:\ProgramData\HotkeysPro\`
- 参数文件被 audiodg 锁 → 写 `.tmp` 再重试复制（**30×80ms**，切设备时 APO 正在重载，
  原来 6×60ms 会在日志里连刷 `FxSound DSP 参数刷新失败`）
- `foreach (var c in new Control[]{...})` 没有 `CheckedChanged`，要用 `CheckBox[]`
- 用 `write` 工具覆盖文件前必须先 `read`，否则拒绝
- bash 里写含反引号/中文的大段文本，heredoc 容易被截断 —— 用 `write` 工具更稳
- `--default` / `--roles` 这类诊断参数**会覆盖** `F:\自制切音频\HotkeysPro\HotkeysPro.cli.txt`
  （无害，但别指望它保存历史）

---

## 10. 当前配置快照（`F:\自制切音频\HotkeysPro\hotkeyspro.txt`，2026-11-04 18:51 保存）

```
@tuneEngine=builtin  @fxDsp=1  @freeVst=0      ← 走 ② 内置官方 DSP
@taskbarWidget=1  @tbSource=0                  ← 小组件开，来源=内置那套
@tbPos=2  @tbOffsetX=-32  @tbWidth=470  @tbFixedWidth=0  @tbOpacity=100  @tbBlur=0   ← 背景全透明
@tbWaveWidth=78  @tbControls=1  @tbVisualizer=1  @tbScrolling=1
@tbHideWhenIdle=0  @tbPauseOverlay=0  @tbControlsRight=0
@dlcEnabled=1  @dlcHotkey=`  @dlcHoldMs=450  @dlcWheelStep=2  @dlcFinePx=10  @dlcUsePath=1
@obsEnabled=1  @obsHotkey=Ctrl+Alt+F9  @obsKeepAlive=1  @obsAutoStart=1   ← Alt+F9 被 NVIDIA 占，已自动换键
@gameFollow=1  @micAllRoles=1  @litePanel=0  @lyricsWidget=0
@lastOutput=扬声器 (花再 Halo PixelBar)         ← 默认输出在花再（18:51 实测三角色都是它）
```

出厂默认（`installer\build\payload\defaults\hotkeyspro.txt`）里是
`# @lastOutput=扬声器 (花再 Halo PixelBar)`，热键 `^F8 花再音响 / ^F6 花再-全效果 / ^F11 音响麦克风`。

> **默认输出**：出厂默认 = 花再；本机 18:51 实测（`--default`）= **花再**，
> 控制台/多媒体/通信三个角色都在花再，麦克风在 `麦克风 (XIBERIA S21 MAX)`。
> 也就是说 ② 的 DSP 现在是**真正过链**的（EAPO 只挂花再那台，见 §5）。
> 换成耳机时 DSP 就不过链；切回去：`HotkeysPro.exe --set-output="扬声器 (花再 Halo PixelBar)"`。

热键 11 条（日志 `共 11 条` / `挂载热键: 成功 11 条`）：
`^F1 扬声器`、`^F2 耳机扬声器`、`^F3 头戴式耳机`、`^F5 耳机`、`^F6 花再音响输出`、
`^F7 显示器音响`、`^F10 耳机麦克风`、`^F11 音响麦克风`、`^PgDn/^PgUp/^F4` 墙纸暂停/播放/停止。

---

## 11. 待办 / 未验证

| 项 | 状态 |
|---|---|
| OBS `Alt+F9` 冲突 | **已绕过**：`Alt+F9` 是 **NVIDIA 录屏**的默认键，被占时本进程注册永远 1409（外部进程反而能挂）。现在程序在占用时自动换成 `Ctrl+Alt+F9` 并写回 `@obsHotkey`，日志 `OBS 热键自动改用 Ctrl+Alt+F9`。想用回 Alt+F9：先去 NVIDIA App 里改掉/关掉录屏键 |
| 打完 CS 切出后设备跑回 XIBERIA | **待复现**：20:24:13 我们确实切到花再（子进程核对过三角色），20:25:48 实测却是 `耳机扬声器 (XIBERIA S21 MAX)`，中间没有任何本程序日志 → 外部改的。现在有 ⚠ 探针（切完 3 秒复核 + 守护 15 秒巡检），复现一次就能指认时间点 |
| CS 规则"切出即回退"没生效的原因 | 20:09:51 在游戏里手动切过设备 → 程序按设计"本次游戏内不再自动套用/回退"（日志有写）。想恢复自动回退：游戏里别手动切，或改 `games.txt` |
| 切设备首次仍要 ~1 秒 | 本进程音频代理过期后的第一下要试一次 + 起子进程（241ms 实测）；之后 15 分钟内直接走子进程（~0.4s）。想更快只能把"子进程优先"写死 |
| 安装包在**干净机器**验证 EAPO 静默装 | 只在作者机验过；`build.ps1` 缺 APO 安装器时只 Warning 不报错 |
| 「小组件」页行数 | 已 15 行，窗口小可能截断，需加滚动 |
| 内置/外置自动二选一 | 目前手动（`@tbSource`）；可做成勾一个自动关另一个 |
| FluentFlyout 其余设置页 | 媒体浮窗/音量浮窗/频谱可视化未搬进来 |
| 任务栏频谱独立开关 | 现在并进「音频波浪」 |
| `installer\Setup\` | 已废弃（3 个源文件），待确认删除 |

---

## 12. 新会话怎么上手

1. **看日志**：`F:\自制切音频\HotkeysPro\HotkeysPro.log`（末 40 行判断健康，见 §0）
2. **看配置**：`F:\自制切音频\HotkeysPro\hotkeyspro.txt`（`# @` 是程序设置，见 §9）
3. **命令行自检**（不影响正在跑的主程序，写一份 `HotkeysPro.cli.txt`）：

```powershell
$exe='F:\自制切音频\HotkeysPro\HotkeysPro.exe'
& $exe --default      # 默认输出/麦克风 + 三个角色 + FxSound 进程数
& $exe --roles        # 三个输出角色、三个麦克风角色分别落在哪台（只读）
& $exe --list         # 所有输出/麦克风设备名（写 --set-output= 时要一字不差）
& $exe --help         # 全部参数
```

4. **改代码**：确认在 `feat-fluent-widget` 分支 → 改 → `dotnet publish`（§3①）→
   杀进程 → 拷贝 → 启动 → `tail` 日志 + 截图确认
5. **提交**：消息写"为什么改"，不是"改了什么"（看 git log 的语气）

```powershell
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$b=[System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp=New-Object System.Drawing.Bitmap(1500,60)
$g=[System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($b.Right-1500,$b.Bottom-60,0,0,$bmp.Size)
$g.Dispose(); $bmp.Save('F:\DSH\workpace\shot.png')
```

### 用户偏好（必须遵守）

- 要**结论 + 证据**（日志行、数字、md5），不要"应该可以"
- 讨厌反复试错；搞坏了**立刻回滚到可用版本**再解释
- 不要**悄悄改**他的设置 / Steam / 音频状态（切设备、改默认输出都算）
- 改动要留**回滚路径**（备份、分支、旧文件）
- 测试**不要打断**他正在听的/看的东西
- 没验证的就说没验证

---

## 13. 许可证

`fxdsp_vst.dll` 从 FxSound（AGPL v3）移植。对外分发时组合作品需**开源**。
目前仅自用，未公开发布；要发布得先处理许可证。

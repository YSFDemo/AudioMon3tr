# HotkeysPro 源码构建说明

给接手构建的人看的。这份是**可以直接构建**的源码副本（不含 git 历史、不含编译产物、不含安装包二进制）。

- 目标平台：**Windows 10 / 11 x64**
- 技术栈：**.NET 10** + WinForms（单文件发布），一个 NAudio 依赖
- 仓库里还有一份详细的《HANDOVER.md》，讲架构、坑、待办；这份 README 只讲"怎么编出来"

---

## 0. 目录结构

```
src\                 主程序（约 1.4 万行 C#，WinForms）
  HotkeysPro.csproj  ← 主项目
installer\           安装包相关
  Setup\             安装向导（WinForms，内嵌 payload）
  build.ps1          一键出安装包
  install.ps1        实际安装逻辑（复制 + Equalizer APO + VST + 自启）
  uninstall.ps1
  launcher.cpp       旧的原生启动器，**现在不用了**（build.ps1 不再调用）
tools\fxsound-dsp\   FxSound DSP → VST2 插件源码（C++，可选，见 §3）
tools\fluentflyout-patch\  第三方 FluentFlyout 的本地补丁说明
samples\hotkeyspro.sample.txt  配置样例（设备名要按自己的机器改）
HANDOVER.md          架构 / 踩坑 / 待办（强烈建议先翻一遍第 9 节"踩过的坑"）
```

---

## 1. 前置条件

| 需要 | 说明 |
|---|---|
| .NET SDK **10.0** | `dotnet --list-sdks` 里要有 `10.0.x`。本文档验证时用的是 `10.0.401` |
| NuGet 能联网 | 主程序只依赖 `NAudio 2.3.0`，第一次 build 会自动还原 |
| Windows 桌面环境 | 项目是 WinForms，不能在没有桌面的容器里跑起来（能编译） |

> 不需要 Visual Studio，命令行 `dotnet` 就够。
> **不需要 MinGW**：旧的原生 launcher 已废弃，安装包改成 C# 安装向导了。

---

## 2. 构建主程序

在**仓库根目录**执行（路径按你的实际位置改）：

```powershell
cd <这个文件夹>

# 日常构建：单文件、不裁剪、框架依赖（体积小，启动快，但需要机器上有 .NET 10 运行时）
dotnet publish src\HotkeysPro.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:DebugType=none -o out

# 产物：out\HotkeysPro.exe
```

给别人用/装到没装 .NET 的机器，就改成自包含：

```powershell
dotnet publish src\HotkeysPro.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=none -o out-selfcontained
```

### 运行 / 调试

```
HotkeysPro.exe              # 打开主界面
HotkeysPro.exe --tray       # 直接进托盘
HotkeysPro.exe --default    # 打印当前默认输入输出设备（诊断）
HotkeysPro.exe --list       # 列出所有音频端点
HotkeysPro.exe --help       # 其它参数
```

配置文件和 exe 放同一目录（`hotkeyspro.txt`，第一次运行会用内置默认值，改完保存后生成）。
可以先拿 `samples\hotkeyspro.sample.txt` 改名成 `hotkeyspro.txt`，再把里面的设备名改成自己机器的
（用 `--list` 看准确名字，**名字必须一字不差**）。

---

## 3. 构建 FxSound DSP 插件（可选）

只有要用「内置官方 DSP」这条链路才需要。源码 `tools\fxsound-dsp\`，需要 MinGW-w64：

```powershell
powershell -ExecutionPolicy Bypass -File tools\fxsound-dsp\build-fxdsp.ps1
```

脚本里写死了 MinGW 路径（`F:\Homework\system\MinGW-w64`），**按自己的路径改**。
产物 `fxdsp_vst.dll` 要放到 `C:\Program Files\EqualizerAPO\VSTPlugins\`。

> ⚠️ 许可证：`fxdsp_vst.dll` 是从 FxSound（AGPL v3）移植的。自己用没事，**对外分发组合作品需要开源**。

---

## 4. 构建安装包（可选）

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

它会做 5 步：自包含发布主程序 → 收集载荷 → 压 `payload.zip` → 发布安装向导（把 zip 内嵌进去）→
用 `--extract-only` 自检。产物 `installer\HotkeysPro-Setup.exe`（约 170 MB，向导自带 .NET 运行时）。

**构建安装包前要知道的两个缺口**：

1. `build.ps1` 会从 `%APPDATA%\HotkeysPro\EqualizerAPO-x64-1.4.2.exe`（或仓库根目录）找 Equalizer APO 安装器。
   找不到只会 `Write-Warning`，打出来的包装到干净机上**没有 APO**，内置 EQ/调音就用不了。
2. 它还会把 `%APPDATA%\HotkeysPro\tuning.txt` 当出厂预设打进去；没有就只带配置模板。

安装向导的源码在 `installer\Setup\`，可以直接改界面；`requireAdministrator` 写在 `app.manifest` 里。

---

## 5. 最容易踩的六个坑

1. **改配置的 `#` 不是注释**：`Config.Load` 只认 `# @key=value` 这种行，手写 `@key=value`（不带 `#`）会被当数据行丢掉，静默不生效。
2. **部署前必须先杀进程**：`HotkeysPro.exe` 正跑着时覆盖会报 `Device or resource busy`。
3. **PowerShell 脚本要 UTF-8 带 BOM**：PowerShell 5.1 按 GBK 读没有 BOM 的 `.ps1`，中文会炸（本仓库的 .ps1 都带 BOM）。
4. **设备名带空格**：凡是把设备名拼进命令行的地方都要加引号，否则 `ProcessStartInfo` 会按空格拆参数（这曾经导致"切设备永远失败"）。
5. **不要在 UI 线程做音频 COM / 起子进程**：程序装了系统级钩子时（旧版 DLC 那套）会把全机鼠标键盘拖住；现在 DLC 已改成轮询 + Raw Input，没钩子了，但这条原则还留着。
6. **音频调用可能在后台线程失败**：线程池线程要先 `CoInitialize`，否则枚举设备返回空列表（`AudioEndpoints.CoInitMta()`）。

更多坑（EasyHook 排除、EAPO 设备 GUID、FxSound DSP 那几条会卡死 audiodg 的硬性约束）都在 `HANDOVER.md` 第 9 节。

---

## 6. 想了解代码怎么组织的

看 `HANDOVER.md`：

- 第 4 节：代码地图（每个文件多少行、管什么）
- 第 5 节：四条音频链路的设计
- 第 6 节：任务栏小组件
- 第 9 节：踩过的坑（最有价值的一节）
- 第 10 节：作者机器上的实际配置样例

入口是 `src\Program.cs`，主窗体 `src\MainForm.cs`（其余 `MainForm.*.cs` 是各个页签的 partial class）。
音频核心在 `src\AudioEndpoints.cs`（设备切换/角色统一）和 `src\Tuning.cs`（Equalizer APO 配置生成）。

---

## 7. 免责 / 授权

自用项目，没有对外发布。里面用到的第三方：NAudio（MIT）、Equalizer APO（GPL）、
FxSound DSP 移植（AGPL v3，见 §3）、FluentFlyout（GPL，仅作为独立程序调用和被打了补丁放在安装包里）。
要对外分发请自己先处理这些许可证。

# AudioMon3tr 安装包说明

## 这是什么

`AudioMon3tr-Setup.exe` —— 一个文件装好整套音频方案，**目标机不需要预装 .NET**。

## 装了什么

| 组件 | 作用 |
|---|---|
| **AudioMon3tr.exe** | 主程序（自包含 .NET，103 MB，托盘 + 热键 + 调音面板） |
| **Equalizer APO 1.4.2** | 系统级 APO 引擎（四条管线里 ②③④ 的宿主） |
| **fxdsp_vst.dll** | 从 FxSound 官方开源 DSP 移植的 VST 插件（④ 官方 DSP 链路用） |
| **reacomp-standalone.dll** | 免费动态处理插件（③ 免费 VST 链路用） |
| **默认调音预设** | 10 个预设，含 花再→SHP9500 等 |
| **默认配置** | 链路默认 ④ 官方 DSP；FxSound 开机自启会被关掉 |

## 四条调音链路

| 链路 | 谁在处理声音 | 依赖 |
|---|---|---|
| ① 外部 FxSound | FxSound.exe（需要它自己运行） | 安装包外的 FxSound |
| ② 内置 APO 原生 | Equalizer APO 原生 EQ | 安装包内 |
| ③ 免费 VST | EAPO + ReaComp | 安装包内 |
| ④ 官方 DSP（移植） | EAPO + fxdsp_vst | 安装包内 |

## 安装

1. 双击 `AudioMon3tr-Setup.exe`
2. UAC 提示 → 是（Equalizer APO 要装到 Program Files）
3. 装完会提示**还需要做一步**：
   开始菜单 → Equalizer APO → **Configurator** → 勾选要调音的播放设备 → OK
   （这一步只能手动做，APO 必须由系统音频引擎挂到具体设备上）
4. 程序自动启动，托盘出现图标

安装位置：
- 程序：`%LOCALAPPDATA%\Programs\AudioMon3tr`
- APO：`C:\Program Files\EqualizerAPO`
- DSP 参数：`C:\ProgramData\AudioMon3tr\fxdsp-params.txt`

## 卸载

运行载荷里的 `uninstall.ps1`（安装后位于临时目录，或从安装包 `--extract-only` 取）。
会删除程序目录和开机自启，**Equalizer APO 保留**（如需彻底移除请到控制面板卸载）。

## 重新打这个包

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

流程：自包含发布主程序 → 收集插件/EAPO/默认配置 → 压缩载荷 →
编译原生启动器（MinGW）→ 拼成单个 `AudioMon3tr-Setup.exe`。

## 已知限制

- 安装包 **53.7 MB**，其中 103 MB 主程序压缩后约 51 MB
- Equalizer APO 的「挂到设备」必须手动点一次（APO 机制限制，无法静默）
- 首次运行若 FxSound 已在运行，程序会自动退出它并抢回默认设备

# FxSound 官方 DSP → VST2（移植说明）

## 这是什么
把 [fxsound2/fxsound-app](https://github.com/fxsound2/fxsound-app)（AGPL v3）里 `dsp/` 的
官方 DSP 编成 VST2 插件，挂到 Equalizer APO 里跑。
这样能得到**和 FxSound 完全一致**的清晰度/环境/环绕声/动态增强/低音增强 + 音量均衡，
但不需要 FxSound 的虚拟声卡（也就不会抢默认设备）。

## 现状（已实测）
- 83 个 DSP 源文件 + 40 个 audiopassthru 支撑文件全部用 MinGW 编过
- 静态库 → `fxdsp_vst.dll`（约 1 MB，只依赖系统 UCRT）
- 在 `audiodg.exe` 里被 Equalizer APO 成功加载
- 心跳日志证明真的在处理：
  `[fxdsp] blocks=400 frames=192000 rmsIn=5538.3 rmsOut=5051.9 gain=-0.80dB fx=0.40/0.00/0.00/0.15/0.25`

## 参数怎么控制
插件每 ~250ms 检查一次参数文件（默认 `C:\Program Files\EqualizerAPO\VSTPlugins\fxdsp-params.txt`，
可用环境变量 `FX_DSP_PARAMS` 覆盖），格式：

```
preset=F:\DSH\workpace\demo6.fac     # 可选：直接加载 FxSound 的 .fac
fidelity=0.4        # 0..1  清晰度
ambience=0.0        # 0..1  环境
surround=0.0        # 0..1  环绕声
dynamic=0.15        # 0..1  动态增强
bass=0.25           # 0..1  低音增强
vollevel=0.0        # dB    音量均衡
master=0.0          # dB    主音量
eq0=0               # eq0..eq9  10 段 EQ（dB），给了就会把 EQ 交给插件
power=1
```

## 在 EAPO 里怎么挂
在设备段里加一行（本程序会自动生成）：
```
Device: {f70f1bcd-...}
VSTPlugin: Library "C:\Program Files\EqualizerAPO\VSTPlugins\fxdsp_vst.dll"
```

## 构建
```
powershell -ExecutionPolicy Bypass -File tools\fxsound-dsp\build-fxdsp.ps1
```
需要：
- FxSound 源码克隆到 `F:\DSH\workpace\fxsound-src`
- MinGW-w64（本机 `F:\Homework\system\MinGW-w64`）

## 踩过的坑
1. 必须带宏 `PT_NON_MFC DSPSOFT_TARGET PT_DSP_BUILD=PT_DSP_DFX UNICODE`
2. 官方仓库缺 `dsp/ptechDsp/include/dma32.h` → 空桩头（那批 `*032.c` 其实没用到里面的符号）
3. 有源码是 UTF-16 编码，MinGW 读不了 → 转 UTF-8
4. `operatingSystem.cpp` 用 MSVC 风格 `swprintf` → 用兼容头，或直接补个 `operatingSystemIsWow64` 桩
5. `ptutil/PWAV/Pwav.cpp`、`sndDevices/*` 用了 32 位假设（HWND→DWORD）和缺头，用不到就不编
6. MinGW 的 win32 线程模型**没有 std::mutex** → 插件里改用 `CRITICAL_SECTION`
7. C++ 里不能导出叫 `main` 的符号 → 用 `.def` 只导出 `VSTPluginMain`
8. **audiodg 是 LocalService，写不了 Program Files** → 调试日志要写到 `C:\Users\Public\`

## 许可证
FxSound DSP 是 **AGPL v3**。这个插件由官方 DSP + 本目录的包装代码组成，属组合作品，
**若要分发必须按 AGPL v3 开源**。自己用没有限制。

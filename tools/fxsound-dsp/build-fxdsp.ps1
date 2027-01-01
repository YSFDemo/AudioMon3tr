# 构建 FxSound 官方 DSP → VST2 插件（MinGW 版，不需要 MSVC）
#
# 背景：fxsound2/fxsound-app 的 dsp/ 是官方开源 DSP（AGPL v3），
# 这里把它编成静态库再包成 VST2，挂到 Equalizer APO 里用。
#
# 用法：
#   1. 先克隆源码到 F:\DSH\workpace\fxsound-src（git clone --depth 1 https://github.com/fxsound2/fxsound-app.git）
#   2. 跑这个脚本
#   3. 产物：$env:TEMP\fxdsp_vst.dll → 拷到 C:\Program Files\EqualizerAPO\VSTPlugins\
#
# 踩过的坑（都已在源码里打补丁/用宏绕过）：
#   - 需要宏 PT_NON_MFC / DSPSOFT_TARGET / PT_DSP_BUILD=PT_DSP_DFX / UNICODE
#   - dsp/ptechDsp/include/dma32.h 官方仓库里缺失 → 用空桩头
#   - 部分源码是 UTF-16 编码 → MinGW 读不了，要转 UTF-8
#   - operatingSystem.cpp 用了 MSVC 风格 swprintf → 用兼容头
#   - MinGW win32 线程模型没有 std::mutex → 插件里改用 CRITICAL_SECTION
#   - minwg 不能用名为 main 的导出 → 用 .def 导出 VSTPluginMain

$ErrorActionPreference = 'Stop'
$SRC = 'F:\DSH\workpace\HotkeysPro-src\fxsoundcode\fxsound-app-main'

$HERE = Split-Path -Parent $MyInvocation.MyCommand.Path
$GCC = 'F:\Homework\system\MinGW-w64\bin\gcc.exe'
$GXX = 'F:\Homework\system\MinGW-w64\bin\g++.exe'
$AR  = 'F:\Homework\system\MinGW-w64\bin\ar.exe'
$OBJ = Join-Path $env:TEMP 'fxdsp_obj'
$LIB = Join-Path $env:TEMP 'libfxdsp.a'
$DLL = Join-Path $env:TEMP 'fxdsp_vst.dll'

if (-not (Test-Path $SRC)) { throw "找不到 FxSound 源码目录 $SRC" }
if (-not (Test-Path $GXX)) { throw "找不到 MinGW ($GXX)" }

$INC = @(
  "-I$SRC\dsp\include", "-I$SRC\dsp", "-I$SRC\dsp\ptutil\include",
  "-I$SRC\audiopassthru\include", "-I$SRC\dsp\ptechDsp",
  "-I$SRC\dsp\ptechDsp\include", "-I$SRC\dsp\ptComSftDfx"
)
$DEFS = @('-DPT_NON_MFC','-DDSPSOFT_TARGET','-DPT_DSP_BUILD=PT_DSP_DFX','-DUNICODE','-D_UNICODE')
$LIBS = @('-lwinmm','-lole32','-luuid','-lgdi32','-luser32','-ladvapi32','-lshell32','-loleaut32','-lshlwapi')

Write-Host "== 1/4 准备：UTF-16 转 UTF-8、补 dma32.h 桩头 =="
Get-ChildItem $SRC -Recurse -Include *.c,*.cpp,*.h -File | ForEach-Object {
  $b = [IO.File]::ReadAllBytes($_.FullName)
  if ($b.Length -gt 2 -and $b[0] -eq 0xFF -and $b[1] -eq 0xFE) {
    $t = [Text.Encoding]::Unicode.GetString($b, 2, $b.Length - 2)
    [IO.File]::WriteAllText($_.FullName, $t, (New-Object Text.UTF8Encoding($false)))
    Write-Host ("   转换 UTF-16 → UTF-8: " + $_.Name)
  }
}
$dmaDir = Join-Path $SRC 'dsp\ptechDsp\include'
if (-not (Test-Path $dmaDir)) { New-Item -ItemType Directory -Path $dmaDir -Force | Out-Null }
$dma = Join-Path $dmaDir 'dma32.h'
if (-not (Test-Path $dma)) {
@'
/* 官方仓库缺少 dma32.h，这批 *032.c 内核 include 了它但没用到里面的符号 */
#ifndef _DMA32_STUB_H_
#define _DMA32_STUB_H_
#endif
'@ | Set-Content -Path $dma -Encoding ascii
  Write-Host "   已补 dma32.h 桩头"
}

Write-Host "== 2/4 编译 DSP 源码 =="
if (Test-Path $OBJ) { Remove-Item $OBJ -Recurse -Force }
New-Item -ItemType Directory -Path $OBJ -Force | Out-Null

$sources = @()

$sources += @(Get-ChildItem (Join-Path $SRC 'dsp') -Recurse -Include *.cpp,*.c -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })

$sources += @(Get-ChildItem (Join-Path $SRC 'audiopassthru') -Recurse -Include *.cpp,*.c -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })



$skip = @('*Aural032*','*Dly832*','*Lex32*','*Maxi32*','*Peq832*','*Play32*','*Wide32*','*PWAV\Pwav.cpp','*PWAV\PwavIO.cpp','*sndDevices*','*operatingSystem.cpp','*Comsftwr.c')
$ok = 0; $fail = 0
foreach ($f in ($sources | Sort-Object -Unique)) {
  if (-not (Test-Path $f)) { continue }
  $rel = $f.Substring($SRC.Length + 1)
  $skipped = $false
  foreach ($p in $skip) { if ($rel -like $p) { $skipped = $true; break } }
  if ($skipped) { continue }

  $obj = (Join-Path $OBJ ($rel -replace '[\\/]','_')) + '.o'
  $argsList = @('-c', $f, '-o', $obj) + $INC + @('-w','-O2') + $DEFS
  if ($f -like '*.c') { & $GCC @argsList 2>&1 | Out-Null } else { $argsList = @('-std=c++17') + $argsList; & $GXX @argsList 2>&1 | Out-Null }
  if (Test-Path $obj) { $ok++ } else { $fail++; Write-Host ("   ❌ " + $rel) }
}
# 单独补：硬件 DSP 内核（有 dma32.h 桩头后能编）+ PwavConvert + 兼容函数
$extra = @(
  'dsp\ptechDsp\Aural\Aural032\Auralp32.c','dsp\ptechDsp\Dly32\Dly832\dly8p32.c',
  'dsp\ptechDsp\Lex\Lex32\Lex32.c','dsp\ptechDsp\Maximizer\Maxi32\Maxi32.c',
  'dsp\ptechDsp\Peq\Peq832\peq8p32.c','dsp\ptechDsp\Play\Play32\Play32.c',
  'dsp\ptechDsp\wide\Wide32\Wide32.c','dsp\ptComSftDfx\Comsftwr.c',
  'dsp\ptutil\PWAV\PwavConvert.cpp'
)
foreach ($e in $extra) {
  $f = Join-Path $SRC $e
  if (-not (Test-Path $f)) { continue }
  $obj = (Join-Path $OBJ ('x_' + ($e -replace '[\\/]','_'))) + '.o'
  $argsList = @('-c', $f, '-o', $obj) + $INC + @('-w','-O2') + $DEFS
  if ($f -like '*.c') { & $GCC @argsList 2>&1 | Out-Null } else { $argsList = @('-std=c++17') + $argsList; & $GXX @argsList 2>&1 | Out-Null }
  if (Test-Path $obj) { $ok++ } else { Write-Host ("   ❌ " + $e) }
}
# 兼容函数（operatingSystemIsWow64）
$compat = Join-Path $env:TEMP 'hk_compat.cpp'
@'
#include <windows.h>
int operatingSystemIsWow64(int *p) { if (p) *p = 0; return 0; }
'@ | Set-Content -Path $compat -Encoding ascii
& $GXX -c $compat -o (Join-Path $OBJ 'zz_compat.o') -w -O2 -DUNICODE -D_UNICODE
Write-Host ("   编译完成: $ok 成功 / $fail 失败")

Write-Host "== 3/4 打包静态库 =="
if (Test-Path $LIB) { Remove-Item $LIB -Force }
$objs = Get-ChildItem $OBJ -Filter *.o | Select-Object -ExpandProperty FullName
& $AR rcs $LIB @objs | Out-Null
Write-Host ("   " + $LIB + "  " + (Get-Item $LIB).Length + " 字节")

Write-Host "== 4/4 编译 VST2 插件 =="
$def = Join-Path $HERE 'fxdsp.def'
if (-not (Test-Path $def)) { @("LIBRARY fxdsp_vst","EXPORTS","  VSTPluginMain") | Set-Content -Path $def -Encoding ascii }
$cpp = Join-Path $HERE 'fxdsp_vst.cpp'
$argsList = @('-shared','-o',$DLL,$cpp,$def) + $INC + @('-I'+$HERE,'-std=c++17','-w','-O2') + $DEFS +
            @('-Wl,--export-all-symbols',$LIB,'-static-libgcc','-static-libstdc++') + $LIBS
& $GXX @argsList 2>&1 | Select-Object -Last 6 | ForEach-Object { "   " + $_ }
if (Test-Path $DLL) {
  Write-Host ("   插件: " + $DLL + "  " + (Get-Item $DLL).Length + " 字节")
  Write-Host "   下一步：停 Audiosrv → 拷到 C:\Program Files\EqualizerAPO\VSTPlugins\ → 起 Audiosrv"
} else { throw "插件编译失败" }

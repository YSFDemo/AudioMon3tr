param(
    [string]$InstallDir = "",
    [switch]$SkipEapo,
    [switch]$SkipAutostart,
    [switch]$NoPrompt
)

# AudioMon3tr 一键安装脚本（由 install.cmd 提权调用）
# 安装内容：AudioMon3tr 主程序 + 官方 DSP 插件 + 免费 VST(ReaComp) + Equalizer APO + 默认配置

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

# 复制文件；目标被占用（比如 VST 正被 audiodg 加载）就临时停音频服务再试
function Copy-FileWithRetry([string]$srcPath, [string]$dstPath) {
    try { Copy-Item $srcPath $dstPath -Force -ErrorAction Stop; return $true } catch { }
    try {
        Info "目标文件被占用，临时停止 Windows Audio 复制…"
        Stop-Service Audiosrv -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 900
        try { Copy-Item $srcPath $dstPath -Force -ErrorAction Stop }
        finally { Start-Service Audiosrv -ErrorAction SilentlyContinue }
        return $true
    } catch {
        try { Start-Service Audiosrv -ErrorAction SilentlyContinue } catch { }
        return $false
    }
}

function Info($m) { Write-Host ("  " + $m) }
function Ok($m)   { Write-Host ("  [OK] " + $m) -ForegroundColor Green }
function Warn($m) { Write-Host ("  [!] " + $m) -ForegroundColor Yellow }
function Fail($m) { Write-Host ("  [X] " + $m) -ForegroundColor Red }

Write-Host ""
Write-Host "==== AudioMon3tr 安装器 ====" -ForegroundColor Cyan
Write-Host ""

# ---------- 0) 解包 ----------
$payload = Join-Path $here 'payload.zip'
$tmp = Join-Path $env:TEMP ('AudioMon3tr_setup_' + [guid]::NewGuid().ToString('N').Substring(0, 8))
if (Test-Path $payload) {
    Info "解包安装内容到临时目录…"
    Expand-Archive -Path $payload -DestinationPath $tmp -Force
    $src = $tmp
} else {
    # 已经是散装目录（手动拷贝场景）
    $src = $here
}

# ---------- 1) 目录 ----------
# 默认装在用户的音频软件目录下；F 盘不存在（别人的机器）就退回 %LOCALAPPDATA%
$appDir = if ($InstallDir -ne '') { $InstallDir } elseif (Test-Path 'F:\') { 'F:\自制切音频\AudioMon3tr' } else { Join-Path $env:LOCALAPPDATA 'Programs\AudioMon3tr' }
$eapoDir = 'C:\Program Files\EqualizerAPO'
$vstDir = Join-Path $eapoDir 'VSTPlugins'
$paramsDir = 'C:\ProgramData\AudioMon3tr'

Write-Host ""
Info "安装位置：$appDir"

# ---------- 2) 结束正在运行的实例 ----------
Get-Process AudioMon3tr -ErrorAction SilentlyContinue | ForEach-Object {
    Warn "结束正在运行的 AudioMon3tr (PID $($_.Id))"
    try { $_.Kill() } catch { }
}
Start-Sleep -Milliseconds 800

# ---------- 3) 复制主程序 ----------
New-Item -ItemType Directory -Force -Path $appDir | Out-Null
Copy-Item (Join-Path $src 'AudioMon3tr.exe') (Join-Path $appDir 'AudioMon3tr.exe') -Force

# ---- FluentFlyout（任务栏小组件的外置选项，随安装包一起装）----
$ffSrc = Join-Path $src 'FluentFlyout'
$ffInstalled = $false
if (Test-Path $ffSrc) {
    $ffDir = Join-Path $appDir 'FluentFlyout'
    if (-not (Test-Path $ffDir)) { New-Item -ItemType Directory -Path $ffDir -Force | Out-Null }
    # 必须整目录复制：FluentFlyout 是自包含 WPF 程序，光有 exe+dll 起不来
    # （缺 Resources/、各语言 satellite 目录、运行时 dll → 报"文件缺失"）。
    # 这里用 robocopy /E 保留子目录结构；exit code < 8 都算成功。
    $rc = Start-Process -FilePath 'robocopy' -ArgumentList @("`"$ffSrc`"", "`"$ffDir`"", '/E', '/COPY:DAT', '/R:2', '/W:1', '/NFL', '/NDL', '/NJH', '/NJS') -Wait -PassThru -NoNewWindow
    if ($rc.ExitCode -ge 8) { Warn ("FluentFlyout 复制有失败项（robocopy 退出码 " + $rc.ExitCode + "）") }
    $ffInstalled = $true
    $ffCount = (Get-ChildItem $ffDir -Recurse -File | Measure-Object).Count
    Write-Host ("  已安装 FluentFlyout: $ffDir （" + $ffCount + " 个文件）")
    # 路径要写进**主配置**（和 exe 同目录的 audiomon3tr.txt），但那份配置在第 4 步才落地，
    # 所以这里只记下结论，第 4 步之后再统一改（老代码写的是 %APPDATA%\AudioMon3tr\audiomon3tr.txt，
    # 那个文件根本不存在 → 路径永远写不进去，装完还是作者机器上的 F:\任务栏切歌\...）
}
Ok "主程序已安装"

# ---------- 4) 默认配置（已存在则不覆盖，避免丢用户设置）----------
$cfg = Join-Path $appDir 'audiomon3tr.txt'
if (-not (Test-Path $cfg)) {
    if (Test-Path (Join-Path $src 'defaults\audiomon3tr.txt')) {
        Copy-Item (Join-Path $src 'defaults\audiomon3tr.txt') $cfg -Force
        Ok "默认配置已写入（首次运行可再改）"
    }
} else {
    Info "已有配置，保留不动：$cfg"
}
$tune = Join-Path $appDir 'tuning.txt'
if (-not (Test-Path $tune) -and (Test-Path (Join-Path $src 'defaults\tuning.txt'))) {
    Copy-Item (Join-Path $src 'defaults\tuning.txt') $tune -Force
    Ok "默认调音预设已写入"
}

# ---- 4.5) 把外置 FluentFlyout 的真实路径写进主配置（必须在第 4 步之后）----
if ($ffInstalled -and (Test-Path $cfg)) {
    try {
        $cfgText = [IO.File]::ReadAllText($cfg, [Text.Encoding]::UTF8)
        $ffExe = Join-Path (Join-Path $appDir 'FluentFlyout') 'FluentFlyout.exe'
        if ($cfgText -match '# @fluentExe=') {
            $cfgText = $cfgText -replace '(?m)^# @fluentExe=.*$', ('# @fluentExe=' + $ffExe)
        } else {
            $cfgText = $cfgText + [Environment]::NewLine + '# @fluentExe=' + $ffExe
        }
        [IO.File]::WriteAllText($cfg, $cfgText, (New-Object Text.UTF8Encoding($true)))
        Ok "外置小组件路径已写入配置: $ffExe"
    } catch {
        Warn ("写 @fluentExe 失败：" + $_.Exception.Message)
    }
}

# ---------- 5) Equalizer APO ----------
$needEapo = (-not $SkipEapo) -and (-not (Test-Path (Join-Path $eapoDir 'config')))
if ($needEapo) {
    $eapoSetup = Join-Path $src 'EqualizerAPO-x64-1.4.2.exe'
    if (Test-Path $eapoSetup) {
        Info "安装 Equalizer APO（静默）…"
        # 注意：EAPO 的 NSIS 安装器装完会自动拉起 Configurator（设备选择 GUI），
        # 那个窗口会一直等点击 —— 所以绝不能用 -Wait，改成轮询“装好了没”。
        $proc = Start-Process -FilePath $eapoSetup -ArgumentList '/S' -PassThru -ErrorAction SilentlyContinue
        $deadline = (Get-Date).AddSeconds(150)
        $installed = $false
        while ((Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 700
            if (Test-Path (Join-Path $eapoDir 'config')) { $installed = $true; break }
            if ($proc -and $proc.HasExited) {
                Start-Sleep -Seconds 2
                if (Test-Path (Join-Path $eapoDir 'config')) { $installed = $true }
                break
            }
        }
        if ($installed) {
            Ok "Equalizer APO 安装完成"
            Start-Sleep -Seconds 1
            Get-Process Configurator -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch { } }
        } else {
            Warn "Equalizer APO 静默安装未完成（它可能弹了向导）"
            Warn ("请手动运行：" + $eapoSetup + "  装完后再跑一次本安装器（已装会自动跳过）")
            if ($proc -and -not $proc.HasExited) { try { $proc.Kill() } catch { } }
        }
    } else {
        Warn "安装包内没找到 Equalizer APO 安装器，跳过后面的 APO/VST 步骤"
    }
} else {
    Info "检测到已安装 Equalizer APO，跳过安装"
}

# ---------- 5.5) FxSound（第①条链路要用；已装则跳过） ----------
$fxExePath = 'C:\Program Files\FxSound LLC\FxSound\FxSound.exe'
$fxSetup = Join-Path $src 'fxsound\fxsound_setup.exe'
if (Test-Path $fxExePath) {
    Info "检测到已安装 FxSound，跳过"
} elseif (Test-Path $fxSetup) {
    Info "安装 FxSound（静默）…"
    try {
        # FxSound 用的是 Advanced Installer：/exenoui /qn 是它的静默参数
        $proc = Start-Process -FilePath $fxSetup -ArgumentList '/exenoui', '/qn', '/norestart' -PassThru -Wait
        Start-Sleep -Seconds 2
        if (Test-Path $fxExePath) { Ok "FxSound 安装完成" }
        else {
            Warn ("FxSound 静默安装未完成（退出码 " + $proc.ExitCode + "）")
            Warn ("可以手动装一次：" + $fxSetup)
        }
    } catch {
        Warn ("FxSound 安装失败：" + $_.Exception.Message)
    }
} else {
    Warn "安装包内没有 FxSound 安装器，第①条链路（外部 FxSound）将不可用"
}

# ---------- 6) VST 插件 ----------
if (Test-Path $vstDir) {
    foreach ($f in @('fxdsp_vst.dll', 'reacomp-standalone.dll')) {
        $s = Join-Path $src ("plugins\" + $f)
        if (Test-Path $s) {
            if (Copy-FileWithRetry $s (Join-Path $vstDir $f)) { Ok "插件已安装：$f" }
            else { Warn "插件复制失败（可能被占用）：$f —— 重启后再运行一次安装器即可" }
        }
    }
} else {
    Warn "没找到 $vstDir，VST 插件未安装"
}

# ---------- 7) 参数文件目录 ----------
New-Item -ItemType Directory -Force -Path $paramsDir | Out-Null
$prm = Join-Path $paramsDir 'fxdsp-params.txt'
if (-not (Test-Path $prm)) {
    @(
        '# 由 AudioMon3tr 生成（安装器默认值）',
        'fidelity=0.4',
        'ambience=0',
        'surround=0',
        'dynamic=0.1',
        'bass=0.2',
        'vollevel=0',
        'master=0',
        'power=1'
    ) | Set-Content -Path $prm -Encoding UTF8
    Ok "DSP 参数文件已创建"
} else {
    Info "已有 DSP 参数文件，保留"
}

# ---------- 8) EAPO 主配置接入 ----------
$eapoCfgDir = Join-Path $eapoDir 'config'
if (Test-Path $eapoCfgDir) {
    $mainCfg = Join-Path $eapoCfgDir 'config.txt'
    $includeLine = 'Include: AudioMon3tr.txt'
    $content = ''
    if (Test-Path $mainCfg) { $content = Get-Content $mainCfg -Raw -Encoding UTF8 }
    if ($content -notmatch [regex]::Escape($includeLine)) {
        if ($content.Length -gt 0 -and -not $content.EndsWith("`n")) { $content += "`r`n" }
        $content += $includeLine + "`r`n"
        Set-Content -Path $mainCfg -Value $content -Encoding UTF8
        Ok "已把 AudioMon3tr.txt 接入 Equalizer APO 主配置"
    } else {
        Info "Equalizer APO 主配置已包含 AudioMon3tr.txt"
    }
    $ourCfg = Join-Path $eapoCfgDir 'AudioMon3tr.txt'
    if (-not (Test-Path $ourCfg)) {
        '# 由 AudioMon3tr 自动生成（首次启动会重写）' | Set-Content -Path $ourCfg -Encoding UTF8
    }
}

# ---------- 9) 开机自启（当前用户）----------
if ($SkipAutostart) { Info "跳过开机自启（-SkipAutostart）" } else {
try {
    $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    if (-not (Test-Path $run)) { New-Item -Path $run -Force | Out-Null }
    Set-ItemProperty -Path $run -Name 'AudioMon3tr' -Value ('"' + (Join-Path $appDir 'AudioMon3tr.exe') + '" --tray')
    Ok "已设置开机自启"
} catch { Warn ("设置开机自启失败：" + $_.Message) }
}

# ---------- 10) 清理 ----------
try { if ($src -ne $here) { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue } } catch { }

Write-Host ""
Write-Host "==== 安装完成 ====" -ForegroundColor Cyan
Write-Host ""
Write-Host "还需要你做一步（只用做一次）：" -ForegroundColor Yellow
Write-Host "  打开「开始菜单 → Equalizer APO → Configurator」，"
Write-Host "  勾选你要调音的播放设备（例如 扬声器 花再 Halo PixelBar），点 OK 让 Windows 重启音频服务。"
Write-Host ""
Write-Host "然后程序会自动起来，托盘图标 + 调音页即可使用。"
Write-Host ""

if (-not $NoPrompt) {
    $go = Read-Host "现在启动 AudioMon3tr？（Y/n）"
    if ($go -ne 'n' -and $go -ne 'N') {
        Start-Process -FilePath (Join-Path $appDir 'AudioMon3tr.exe') -ArgumentList '--tray' -WorkingDirectory $appDir
    }
    Read-Host "按回车关闭"
} else {
    Info "（-NoPrompt：不自动启动、不等待输入）"
}

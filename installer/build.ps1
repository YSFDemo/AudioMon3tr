# AudioMon3tr 安装包一键构建
# 用法： powershell -ExecutionPolicy Bypass -File installer\build.ps1
# 产物： installer\AudioMon3tr-Setup.exe

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)   # 仓库根
$ins  = Join-Path $root 'installer'
$build = Join-Path $ins 'build'
$payload = Join-Path $build 'payload'

function Step($m) { Write-Host ""; Write-Host ("== " + $m) -ForegroundColor Cyan }

Step "1/6 自包含发布主程序"
if (Test-Path 'F:/DSH/workpace/.nuget') { $env:NUGET_PACKAGES = 'F:/DSH/workpace/.nuget' }   # 离线缓存被清过就不用它
$env:DOTNET_CLI_HOME = 'F:/DSH/workpace/.dotnethome'
$env:DOTNET_NOLOGO = '1'
$appOut = Join-Path $build 'app'
Remove-Item $appOut -Recurse -Force -EA SilentlyContinue
& dotnet publish (Join-Path $root 'src\AudioMon3tr.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none `
    -p:UseSharedCompilation=false -o $appOut | Out-Null
if (-not (Test-Path (Join-Path $appOut 'AudioMon3tr.exe'))) { throw "主程序发布失败" }
Write-Host ("   AudioMon3tr.exe: " + [math]::Round((Get-Item (Join-Path $appOut 'AudioMon3tr.exe')).Length/1MB,1) + " MB")

Step "2/6 收集载荷"
Remove-Item $payload -Recurse -Force -EA SilentlyContinue
New-Item -ItemType Directory -Force -Path (Join-Path $payload 'plugins'),(Join-Path $payload 'defaults') | Out-Null
Copy-Item (Join-Path $appOut 'AudioMon3tr.exe') $payload -Force

$vstDir = 'C:\Program Files\EqualizerAPO\VSTPlugins'
foreach ($f in @('fxdsp_vst.dll','reacomp-standalone.dll')) {
    $s = Join-Path $vstDir $f
    if (Test-Path $s) { Copy-Item $s (Join-Path $payload 'plugins') -Force; Write-Host ("   插件: " + $f) }
    else { Write-Warning ("缺少插件：$s（③/④ 链路会不可用）") }
}

$eapo = Join-Path $env:APPDATA 'AudioMon3tr\EqualizerAPO-x64-1.4.2.exe'
if (Test-Path $eapo) { Copy-Item $eapo $payload -Force; Write-Host "   Equalizer APO 安装器已收入" }
else {
    $alt = Get-ChildItem $root -Filter '*EqualizerAPO*' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($alt) { Copy-Item $alt.FullName $payload -Force; Write-Host "   Equalizer APO 安装器（仓库内）" }
    else { Write-Warning "没有找到 Equalizer APO 安装器，安装包不会自动装 APO" }
}

$tune = Join-Path $env:APPDATA 'AudioMon3tr\tuning.txt'
if (Test-Path $tune) { Copy-Item $tune (Join-Path $payload 'defaults') -Force }
$cfgSrc = Join-Path 'F:\自制切音频\AudioMon3tr' 'audiomon3tr.txt'
if (Test-Path $cfgSrc) { Copy-Item $cfgSrc (Join-Path $payload 'defaults') -Force }

# FluentFlyout（外置小组件）：从仓库 vendor\fluentflyout 收（打过的补丁版 exe+dll）
# 以前这一步是手工拷进 payload 的，一重建就丢 —— 现在写进脚本，构建可复现
# 源目录优先级：vendor 里有**完整**自包含构建就用它，否则用作者机的 F:\任务栏切歌。
# 判定标准：目录里必须有 coreclr.dll（自包含构建的标志），只有 exe+dll 是"最小集"，起不来。
$ffVendor = Join-Path $root 'vendor\fluentflyout'
if (-not (Test-Path (Join-Path $ffVendor 'coreclr.dll'))) {
    if (Test-Path 'F:\任务栏切歌\coreclr.dll') {
        $ffVendor = 'F:\任务栏切歌'
        Write-Host "   FluentFlyout 源：F:\任务栏切歌（vendor 里只有最小集，跳过）"
    } else {
        Write-Warning "找不到完整的 FluentFlyout 目录（需要含 coreclr.dll 的自包含构建）—— 安装包不带外置小组件"
        $ffVendor = ''
    }
}
if ($ffVendor -ne '') {
    $ffDir = Join-Path $payload 'FluentFlyout'
    New-Item -ItemType Directory -Force -Path $ffDir | Out-Null
    $rc = Start-Process -FilePath 'robocopy' -ArgumentList @("`"$ffVendor`"", "`"$ffDir`"", '/E', '/COPY:DAT', '/R:1', '/W:1', '/NFL', '/NDL', '/NJH', '/NJS') -Wait -PassThru -NoNewWindow
    if ($rc.ExitCode -ge 8) { Write-Warning ("FluentFlyout 收集有失败项（robocopy 退出码 " + $rc.ExitCode + "）") }
    $ffFiles = (Get-ChildItem $ffDir -Recurse -File | Measure-Object).Count
    $ffMB = [math]::Round((Get-ChildItem $ffDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB, 1)
    Write-Host ("   FluentFlyout（外置小组件，整套）：" + $ffFiles + " 个文件 / " + $ffMB + " MB")
}

# FxSound（第①条链路要用）：优先 vendor\fxsound，其次源码快照里的 release\fxsound_setup.exe
$fsCandidates = @(
    (Join-Path $root 'vendor\fxsound\fxsound_setup.exe'),
    (Join-Path $root 'fxsoundcode\fxsound-app-main\release\fxsound_setup.exe')
)
$fsSetup = $null
foreach ($c in $fsCandidates) { if (Test-Path $c) { $fsSetup = $c; break } }
if ($fsSetup) {
    $fsDir = Join-Path $payload 'fxsound'
    New-Item -ItemType Directory -Force -Path $fsDir | Out-Null
    Copy-Item $fsSetup (Join-Path $fsDir 'fxsound_setup.exe') -Force
    Write-Host ("   FxSound 安装器已收入: " + [math]::Round((Get-Item $fsSetup).Length/1MB,1) + " MB")
} else {
    Write-Warning "没有找到 fxsound_setup.exe —— 安装包不会自动装 FxSound（第①条链路不可用）"
}

Copy-Item (Join-Path $ins 'install.ps1') $payload -Force
Copy-Item (Join-Path $ins 'uninstall.ps1') $payload -Force

Step "3/6 压缩载荷"
$zip = Join-Path $build 'payload.zip'
Remove-Item $zip -Force -EA SilentlyContinue
Compress-Archive -Path (Join-Path $payload '*') -DestinationPath $zip -CompressionLevel Optimal -Force
Write-Host ("   payload.zip: " + [math]::Round((Get-Item $zip).Length/1MB,1) + " MB")

Step "4/5 编译安装向导（内嵌载荷，自包含单文件）"
$setupProj = Join-Path $ins 'Setup\Setup.csproj'
$publish = Join-Path $build 'setup'
Remove-Item $publish -Recurse -Force -EA SilentlyContinue
& dotnet publish $setupProj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none `
    -p:UseSharedCompilation=false -p:PayloadZip="$zip" -o $publish | Out-Null
$setupExe = Join-Path $publish 'AudioMon3tr-Setup.exe'
if (-not (Test-Path $setupExe)) { throw "安装向导编译失败（dotnet publish 没产出 exe）" }
$out = Join-Path $ins 'AudioMon3tr-Setup.exe'
Copy-Item $setupExe $out -Force
Write-Host ("   AudioMon3tr-Setup.exe: " + [math]::Round((Get-Item $out).Length/1MB,1) + " MB")

Step "4.4/5 给主程序和安装包签名（自签名证书，有才签）"
$signScript = Join-Path $ins 'sign.ps1'
$signPfx = Join-Path $ins 'certs\AudioMon3tr-CodeSign.pfx'
if ((Test-Path $signScript) -and (Test-Path $signPfx)) {
    & $signScript -Files @((Join-Path $appOut 'AudioMon3tr.exe')) | Out-Null
} else {
    Write-Host "   没有签名证书，跳过（installer\certs 下没有 AudioMon3tr-CodeSign.pfx）"
}

Step "4.5/5 编译 Inno Setup 安装包（经典向导，体积更小）"
$iscc = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
if (Test-Path $iscc) {
    & $iscc (Join-Path $ins 'inno\AudioMon3tr.iss') | Out-Null
    $innoExe = Join-Path $ins 'out\AudioMon3tr-Setup-Inno.exe'
    if (Test-Path $innoExe) {
        Write-Host ("   AudioMon3tr-Setup-Inno.exe: " + [math]::Round((Get-Item $innoExe).Length/1MB,1) + " MB")
    } else { Write-Warning "ISCC 没有产出 exe" }
} else {
    Write-Warning "没装 Inno Setup 6（ISCC.exe），跳过 Inno 版安装包"
}

Step "4.6/5 给两个安装包签名"
if ((Test-Path $signScript) -and (Test-Path $signPfx)) {
    $targets = @()
    $winSetup = Join-Path $ins 'AudioMon3tr-Setup.exe'
    $innoSetup = Join-Path $ins 'out\AudioMon3tr-Setup-Inno.exe'
    if (Test-Path $winSetup) { $targets += $winSetup }
    if (Test-Path $innoSetup) { $targets += $innoSetup }
    if ($targets.Count -gt 0) { & $signScript -Files $targets | Out-Null }
}

Step "5/5 自检（解包校验）"
$report = Join-Path $env:TEMP 'AudioMon3tr-setup-extract.txt'
Remove-Item $report -Force -EA SilentlyContinue
& $out --extract-only | Out-Null
Start-Sleep -Seconds 4
if (-not (Test-Path $report)) { throw "自检失败：安装包没有写出解包报告" }
$dir = (Get-Content $report -Raw).Trim()
if ($dir.StartsWith('ERR')) { throw ("自检失败：" + $dir) }
$need = @('AudioMon3tr.exe','install.ps1')
$miss = $need | Where-Object { -not (Test-Path (Join-Path $dir $_)) }
if ($miss) { Write-Warning ("解包缺少： " + ($miss -join ', ')) }
else { Write-Host "   解包校验通过" }
Remove-Item $dir -Recurse -Force -EA SilentlyContinue
Remove-Item $report -Force -EA SilentlyContinue

Write-Host ""
Write-Host ("完成： " + $out) -ForegroundColor Green

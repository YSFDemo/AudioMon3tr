param(
    [Parameter(Mandatory = $true)][string[]]$Files,
    [string]$Pfx = 'F:\DSH\workpace\HotkeysPro-src\installer\certs\AudioMon3tr-CodeSign.pfx',
    [string]$Pwd = 'AudioMon3tr-2026'
)
$ErrorActionPreference = 'Continue'
$signtool = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe'
if (-not (Test-Path $signtool)) { throw "找不到 signtool: $signtool" }
if (-not (Test-Path $Pfx)) { throw "找不到证书: $Pfx" }

foreach ($f in $Files) {
    if (-not (Test-Path $f)) { "跳过（不存在）: $f"; continue }
    "签名: $f"
    & $signtool sign /fd sha256 /f $Pfx /p $Pwd /tr http://timestamp.digicert.com /td sha256 $f
    if ($LASTEXITCODE -ne 0) { "   失败（退出码 $LASTEXITCODE），尝试不带时间戳再签一次" ; & $signtool sign /fd sha256 /f $Pfx /p $Pwd $f }
    & $signtool verify /pa $f | Out-Null
    if ($LASTEXITCODE -eq 0) { "   验签通过" } else { "   验签失败（自签名在未受信任的机器上会这样）" }
}

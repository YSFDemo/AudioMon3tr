# 发布 + 签名 + 部署（一步到位，避免"未签名导致 SmartScreen 每次拦"）
# 用法（管理员 PowerShell）：
#   powershell -NoProfile -ExecutionPolicy Bypass -File installer\publish-deploy.ps1
#   可选：-NoDeploy 只构建签名不部署；-NoSign 只构建部署不签名（不推荐）
param(
    [switch]$NoDeploy,
    [switch]$NoSign
)
$ErrorActionPreference = 'Stop'
$repo   = Split-Path -Parent $PSScriptRoot
$proj   = Join-Path $repo 'src\AudioMon3tr.csproj'
$out    = Join-Path $repo 'release'
$sign   = Join-Path $PSScriptRoot 'sign.ps1'
$pfx    = Join-Path $PSScriptRoot 'certs\AudioMon3tr-CodeSign.pfx'
$cer    = Join-Path $PSScriptRoot 'certs\AudioMon3tr-CodeSign.cer'
$destDir = 'F:\自制切音频\AudioMon3tr'
$destExe = Join-Path $destDir 'AudioMon3tr.exe'

Write-Host '[1/4] 构建（框架依赖单文件，部署口径）' -ForegroundColor Cyan
dotnet publish $proj -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:DebugType=none -p:UseSharedCompilation=false -o $out
if ($LASTEXITCODE -ne 0) { throw "构建失败，退出码 $LASTEXITCODE" }
$built = Join-Path $out 'AudioMon3tr.exe'
if (-not (Test-Path $built)) { throw "构建产物不存在: $built" }
Write-Host ('   产物: ' + $built + '  ' + (Get-Item $built).Length + ' B')

if (-not $NoSign) {
    Write-Host '[2/4] 代码签名（自签名证书）' -ForegroundColor Cyan
    if (-not (Test-Path $pfx)) { throw "找不到签名证书: $pfx" }
    # 证书装进本机受信任根 + 受信任发布者，否则签名后仍可能弹"未知发布者"
    if (Test-Path $cer) {
        foreach ($store in @('Cert:\LocalMachine\Root', 'Cert:\LocalMachine\TrustedPublisher')) {
            $have = Get-ChildItem $store | Where-Object { $_.Thumbprint -eq (Get-PfxCertificate -FilePath $cer).Thumbprint }
            if (-not $have) {
                Import-Certificate -FilePath $cer -CertStoreLocation $store | Out-Null
                Write-Host ('   证书已导入: ' + $store)
            }
        }
    }
    & $sign -Files $built | Out-Null
    $sig = Get-AuthenticodeSignature $built
    if ($sig.Status -ne 'Valid') { throw ('签名校验失败: ' + $sig.Status + ' ' + $sig.StatusMessage) }
    Write-Host ('   签名有效: ' + $sig.SignerCertificate.Subject)
}

if ($NoDeploy) { Write-Host '[3/4] -NoDeploy：跳过部署' -ForegroundColor Yellow; exit 0 }

Write-Host '[3/4] 部署（停进程 → 备份 → 复制 → 校验）' -ForegroundColor Cyan
$p = Get-Process AudioMon3tr -ErrorAction SilentlyContinue
if ($p) { $p | Stop-Process -Force; Start-Sleep -Seconds 2 }
if (Test-Path $destExe) {
    $bak = Join-Path $destDir ('AudioMon3tr.exe.bak-' + (Get-Date -Format 'yyyyMMdd-HHmm'))
    Copy-Item $destExe $bak -Force
    Write-Host ('   已备份: ' + $bak)
}
Copy-Item $built $destExe -Force
$srcHash = (Get-FileHash $built -Algorithm MD5).Hash
$dstHash = (Get-FileHash $destExe -Algorithm MD5).Hash
if ($srcHash -ne $dstHash) { throw "md5 不一致: src=$srcHash dst=$dstHash" }

# 完整性级别归正：如果构建目录被沙箱/安全软件打了「低完整性(Low)」标签，复制过去后
# 用户双击启动的进程会以 Low 运行 → 写不了 EAPO 配置 / OBS ini / 托盘登记表，图标也进不了托盘。
# 这里强制把部署目录与 exe 设回 Medium（普通用户级）。
try {
    $null = & icacls $destDir '/setintegritylevel' '(OI)(CI)M' '/T' 2>&1
    $lbl = (& icacls $destExe 2>&1 | Select-String 'Mandatory Label').ToString()
    Write-Host ('   完整性级别: ' + $lbl.Trim())
    if ($lbl -notmatch 'Medium') { Write-Host '   [警告] exe 不是 Medium 完整性，双击启动可能没有写权限' -ForegroundColor Yellow }
} catch { Write-Host ('   [警告] 设置完整性级别失败: ' + $_.Exception.Message) -ForegroundColor Yellow }

$dsig = Get-AuthenticodeSignature $destExe
Write-Host ('   部署完成 md5=' + $dstHash + ' 签名=' + $dsig.Status)

Write-Host '[4/4] 启动（--tray）' -ForegroundColor Cyan
Start-Process -FilePath $destExe -ArgumentList '--tray' -WorkingDirectory $destDir
Start-Sleep -Seconds 4
$run = Get-Process AudioMon3tr -ErrorAction SilentlyContinue
if ($run) { Write-Host ('   已运行 PID=' + $run.Id) } else { Write-Host '   [警告] 进程未起来，看 AudioMon3tr.log' -ForegroundColor Yellow }

# 从音频端点的 APO 链里移除 Nahimic 和 Windows 自带效果，只保留 EqualizerAPO
# 需要管理员权限。所有被改动的值都会先备份到同目录的 apo_backup.json，可回滚。
#
# 背景：
#   花再/耳机 这些端点的 FxProperties 里同时挂着：
#     {d04e05a6...},5 / ,7  → EqualizerAPO.dll      （我们的 EQ，要留）
#     {d04e05a6...},11 / ,12 → NahimicAPO4.dll       （要删）
#     {d04e05a6...},6        → WMALFXGFXDSP.dll      （Windows 效果，要删）
#     {fedcc54d...},5 / ,6   → WMALFXGFXDSP.dll      （Windows 效果，要删）
#   注意不能用 Disable_SysFx 开关：那个会把整条链（包括 EqualizerAPO）一起关掉。

$ErrorActionPreference = 'Continue'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$logFile = Join-Path $here 'strip_apo.log'
$backupFile = Join-Path $here 'apo_backup.json'
try { Start-Transcript -Path $logFile -Append -Force | Out-Null } catch { }

$admin = (New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) {
    Write-Host '需要管理员权限：请右键本文件 → 以管理员身份运行。' -ForegroundColor Red
    Read-Host '按回车退出'
    exit 1
}

$root = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render'
$DESC = '{b3f8fa53-0004-438e-9003-51a46e139bfc},6'
$NAME = '{a45c254e-df1c-4efd-8020-67d146a850e0},2'

function ClsidDll([string]$c) {
    foreach ($p in @("HKLM:\SOFTWARE\Classes\CLSID\$c\InprocServer32", "HKLM:\SOFTWARE\Classes\WOW6432Node\CLSID\$c\InprocServer32")) {
        $v = (Get-ItemProperty -Path $p -Name '(default)' -ErrorAction SilentlyContinue).'(default)'
        if ($v) { return $v }
    }
    return ''
}

$backup = @{}
$removedTotal = 0

foreach ($k in Get-ChildItem $root) {
    $fx = Join-Path $k.PSPath 'FxProperties'
    if (-not (Test-Path $fx)) { continue }
    $props = Get-ItemProperty $fx

    # 只处理挂了 EqualizerAPO 的端点 —— 没挂的别乱动
    $hasEapo = $false
    foreach ($p in $props.PSObject.Properties) {
        if ($p.Value -is [string] -and $p.Value -match '^\{[0-9a-fA-F-]{36}\}$') {
            $d = ClsidDll $p.Value
            if ($d -and $d -match 'EqualizerAPO') { $hasEapo = $true; break }
        }
    }
    if (-not $hasEapo) { continue }

    $p2 = Join-Path $k.PSPath 'Properties'
    $nm = (Get-ItemProperty $p2 -Name $NAME -ErrorAction SilentlyContinue).$NAME
    $dc = (Get-ItemProperty $p2 -Name $DESC -ErrorAction SilentlyContinue).$DESC
    $id = $k.PSChildName
    Write-Host ''
    Write-Host ('== 处理端点: ' + $nm + ' (' + $dc + ')') -ForegroundColor Cyan

    $bk = @{}
    foreach ($p in $props.PSObject.Properties) {
        if ($p.Name -notmatch '^\{') { continue }
        $val = $p.Value
        if ($val -is [byte[]]) { $bk[$p.Name] = 'BASE64:' + [Convert]::ToBase64String($val) }
        else { $bk[$p.Name] = [string]$val }

        if ($val -is [string] -and $val -match '^\{[0-9a-fA-F-]{36}\}$') {
            $dll = ClsidDll $val
            if ($dll -and ($dll -match 'Nahimic' -or $dll -match 'WMALFXGFXDSP')) {
                $short = Split-Path $dll -Leaf
                Remove-ItemProperty -Path $fx -Name $p.Name -ErrorAction SilentlyContinue
                $still = (Get-ItemProperty -Path $fx -Name $p.Name -ErrorAction SilentlyContinue).($p.Name)
                if ($null -eq $still) {
                    Write-Host ('   删除 ' + $p.Name + '  (' + $short + ')') -ForegroundColor Green
                    $removedTotal++
                } else {
                    Write-Host ('   删除失败 ' + $p.Name + '  (' + $short + ')  —— 权限不足') -ForegroundColor Red
                }
            }
        }
    }
    $backup[$id] = $bk
}

$backup | ConvertTo-Json -Depth 6 | Set-Content -Path $backupFile -Encoding UTF8
Write-Host ''
Write-Host ('备份已写入: ' + $backupFile)
Write-Host ('共删除 ' + $removedTotal + ' 个 APO 挂载项')

Write-Host ''
Write-Host '重启 Windows Audio（音频会中断约 1 秒）…'
Restart-Service -Name Audiosrv -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 3
Write-Host ('Audiosrv: ' + (Get-Service Audiosrv).Status)

try { Stop-Transcript | Out-Null } catch { }
Write-Host ''
Write-Host '完成。请放一段声音，然后看 audiodg 里还剩哪些 APO。'
Read-Host '按回车退出'

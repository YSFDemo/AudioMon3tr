param(
    [Parameter(Mandatory = $true)][string]$AppDir
)
$ErrorActionPreference = 'Continue'

# 安装后的收尾：把外置 FluentFlyout 的真实路径写进主配置
try {
    $cfg = Join-Path $AppDir 'audiomon3tr.txt'
    $ff  = Join-Path (Join-Path $AppDir 'FluentFlyout') 'FluentFlyout.exe'
    if ((Test-Path $cfg) -and (Test-Path $ff)) {
        $text = [IO.File]::ReadAllText($cfg, [Text.Encoding]::UTF8)
        if ($text -match '# @fluentExe=') {
            $text = $text -replace '(?m)^# @fluentExe=.*$', ('# @fluentExe=' + $ff)
        } else {
            $text = $text + [Environment]::NewLine + '# @fluentExe=' + $ff
        }
        [IO.File]::WriteAllText($cfg, $text, (New-Object Text.UTF8Encoding($true)))
    }
} catch { }

# 参数目录（DSP 参数文件）
try {
    New-Item -ItemType Directory -Force -Path (Join-Path $env:ProgramData 'AudioMon3tr') | Out-Null
} catch { }

# 迁移老数据（HotkeysPro → AudioMon3tr），不动用户已有文件
try {
    $old = Join-Path $env:APPDATA 'HotkeysPro'
    $new = Join-Path $env:APPDATA 'AudioMon3tr'
    if ((Test-Path $old) -and -not (Test-Path $new)) {
        Copy-Item $old $new -Recurse -Force
    }
} catch { }

exit 0

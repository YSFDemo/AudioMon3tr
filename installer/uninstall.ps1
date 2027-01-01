# AudioMon3tr 卸载（保留 Equalizer APO 与本机音频设置）
$ErrorActionPreference = 'SilentlyContinue'
$appDir = Join-Path $env:LOCALAPPDATA 'Programs\AudioMon3tr'
Write-Host "==== 卸载 AudioMon3tr ====" -ForegroundColor Cyan
Get-Process AudioMon3tr | ForEach-Object { $_.Kill() }
Start-Sleep -Milliseconds 800
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'AudioMon3tr' -EA SilentlyContinue
if (Test-Path $appDir) { Remove-Item $appDir -Recurse -Force }
# 把我们生成的 EAPO 配置清空（保留 config.txt 里的 Include 行也无害）
$our = 'C:\Program Files\EqualizerAPO\config\AudioMon3tr.txt'
if (Test-Path $our) { Set-Content -Path $our -Value '# 已卸载' -Encoding UTF8 }
Write-Host "已卸载。Equalizer APO 保留（如需彻底移除请到控制面板卸载它）" -ForegroundColor Green
Read-Host "按回车关闭"

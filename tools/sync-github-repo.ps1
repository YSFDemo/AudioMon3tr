param(
    [string]$Source = "F:\自制切音频\AudioMon3tr-Main",
    [string]$Target = "F:\自制切音频\Git-AudioMon3tr"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $Source)) { throw "Source not found: $Source" }
if (-not (Test-Path (Join-Path $Target ".git"))) { throw "Target git repo not found: $Target" }

$excludeDirs = @("bin", "obj", ".vs", "out", "certs", ".git")
$excludeFiles = @("*.exe", "*.dll", "*.pdb", "*.user", "*.log", "*.log.old", "NuGet.config", "apo_backup.json", "*.pfx")

$syncDirs = @("src", "ffembed", "installer", "tools")
foreach ($d in $syncDirs) {
    $srcDir = Join-Path $Source $d
    $dstDir = Join-Path $Target $d
    if (-not (Test-Path $srcDir)) { continue }
    $args = @(
        $srcDir, $dstDir, "/MIR", "/NFL", "/NDL", "/NJH", "/NJS", "/NP",
        "/XD"
    ) + $excludeDirs + @("/XF") + $excludeFiles
    & robocopy @args | Out-Null
    if ($LASTEXITCODE -ge 8) {
        throw "robocopy failed for $d with exit code $LASTEXITCODE"
    }
}

# Sync root markdown documentation files
Get-ChildItem -Path $Source -Filter "*.md" -File | ForEach-Object {
    Copy-Item -Path $_.FullName -Destination (Join-Path $Target $_.Name) -Force
}

Write-Host "Synced clean files from $Source to $Target"
Write-Host "=== Git-AudioMon3tr status ==="
git -C $Target status -s

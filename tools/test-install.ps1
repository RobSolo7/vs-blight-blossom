<#
.SYNOPSIS
  Builds Blight & Blossom, runs the offline tests against your game DLLs, and installs the mod
  into a separate TEST data folder (never your main VintagestoryData).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\test-install.ps1 -TestDataPath "$env:APPDATA\VintagestoryData-BlightTest"

.EXAMPLE
  # Game installed somewhere else, and copy one of your saves in for the existing-world test
  tools\test-install.ps1 -GamePath "D:\Games\Vintagestory" -TestDataPath "D:\VS-Test" -CopySave "MyOldWorld.vcdbs"

.NOTES
  Launch the test game with:  "<GamePath>\Vintagestory.exe" --dataPath "<TestDataPath>"
  (the script also writes a Launch-Test.bat into the test folder).
#>
param(
    [string]$GamePath = $(if ($env:VINTAGE_STORY) { $env:VINTAGE_STORY } else { Join-Path $env:APPDATA "Vintagestory" }),
    [Parameter(Mandatory = $true)][string]$TestDataPath,
    [string]$MainDataPath = (Join-Path $env:APPDATA "VintagestoryData"),
    [string]$CopySave = "",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot

function Fail($msg) { Write-Host "ERROR: $msg" -ForegroundColor Red; exit 1 }

# ---- Safety: never touch the main data folder
$test = [IO.Path]::GetFullPath($TestDataPath).TrimEnd('\')
$main = [IO.Path]::GetFullPath($MainDataPath).TrimEnd('\')
if ($test -ieq $main -or $test.StartsWith($main + '\', [StringComparison]::OrdinalIgnoreCase)) {
    Fail "TestDataPath ($test) is your main data folder or inside it. Pick a separate folder, e.g. $env:APPDATA\VintagestoryData-BlightTest"
}
if (-not (Test-Path (Join-Path $GamePath "VintagestoryAPI.dll"))) {
    Fail "No VintagestoryAPI.dll in $GamePath. Pass -GamePath with your Vintage Story install folder."
}
$env:VINTAGE_STORY = $GamePath

# ---- Build
Write-Host "== Building (Release)" -ForegroundColor Cyan
Push-Location (Join-Path $repo "src")
dotnet build -c Release -p:VintageStoryPath="$GamePath"
if ($LASTEXITCODE -ne 0) { Pop-Location; Fail "Build failed." }
Pop-Location

# ---- Offline tests (data, save/load, every Harmony patch against your game DLLs)
if (-not $SkipTests) {
    Write-Host "== Running offline tests" -ForegroundColor Cyan
    Push-Location (Join-Path $repo "tests")
    dotnet run -c Release -p:VintageStoryPath="$GamePath"
    $code = $LASTEXITCODE
    Pop-Location
    if ($code -ne 0) { Fail "Tests failed (see above). Not installing." }
}

# ---- Install into the test data folder only
$zip = Get-ChildItem (Join-Path $repo "bin") -Filter "blightblossom_*.zip" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $zip) { Fail "No bin\blightblossom_*.zip after the build." }

$mods = Join-Path $test "Mods"
New-Item -ItemType Directory -Force -Path $mods | Out-Null
Get-ChildItem $mods -Filter "blightblossom_*.zip" | Remove-Item -Force
Copy-Item $zip.FullName $mods
Write-Host "== Installed $($zip.Name) into $mods" -ForegroundColor Green

# ---- Optional: copy (never move) a save from the main folder, for the existing-world test
if ($CopySave) {
    $src = Join-Path (Join-Path $main "Saves") $CopySave
    if (-not (Test-Path $src)) { Fail "Save not found: $src" }
    $saves = Join-Path $test "Saves"
    New-Item -ItemType Directory -Force -Path $saves | Out-Null
    $dst = Join-Path $saves ("TEST-COPY-" + $CopySave)
    Copy-Item $src $dst -Force
    Write-Host "== Copied save to $dst (your original is untouched)" -ForegroundColor Green
}

# ---- Launcher for the test game
$bat = Join-Path $test "Launch-Test.bat"
"@echo off`r`n""$GamePath\Vintagestory.exe"" --dataPath ""$test""`r`n" | Set-Content -Encoding ASCII $bat
Write-Host ""
Write-Host "Launch the test game with: $bat" -ForegroundColor Green
Write-Host "Logs:   $test\Logs   (search for 'blightblossom')"
Write-Host "Config: $test\ModConfig\blightblossom.json (created on first start)"

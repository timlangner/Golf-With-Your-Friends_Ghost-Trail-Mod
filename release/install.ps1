## Golf With Your Friends Plus - Installer
## Run in PowerShell: right-click -> Run with PowerShell, or:
##   powershell -ExecutionPolicy Bypass -File install.ps1

$ErrorActionPreference = "Stop"

Write-Host ""
Write-Host "=== Golf With Your Friends Plus - Installer ===" -ForegroundColor Cyan
Write-Host ""

# --- Find game directory ---
$steamPaths = @(
    "C:\Program Files (x86)\Steam\steamapps\common\Golf With Your Friends",
    "C:\Program Files\Steam\steamapps\common\Golf With Your Friends",
    "D:\SteamLibrary\steamapps\common\Golf With Your Friends",
    "E:\SteamLibrary\steamapps\common\Golf With Your Friends"
)

$gameDir = $null
foreach ($path in $steamPaths) {
    if (Test-Path "$path\GameAssembly.dll") {
        $gameDir = $path
        break
    }
}

if (-not $gameDir) {
    Write-Host "Could not find Golf With Your Friends automatically." -ForegroundColor Yellow
    $gameDir = Read-Host "Enter the full path to your game folder"
    if (-not (Test-Path "$gameDir\GameAssembly.dll")) {
        Write-Host "ERROR: GameAssembly.dll not found in that folder. Exiting." -ForegroundColor Red
        Read-Host "Press Enter to exit"
        exit 1
    }
}

Write-Host "Found game at: $gameDir" -ForegroundColor Green

# --- Install BepInEx if needed ---
$bepInExDir = "$gameDir\BepInEx"
if (-not (Test-Path "$bepInExDir\core\BepInEx.Core.dll")) {
    Write-Host ""
    Write-Host "Installing BepInEx 6..." -ForegroundColor Yellow

    $bepUrl = "https://github.com/BepInEx/BepInEx/releases/download/v6.0.0-pre.2/BepInEx-Unity.IL2CPP-win-x64-6.0.0-pre.2.zip"
    $zipPath = "$env:TEMP\bepinex.zip"

    Write-Host "  Downloading..."
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $bepUrl -OutFile $zipPath -UseBasicParsing

    Write-Host "  Extracting to game folder..."
    Expand-Archive -Path $zipPath -DestinationPath $gameDir -Force
    Remove-Item $zipPath -ErrorAction SilentlyContinue

    Write-Host "  BepInEx installed!" -ForegroundColor Green

    # First launch to generate interop assemblies
    Write-Host ""
    Write-Host "  Launching game once to generate required files..." -ForegroundColor Yellow
    Write-Host "  (The game will open - wait for main menu, then close it)" -ForegroundColor Yellow
    Start-Process "steam://rungameid/431240"

    Write-Host "  Waiting for interop generation..." -ForegroundColor Yellow
    $timeout = 120
    for ($i = 0; $i -lt $timeout; $i++) {
        $interopFiles = (Get-ChildItem "$bepInExDir\interop" -ErrorAction SilentlyContinue | Measure-Object).Count
        if ($interopFiles -gt 50) {
            Write-Host "  Interop files generated ($interopFiles files)!" -ForegroundColor Green
            break
        }
        Start-Sleep -Seconds 2
    }

    Write-Host "  Closing game..." -ForegroundColor Yellow
    Start-Sleep -Seconds 5
    $gameProc = Get-Process "Golf With Your Friends" -ErrorAction SilentlyContinue
    if ($gameProc) {
        $gameProc | Stop-Process -Force
        Start-Sleep -Seconds 2
    }
    Write-Host "  Game closed." -ForegroundColor Green
} else {
    Write-Host "BepInEx already installed." -ForegroundColor Green
}

# --- Install mod DLL ---
$pluginsDir = "$bepInExDir\plugins"
if (-not (Test-Path $pluginsDir)) {
    New-Item -ItemType Directory -Path $pluginsDir | Out-Null
}

$modDll = Join-Path $PSScriptRoot "GolfWithYourFriendsPlus.dll"
if (-not (Test-Path $modDll)) {
    # Try bin output path if running from repo
    $modDll = Join-Path $PSScriptRoot "src\GolfWithYourFriendsPlus\bin\Debug\net6.0\GolfWithYourFriendsPlus.dll"
}

if (Test-Path $modDll) {
    Copy-Item $modDll "$pluginsDir\GolfWithYourFriendsPlus.dll" -Force
    Write-Host "Mod installed to plugins folder!" -ForegroundColor Green
} else {
    Write-Host "ERROR: GolfWithYourFriendsPlus.dll not found next to this script." -ForegroundColor Red
    Write-Host "Place GolfWithYourFriendsPlus.dll in the same folder as install.ps1" -ForegroundColor Yellow
    Read-Host "Press Enter to exit"
    exit 1
}

# --- Done ---
Write-Host ""
Write-Host "=== Installation complete! ===" -ForegroundColor Cyan
Write-Host "Launch the game normally through Steam." -ForegroundColor White
Write-Host "Ghost Trail: after falling off the map, you'll see your ball's path." -ForegroundColor White
Write-Host ""
Read-Host "Press Enter to exit"

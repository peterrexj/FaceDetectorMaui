# Build and launch FaceVault as a native Windows desktop app (unpackaged .exe).
# Requires: Windows 10 1809+/11, .NET 10 SDK with the MAUI workload (dotnet workload install maui).
#   .\run-windows.ps1                 # Debug build + launch
#   .\run-windows.ps1 -Release        # Release build + launch
#   .\run-windows.ps1 -Photos D:\Pics # also scan this folder (sets FACEVAULT_PHOTO_DIRS; ';' separates several)
param(
    [switch]$Release,
    [string]$Photos = ""
)

$isWin = [bool]($IsWindows -or $env:OS -eq "Windows_NT")
if (-not $isWin) { Write-Error "run-windows.ps1 only runs on Windows. Use run-ios.sh (macOS) or run-android.ps1."; exit 1 }
if ($PSScriptRoot) { Set-Location -LiteralPath $PSScriptRoot }

$Project = "FaceVault.App.csproj"
$Tfm     = "net10.0-windows10.0.19041.0"
$Config  = if ($Release) { "Release" } else { "Debug" }

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { Write-Error ".NET SDK not found. Install .NET 10 from https://dotnet.microsoft.com/download"; exit 1 }

Write-Host "==> Building $Project ($Config, $Tfm)"
dotnet build $Project -f $Tfm -c $Config
if ($LASTEXITCODE -ne 0) { Write-Error "Build failed."; exit $LASTEXITCODE }

$binDir = Join-Path $PSScriptRoot "bin\$Config\$Tfm"
$exe = Get-ChildItem -Path $binDir -Filter "FaceVault.App.exe" -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $exe) { Write-Error "Built, but FaceVault.App.exe was not found under $binDir"; exit 1 }

if ($Photos) { $env:FACEVAULT_PHOTO_DIRS = $Photos; Write-Host "==> Extra photo folders: $Photos" }
Write-Host "==> Launching $($exe.FullName)"
Start-Process -FilePath $exe.FullName -WorkingDirectory $exe.DirectoryName

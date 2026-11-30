# Publish FaceVault as a self-contained, unpackaged Windows desktop app and zip it.
# No code-signing certificate is needed for the unpackaged build (Windows SmartScreen may warn on first run;
# sign the .exe with your own certificate if you distribute it widely).
#   .\publish-windows-facevault.ps1                 # win-x64
#   .\publish-windows-facevault.ps1 -Rid win-arm64  # ARM64 PCs
param([string]$Rid = "win-x64")

$isWin = [bool]($IsWindows -or $env:OS -eq "Windows_NT")
if (-not $isWin) { Write-Error "Run this on Windows."; exit 1 }
if ($PSScriptRoot) { Set-Location -LiteralPath $PSScriptRoot }

$Tfm = "net10.0-windows10.0.19041.0"
$Out = Join-Path $PSScriptRoot "publish\windows-$Rid"
if (Test-Path $Out) { Remove-Item -Recurse -Force $Out }

Write-Host "==> Publishing ($Rid)"
dotnet publish FaceVault.App.csproj -f $Tfm -c Release -r $Rid --self-contained true -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true -o $Out
if ($LASTEXITCODE -ne 0) { Write-Error "Publish failed."; exit $LASTEXITCODE }

$zip = "$Out.zip"
if (Test-Path $zip) { Remove-Item -Force $zip }
Compress-Archive -Path (Join-Path $Out "*") -DestinationPath $zip
Write-Host "==> Done: $zip"

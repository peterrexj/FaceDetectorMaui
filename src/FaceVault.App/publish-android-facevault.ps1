# Builds a signed release AAB for the Play Store. Runs on Windows PowerShell and pwsh (macOS/Linux).
# Signing secrets come from environment variables (see FaceVault.App.csproj) - nothing is stored in the repo:
#   $env:FACEVAULT_KEYSTORE      path to the .keystore / .jks
#   $env:FACEVAULT_KEY_ALIAS     key alias
#   $env:FACEVAULT_KEYSTORE_PASS keystore password
#   $env:FACEVAULT_KEY_PASS      key password (defaults to the keystore password)
if ($PSScriptRoot) { Set-Location -LiteralPath $PSScriptRoot }
$Project  = "FaceVault.App.csproj"
$BundleId = "com.pj.facevault"
$isWin = [bool]($IsWindows -or $env:OS -eq "Windows_NT")

# Per-machine keystore path and alias (git-ignored): copy signing.local.ps1.example to signing.local.ps1 and edit it.
$localSigning = Join-Path (Get-Location) "signing.local.ps1"
if (Test-Path $localSigning) { . $localSigning; Write-Host "==> Signing settings from signing.local.ps1" }

# Passwords are never stored: ask for them unless they are already in the environment.
function Read-Secret($prompt) {
    $s = Read-Host $prompt -AsSecureString
    $b = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($s)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($b) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($b) }
}
if ($env:FACEVAULT_KEYSTORE -and -not $env:FACEVAULT_KEYSTORE_PASS) { $env:FACEVAULT_KEYSTORE_PASS = Read-Secret "Keystore password" }
if ($env:FACEVAULT_KEYSTORE -and -not $env:FACEVAULT_KEY_PASS) {
    $kp = Read-Secret "Key password (press Enter if it is the same as the keystore password)"
    if ($kp) { $env:FACEVAULT_KEY_PASS = $kp }
}

foreach ($v in "FACEVAULT_KEYSTORE","FACEVAULT_KEY_ALIAS","FACEVAULT_KEYSTORE_PASS") {
    if (-not (Get-Item "env:$v" -ErrorAction SilentlyContinue)) { Write-Error "Set `$env:$v before publishing (see header of this script)."; exit 1 }
}
if (-not (Test-Path $env:FACEVAULT_KEYSTORE)) { Write-Error "Keystore not found: $env:FACEVAULT_KEYSTORE"; exit 1 }
if (-not $env:FACEVAULT_KEY_PASS) { $env:FACEVAULT_KEY_PASS = $env:FACEVAULT_KEYSTORE_PASS }

$xml = [xml](Get-Content $Project)
$AndroidTF = $xml.SelectNodes("//*[local-name()='TargetFrameworks' or local-name()='TargetFramework']") |
             ForEach-Object { $_.InnerText -split '[;\s]+' } | Where-Object { $_ -match '^net\d+\.\d+-android' } |
             Select-Object -First 1
if (-not $AndroidTF) { Write-Error "Could not determine Android TargetFramework from $Project"; exit 1 }
Write-Host "==> Target framework: $AndroidTF"
$OutDir = "bin/Release/$AndroidTF/publish"

# JDK 17+ discovery (override with JAVA_HOME_OVERRIDE)
$javaExe = if ($isWin) { "bin\java.exe" } else { "bin/java" }
$cands = @()
if ($env:JAVA_HOME_OVERRIDE) { $cands += $env:JAVA_HOME_OVERRIDE }
if ($isWin) { $cands += @("$env:ProgramFiles\Android\Android Studio\jbr","$env:ProgramFiles\Microsoft\jdk-21*","$env:ProgramFiles\Microsoft\jdk-17*","$env:ProgramFiles\Eclipse Adoptium\jdk-21*","$env:ProgramFiles\Eclipse Adoptium\jdk-17*") }
else { $cands += @("/opt/homebrew/opt/openjdk@21/libexec/openjdk.jdk/Contents/Home","/opt/homebrew/opt/openjdk@17/libexec/openjdk.jdk/Contents/Home","/Applications/Android Studio.app/Contents/jbr/Contents/Home") }
$javaHome = $null
foreach ($c in $cands) { foreach ($p in @(Resolve-Path -Path $c -ErrorAction SilentlyContinue | ForEach-Object { $_.Path })) { if (Test-Path (Join-Path $p $javaExe)) { $javaHome = $p; break } }; if ($javaHome) { break } }
if ($javaHome) { $env:JAVA_HOME = $javaHome; Write-Host "==> Using Java: $javaHome" } else { Write-Host "WARNING: No JDK 17+ found; using system default." -ForegroundColor Yellow }

$SdkRoot = $env:ANDROID_HOME; if (-not $SdkRoot) { $SdkRoot = $env:ANDROID_SDK_ROOT }
if (-not $SdkRoot) { foreach ($c in @("$env:LOCALAPPDATA\Android\Sdk","$HOME/Library/Android/sdk","$HOME/Android/Sdk")) { if (Test-Path $c) { $SdkRoot = $c; break } } }
if (-not $SdkRoot) { Write-Error "Android SDK not found. Set ANDROID_HOME."; exit 1 }

Write-Host "==> Publishing release AAB..."
$javaArg = if ($javaHome) { "-p:JavaSdkDirectory=$javaHome" } else { $null }
dotnet publish $Project -f $AndroidTF -c Release -p:AndroidSdkDirectory=$SdkRoot $javaArg
if ($LASTEXITCODE -ne 0) { Write-Error "Publish failed"; exit 1 }

$aab = Get-ChildItem $OutDir -Filter "$BundleId-Signed.aab" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $aab) { $aab = Get-ChildItem $OutDir -Filter "*.aab" -ErrorAction SilentlyContinue | Select-Object -First 1 }
if (-not $aab) { Write-Error "AAB not found under $OutDir"; exit 1 }
Write-Host "`n==> Done. Upload this file to the Play Store:" -ForegroundColor Green
Write-Host "    $($aab.FullName)" -ForegroundColor Cyan

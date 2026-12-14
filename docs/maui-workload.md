# Resetting the .NET MAUI workload

Use this when a build fails in ways that look like a mismatch between tools and packages: duplicate Java classes on
Android, "workload not installed" or "manifest" errors, missing Android or iOS targets, or a project that builds on one
machine and not on another. It replaces whatever MAUI pieces are installed with a clean, current set.

## What this project expects
Check the project, then compare your machine to it.

| Item | Value (from this repo) | Where |
|---|---|---|
| .NET SDK | 10.0.401 | `global.json` |
| MAUI package version | 10.0.110 | `MauiVersion` in `src/FaceVault.App/FaceVault.App.csproj` |
| Android SDK platform | 36 (`net10.0-android36.0`) | the project's target framework |
| Working Mac (for comparison) | SDK 10.0.401, workload `maui` manifest 10.0.110 | `dotnet --version`, `dotnet workload list` |

Run `dotnet --version` and `dotnet workload list` first. If the SDK is not 10.0.401, or the `maui` manifest is not 10.0.110,
the machine is out of step with the project and the steps below are worth doing.

## Steps (macOS and Windows)
Close Visual Studio, VS Code and any running emulator first. On Windows, open PowerShell **as Administrator**.

1. **See what is installed:** `dotnet workload list`
2. **Remove the old workload:** `dotnet workload uninstall maui`
   (if it says nothing is installed, carry on)
3. **Clear leftover packs:** `dotnet workload clean`
   This removes pack folders that old installs left behind. Do not add `--all` on a Windows machine that uses Visual
   Studio's own workloads; it can remove those as well.
4. **Install the right SDK** if `dotnet --version` was wrong: install .NET SDK 10.0.401 (or a newer 10.0.x patch that
   `global.json` allows) from https://dotnet.microsoft.com/download, then open a new terminal.
5. **Install the workload again:** `dotnet workload install maui`
   This also installs the Android, iOS, Mac Catalyst and Windows pieces the MAUI workload needs. If it complains about a
   manifest, run `dotnet workload update` first.
6. **Repair if something still looks off:** `dotnet workload repair`
7. **Check:** `dotnet workload list` should show `maui` with manifest 10.0.110.

## Then clean the project
From the repo, delete the build folders and the package cache, then rebuild:

```
# PowerShell (Windows)
Get-ChildItem -Recurse -Directory -Include bin,obj src,tests,tools | Remove-Item -Recurse -Force
dotnet nuget locals all --clear
dotnet restore --force
.\src\FaceVault.App\run-android.ps1
```

```
# zsh (Mac)
find src tests tools -type d \( -name bin -o -name obj \) -prune -exec rm -rf {} +
dotnet nuget locals all --clear
dotnet restore --force
```

## Android pieces to check as well
- **JDK:** version 17 or newer. `run-android.ps1` looks for Android Studio's bundled JDK or a Microsoft/Temurin JDK 17 or 21.
  Set `JAVA_HOME_OVERRIDE` to force one.
- **Android SDK:** API 36 platform and current build-tools, installed through Android Studio's SDK Manager or
  `dotnet build -t:InstallAndroidDependencies -f net10.0-android36.0 -p:AndroidSdkDirectory=<path> -p:AcceptAndroidSDKLicenses=true`.
- **Emulator images** are separate; after the reset, start the emulator once to confirm it still launches.

## On Windows with Visual Studio
Visual Studio keeps its own copy of the workloads. If a command-line reset does not fix it, open **Visual Studio Installer**
and choose **Modify**, then make sure ".NET Multi-platform App UI development" is ticked and up to date. Use **Repair**
if the Installer offers it. Do not mix the two methods in the same session: finish one, restart, and test.

## Not sure it worked?
Build once from the command line before using the IDE:
`dotnet build src/FaceVault.App -f net10.0-android36.0`
A clean build with `0 Error(s)` means the tools and packages agree. Related build errors are in `troubleshooting.md`.

<#
.SYNOPSIS
    Compiles CoreHushNative (upgraded CoreHush.exe) and CoreHush.Tests.exe using built-in .NET Framework csc.exe.
#>
[CmdletBinding()]
param(
    [switch]$SkipRootPromote
)

$ErrorActionPreference = "Stop"

$nativeDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$repoRoot = Split-Path -Parent $nativeDir
$fxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fxDir "csc.exe"
$wpfDir = Join-Path $fxDir "WPF"

if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

$coreFiles = Get-ChildItem (Join-Path $nativeDir "CoreHush.Core") -Filter "*.cs" | ForEach-Object { $_.FullName }
$appFiles  = Get-ChildItem (Join-Path $nativeDir "CoreHush.App")  -Filter "*.cs" | ForEach-Object { $_.FullName }
$testFiles = Get-ChildItem (Join-Path $nativeDir "CoreHush.Tests") -Filter "*.cs" | ForEach-Object { $_.FullName }

$outApp  = Join-Path $nativeDir "CoreHush.exe"
$outTest = Join-Path $nativeDir "CoreHush.Tests.exe"
$icon    = Join-Path $repoRoot "app.ico"
$manifest = Join-Path $nativeDir "app.manifest"

Write-Host "[1/3] Compiling native\CoreHush.exe ..." -ForegroundColor Cyan
$appArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/warn:4",
    "/out:$outApp",
    "/win32manifest:$manifest",
    "/r:$wpfDir\PresentationFramework.dll",
    "/r:$wpfDir\PresentationCore.dll",
    "/r:$wpfDir\WindowsBase.dll",
    "/r:$fxDir\System.Xaml.dll",
    "/r:$fxDir\System.Core.dll",
    "/r:$fxDir\System.Web.Extensions.dll",
    "/r:$fxDir\System.Management.dll"
)
if (Test-Path $icon) { $appArgs += "/win32icon:$icon" }
$appArgs += $coreFiles
$appArgs += $appFiles

& $csc @appArgs
if ($LASTEXITCODE -ne 0) { throw "CoreHush.exe compilation failed (exit $LASTEXITCODE)" }

Write-Host "[2/3] Compiling native\CoreHush.Tests.exe ..." -ForegroundColor Cyan
$testArgs = @(
    "/nologo",
    "/target:exe",
    "/platform:x64",
    "/optimize+",
    "/warn:4",
    "/out:$outTest",
    "/r:$fxDir\System.Core.dll",
    "/r:$fxDir\System.Web.Extensions.dll",
    "/r:$fxDir\System.Management.dll"
)
$testArgs += $coreFiles
$testArgs += $testFiles

& $csc @testArgs
if ($LASTEXITCODE -ne 0) { throw "CoreHush.Tests.exe compilation failed (exit $LASTEXITCODE)" }

if (-not $SkipRootPromote) {
    $rootExe = Join-Path $repoRoot "CoreHush.exe"
    $legacyDir = Join-Path $nativeDir "legacy"
    $backupExe = Join-Path $legacyDir "CoreHush.launcher.bak.exe"
    if (-not (Test-Path $legacyDir)) { New-Item -ItemType Directory -Path $legacyDir -Force | Out-Null }
    if ((Test-Path $rootExe) -and -not (Test-Path $backupExe)) {
        Copy-Item -Path $rootExe -Destination $backupExe -Force
        Write-Host "  Backed up previous CoreHush.exe to native\legacy\CoreHush.launcher.bak.exe" -ForegroundColor DarkGray
    }
    Copy-Item -Path $outApp -Destination $rootExe -Force
    Write-Host "[3/3] Promoted native\CoreHush.exe -> CoreHush.exe" -ForegroundColor Green
} else {
    Write-Host "[3/3] Skipped root promote (-SkipRootPromote)." -ForegroundColor Yellow
}

$appSize = [math]::Round((Get-Item $outApp).Length / 1KB, 1)
$testSize = [math]::Round((Get-Item $outTest).Length / 1KB, 1)
Write-Host "Done! CoreHush.exe = ${appSize} KB, CoreHush.Tests.exe = ${testSize} KB" -ForegroundColor Green

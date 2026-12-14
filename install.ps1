# EfficiencyHub Automated Windows Installer & Gateway Script
# Downloads from a pinned release tag, verifies SHA-256, unblocks Mark-of-the-Web, and launches EfficiencyHub

[CmdletBinding()]
param(
    [switch]$Portable = $false
)

$ErrorActionPreference = "Stop"

$ReleaseTag = "v2.4.1"
$ExpectedSetupSha256 = "E93CCDF4392BD2BEA62CD3A5708C9FDD4B91EEC8B695EB03B03B974F320DD704"
$ExpectedZipSha256 = "09836C268C59FA41F2434BE4FEB41A971670265CE30D6739BA63FE6AFFE1C2"

function Assert-Sha256 {
    param([string]$FilePath, [string]$ExpectedHash)
    $actual = (Get-FileHash -Path $FilePath -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actual -ne $ExpectedHash.ToUpperInvariant()) {
        Remove-Item -Path $FilePath -Force -ErrorAction SilentlyContinue
        throw "SHA-256 verification failed for $FilePath (expected $ExpectedHash, got $actual)."
    }
}

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "   EfficiencyHub Automated Installation & Gateway Script  " -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

$tempDir = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), "EfficiencyHubInstall")
if (-not (Test-Path $tempDir)) {
    New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
}

if ($Portable) {
    $zipUrl = "https://github.com/smitlad01/Efficiencyhub/releases/download/$ReleaseTag/EfficiencyHub-$ReleaseTag-portable.zip"
    $zipFile = Join-Path $tempDir "EfficiencyHub-portable.zip"
    $installDir = Join-Path $env:LOCALAPPDATA "Programs\EfficiencyHub"

    Write-Host "[*] Downloading EfficiencyHub Portable ($ReleaseTag)..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri $zipUrl -OutFile $zipFile -UseBasicParsing

    Write-Host "[*] Verifying SHA-256 checksum..." -ForegroundColor Cyan
    Assert-Sha256 -FilePath $zipFile -ExpectedHash $ExpectedZipSha256

    Write-Host "[*] Unblocking file attributes..." -ForegroundColor Cyan
    Unblock-File -Path $zipFile

    Write-Host "[*] Extracting to $installDir..." -ForegroundColor Cyan
    if (Test-Path $installDir) { Remove-Item $installDir -Recurse -Force }
    Expand-Archive -Path $zipFile -DestinationPath (Split-Path $installDir -Parent) -Force

    $exePath = Join-Path $installDir "EfficiencyHub.exe"
    if (Test-Path $exePath) {
        Unblock-File -Path $exePath
        Write-Host "[✓] SHA-256 verified. Launching EfficiencyHub..." -ForegroundColor Green
        Start-Process $exePath
    }
} else {
    $setupUrl = "https://github.com/smitlad01/Efficiencyhub/releases/download/$ReleaseTag/EfficiencyHub_Setup_$ReleaseTag.exe"
    $setupFile = Join-Path $tempDir "EfficiencyHub_Setup_$ReleaseTag.exe"

    Write-Host "[*] Downloading EfficiencyHub Setup ($ReleaseTag)..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri $setupUrl -OutFile $setupFile -UseBasicParsing

    Write-Host "[*] Verifying SHA-256 checksum..." -ForegroundColor Cyan
    Assert-Sha256 -FilePath $setupFile -ExpectedHash $ExpectedSetupSha256

    Write-Host "[*] Removing Windows Zone.Identifier (Unblocking)..." -ForegroundColor Cyan
    Unblock-File -Path $setupFile

    Write-Host "[✓] SHA-256 checksum verified. Starting installer..." -ForegroundColor Green
    Start-Process -FilePath $setupFile -Verb RunAs
}

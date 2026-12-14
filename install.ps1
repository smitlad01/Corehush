# EfficiencyHub Automated Windows Installer & Gateway Script
# Downloads from a pinned release tag, verifies SHA-256, unblocks Mark-of-the-Web, and launches EfficiencyHub

[CmdletBinding()]
param(
    [switch]$Portable = $false
)

$ErrorActionPreference = "Stop"

$ReleaseTag = "v2.4.2"
$ExpectedSetupSha256 = "457A28B36E5E7602C05DB84B5F8A3FF0E8D4D79F42324E68FB004E4AC2B132BA"
$ExpectedZipSha256 = "68270DACFF23D9843FF9E5CA9FDC4DFD8F5D54750EEDE3FD65FA81F6A1EA5F3F"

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

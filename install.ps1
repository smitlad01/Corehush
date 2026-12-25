# CoreHush Automated Windows Installer & Gateway Script
# Downloads from a pinned release tag, verifies SHA-256, unblocks Mark-of-the-Web, and launches CoreHush

[CmdletBinding()]
param(
    [switch]$Portable = $false
)

$ErrorActionPreference = "Stop"

$ReleaseTag = "v2.5.3"
$ExpectedSetupSha256 = "A8472CB3FB7DF5F368CACFF3D61D5B47C5A8AD1E8BE8DC9B02E2433851EC4DBE"
$ExpectedZipSha256 = "9E3A33D10E3EEF3E6931D8194BEBC0B4DB710B00B0AC2B1FFEC7778A12AD36CB"

function Assert-Sha256 {
    param([string]$FilePath, [string]$ExpectedHash)
    $actual = (Get-FileHash -Path $FilePath -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actual -ne $ExpectedHash.ToUpperInvariant()) {
        Remove-Item -Path $FilePath -Force -ErrorAction SilentlyContinue
        throw "SHA-256 verification failed for $FilePath (expected $ExpectedHash, got $actual)."
    }
}

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "   CoreHush Automated Installation & Gateway Script  " -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

$tempDir = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), "CoreHushInstall")
if (-not (Test-Path $tempDir)) {
    New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
}

if ($Portable) {
    $zipUrl = "https://github.com/smitlad01/corehush/releases/download/$ReleaseTag/CoreHush-$ReleaseTag-portable.zip"
    $zipFile = Join-Path $tempDir "CoreHush-portable.zip"
    $installDir = Join-Path $env:LOCALAPPDATA "Programs\CoreHush"

    Write-Host "[*] Downloading CoreHush Portable ($ReleaseTag)..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri $zipUrl -OutFile $zipFile -UseBasicParsing

    Write-Host "[*] Verifying SHA-256 checksum..." -ForegroundColor Cyan
    Assert-Sha256 -FilePath $zipFile -ExpectedHash $ExpectedZipSha256

    Write-Host "[*] Unblocking file attributes..." -ForegroundColor Cyan
    Unblock-File -Path $zipFile

    Write-Host "[*] Extracting to $installDir..." -ForegroundColor Cyan
    if (Test-Path $installDir) { Remove-Item $installDir -Recurse -Force }
    Expand-Archive -Path $zipFile -DestinationPath (Split-Path $installDir -Parent) -Force

    $exePath = Join-Path $installDir "CoreHush.exe"
    if (Test-Path $exePath) {
        Unblock-File -Path $exePath
        Write-Host "[✓] SHA-256 verified. Launching CoreHush..." -ForegroundColor Green
        Start-Process $exePath
    }
} else {
    $setupUrl = "https://github.com/smitlad01/corehush/releases/download/$ReleaseTag/CoreHush_Setup_$ReleaseTag.exe"
    $setupFile = Join-Path $tempDir "CoreHush_Setup_$ReleaseTag.exe"

    Write-Host "[*] Downloading CoreHush Setup ($ReleaseTag)..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri $setupUrl -OutFile $setupFile -UseBasicParsing

    Write-Host "[*] Verifying SHA-256 checksum..." -ForegroundColor Cyan
    Assert-Sha256 -FilePath $setupFile -ExpectedHash $ExpectedSetupSha256

    Write-Host "[*] Removing Windows Zone.Identifier (Unblocking)..." -ForegroundColor Cyan
    Unblock-File -Path $setupFile

    Write-Host "[✓] SHA-256 checksum verified. Starting installer..." -ForegroundColor Green
    Start-Process -FilePath $setupFile -Verb RunAs
}

# EfficiencyHub Automated Windows Installer & Gateway Script
# Downloads from a pinned release tag, verifies SHA-256, unblocks Mark-of-the-Web, and launches EfficiencyHub

[CmdletBinding()]
param(
    [switch]$Portable = $false
)

$ErrorActionPreference = "Stop"

$ReleaseTag = "v2.4.0"
$ExpectedSetupSha256 = "9E6890E499C6887717C3B817FA95AE5C97CAB47B3FBD6348E2ADD71C1A87E0AE"
$ExpectedZipSha256 = "98C342DFD904DFB2B6154DA9171E39F224C91314107CC15D7F5EAB01139286F1"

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

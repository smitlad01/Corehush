$ErrorActionPreference = 'Stop'

# Update version, URL, and SHA256 after publishing the next security release (e.g. v2.4.2)
$packageArgs = @{
  packageName   = 'corehush'
  fileType      = 'exe'
  url64bit      = 'https://github.com/smitlad01/corehush/releases/download/v2.4.1/CoreHush_Setup_v2.4.1.exe'
  checksum64    = 'E93CCDF4392BD2BEA62CD3A5708C9FDD4B91EEC8B695EB03B03B974F320DD704'
  checksumType64= 'sha256'
  silentArgs    = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-'
  validExitCodes= @(0)
}

Install-ChocolateyPackage @packageArgs

$ErrorActionPreference = 'Stop'

# Update version, URL, and SHA256 after publishing each new release
$packageArgs = @{
  packageName   = 'corehush'
  fileType      = 'exe'
  url64bit      = 'https://github.com/smitlad01/Corehush/releases/download/v2.5.4/CoreHush_Setup_v2.5.4.exe'
  checksum64    = '4D6675354AAB14C3E32CA3F375BAA55EB24BB5B0741E8C86156779CF218AE21C'
  checksumType64= 'sha256'
  silentArgs    = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-'
  validExitCodes= @(0)
}

Install-ChocolateyPackage @packageArgs

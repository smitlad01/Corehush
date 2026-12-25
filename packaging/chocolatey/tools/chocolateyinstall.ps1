$ErrorActionPreference = 'Stop'

# Update version, URL, and SHA256 after publishing each new release
$packageArgs = @{
  packageName   = 'corehush'
  fileType      = 'exe'
  url64bit      = 'https://github.com/smitlad01/Corehush/releases/download/v2.5.2/CoreHush_Setup_v2.5.2.exe'
  checksum64    = 'A40AD8FE2B9BA5120615D93A6B3A5EE2E1B5483E7BCA2B52B4696A8CE2912E0D'
  checksumType64= 'sha256'
  silentArgs    = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-'
  validExitCodes= @(0)
}

Install-ChocolateyPackage @packageArgs

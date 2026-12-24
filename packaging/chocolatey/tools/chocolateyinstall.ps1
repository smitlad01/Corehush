$ErrorActionPreference = 'Stop'

# Update version, URL, and SHA256 after publishing each new release
$packageArgs = @{
  packageName   = 'corehush'
  fileType      = 'exe'
  url64bit      = 'https://github.com/smitlad01/Corehush/releases/download/v2.5.1/CoreHush_Setup_v2.5.1.exe'
  checksum64    = '06013CA096F5CCB1231458E69A17490C686CDA4FEBE27241DB6D0460A4AF4919'
  checksumType64= 'sha256'
  silentArgs    = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-'
  validExitCodes= @(0)
}

Install-ChocolateyPackage @packageArgs

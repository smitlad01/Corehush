$ErrorActionPreference = 'Stop'

# Update version, URL, and SHA256 after publishing each new release
$packageArgs = @{
  packageName   = 'corehush'
  fileType      = 'exe'
  url64bit      = 'https://github.com/smitlad01/Corehush/releases/download/v2.5.3/CoreHush_Setup_v2.5.3.exe'
  checksum64    = 'A8472CB3FB7DF5F368CACFF3D61D5B47C5A8AD1E8BE8DC9B02E2433851EC4DBE'
  checksumType64= 'sha256'
  silentArgs    = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-'
  validExitCodes= @(0)
}

Install-ChocolateyPackage @packageArgs

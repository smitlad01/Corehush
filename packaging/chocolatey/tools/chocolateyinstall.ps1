$ErrorActionPreference = 'Stop'

# Update version, URL, and SHA256 after publishing each new release
$packageArgs = @{
  packageName   = 'corehush'
  fileType      = 'exe'
  url64bit      = 'https://github.com/smitlad01/Corehush/releases/download/v2.5.3/CoreHush_Setup_v2.5.3.exe'
  checksum64    = '542D35D263DA6AF6840F852527872966563D1F34585F5ED44A6824D91AD439BA'
  checksumType64= 'sha256'
  silentArgs    = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-'
  validExitCodes= @(0)
}

Install-ChocolateyPackage @packageArgs

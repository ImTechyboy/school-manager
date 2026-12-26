#requires -Version 7
# Makes artifacts/SchoolManagerSetup.exe, the one file that a school gets (TASK-050). Run it on Windows.
# While the app has no public key, no licence key works in it, so no setup file is made (DEC-76).
# With -Version, which only tests of an update need, it packs the app that is already in artifacts/SchoolManager
# again under that version, as artifacts/SchoolManagerSetup-update-test.exe (TEST-130).
param([ValidatePattern('^\d+\.\d+\.\d+$')] [string] $Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$name = $(if ($Version) { 'SchoolManagerSetup-update-test' } else { 'SchoolManagerSetup' })
$setup = Join-Path $root "artifacts/$name.exe"
$app = Join-Path $root 'artifacts/SchoolManager'

# An old file must not be taken for a new one after an error.
$old = $(if ($Version) { @($setup) } else { @($setup, $app) })
Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue
if ($old | Where-Object { Test-Path $_ }) { throw 'The old files in artifacts are in use. Close them and try again.' }

$code = Get-Content (Join-Path $root 'src/SchoolManager.Domain/Licence/LicenceKey.cs') -Raw
$keys = [regex]::Matches($code, 'const\s+string\s+AppPublicKey\s*=\s*"([^"]*)"\s*;')
if ($keys.Count -ne 1) { throw 'LicenceKey.AppPublicKey was not found.' }
$key = $keys[0].Groups[1].Value
if ($key -eq '') { throw 'LicenceKey.AppPublicKey is empty, so no school could enter its licence key. No setup file was made.' }

$check = [Security.Cryptography.ECDsa]::Create()
try {
  $bytes = [Convert]::FromBase64String($key)
  $read = 0
  $check.ImportSubjectPublicKeyInfo($bytes, [ref]$read)
  if ($read -ne $bytes.Length -or $check.KeySize -ne 256) { throw 'It is another kind of key.' }
}
catch { throw 'LicenceKey.AppPublicKey is not a public key made by LicenceMaker. No setup file was made.' }
finally { $check.Dispose() }

if (-not $Version) {
  & (Join-Path $PSScriptRoot 'publish-app.ps1') -Folder $app
  $Version = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $app 'SchoolManager.Desktop.dll')).Version.ToString(3)
}
elseif (-not (Test-Path (Join-Path $app 'SchoolManager.Desktop.exe'))) { throw 'Run the script without -Version first.' }
$compiler = & (Join-Path $PSScriptRoot 'get-inno-setup.ps1')
& $compiler /Qp "/DSource=$app" "/DVersion=$Version" "/O$(Split-Path $setup)" "/F$name" (Join-Path $root 'installer/SchoolManager.iss')
if ($LASTEXITCODE -ne 0) {
  Remove-Item $setup -Force -ErrorAction SilentlyContinue
  throw 'The setup file could not be made.'
}

Write-Host "Made $setup, version $Version."
Write-Host "SHA-256: $((Get-FileHash $setup -Algorithm SHA256).Hash)"

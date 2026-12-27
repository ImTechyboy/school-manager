#requires -Version 7
# Makes artifacts/SchoolManagerSetup.exe, the one file that a school gets (TASK-050). Run it on Windows.
# While the app has no public key, no licence key works in it, so no setup file is made (DEC-76).
# With -Version, which only tests of an update need, it builds the app again with that version, into a folder of its
# own, as artifacts/SchoolManagerSetup-update-test.exe (TEST-130). The program inside knows that it is that version,
# so that it sees the data of the older one as an update and makes its backup first (BUG-236).
param([ValidatePattern('^\d+\.\d+\.\d+$')] [string] $Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$name = $(if ($Version) { 'SchoolManagerSetup-update-test' } else { 'SchoolManagerSetup' })
$setup = Join-Path $root "artifacts/$name.exe"
$app = Join-Path $root $(if ($Version) { 'artifacts/SchoolManager-update-test' } else { 'artifacts/SchoolManager' })

# An old file must not be taken for a new one after an error.
$old = @($setup, $app)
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

if ($Version) { & (Join-Path $PSScriptRoot 'publish-app.ps1') -Folder $app -Version $Version }
else { & (Join-Path $PSScriptRoot 'publish-app.ps1') -Folder $app }

# The setup file and the program inside it must say the same version.
$inside = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $app 'SchoolManager.Desktop.dll')).Version.ToString(3)
if ($Version -and $inside -ne $Version) { throw "The program inside is version $inside, not $Version." }
$Version = $inside
$compiler = & (Join-Path $PSScriptRoot 'get-inno-setup.ps1')
& $compiler /Qp "/DSource=$app" "/DVersion=$Version" "/O$(Split-Path $setup)" "/F$name" (Join-Path $root 'installer/SchoolManager.iss')
if ($LASTEXITCODE -ne 0) {
  Remove-Item $setup -Force -ErrorAction SilentlyContinue
  throw 'The setup file could not be made.'
}

Write-Host "Made $setup, version $Version."
Write-Host "SHA-256: $((Get-FileHash $setup -Algorithm SHA256).Hash)"

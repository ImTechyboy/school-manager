#requires -Version 7
# Gives the path of ISCC.exe, the compiler of Inno Setup 7.1.0. It is downloaded once into artifacts/,
# without installing anything on the PC, and used only if it is exactly the expected file.
$ErrorActionPreference = 'Stop'
$folder = Join-Path (Split-Path $PSScriptRoot) 'artifacts/inno-7.1.0'
$compiler = Join-Path $folder 'ISCC.exe'

if (-not (Test-Path $compiler)) {
  $setup = Join-Path ([IO.Path]::GetTempPath()) "innosetup-$([guid]::NewGuid().ToString('N')).exe"
  try {
    Invoke-WebRequest 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_0/innosetup-7.1.0-x64.exe' -OutFile $setup
    if ((Get-FileHash $setup -Algorithm SHA256).Hash -ne '0362a383ed217d4c4239b5933866dd96d3eb2102737da92f80f6057a4b40df2f') {
      throw 'The downloaded Inno Setup is not the expected file.'
    }
    $made = Start-Process $setup -ArgumentList '/PORTABLE=1', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/DIR=`"$folder`"" -Wait -PassThru
    if ($made.ExitCode -ne 0 -or -not (Test-Path $compiler)) { throw "Inno Setup could not be unpacked ($($made.ExitCode))." }
  }
  finally {
    Remove-Item $setup -Force -ErrorAction SilentlyContinue
  }
}

$compiler

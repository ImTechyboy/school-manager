#requires -Version 7
# Publishes the app into a folder that needs nothing installed, as it goes into the setup file.
# With -Version the program itself is built with that version, so that it knows it is the newer one (BUG-236).
param([Parameter(Mandatory)] [string] $Folder, [string] $Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot

[string[]] $more = @(); if ($Version) { $more = @("-p:Version=$Version") }
dotnet publish (Join-Path $root 'src/SchoolManager.Desktop') -c Release -r win-x64 --self-contained -o $Folder -v quiet -nologo @more
if ($LASTEXITCODE -ne 0) { throw 'The app could not be published.' }

$names = (Get-ChildItem $Folder -Recurse -File).Name
if ($names -like '*LicenceMaker*') { throw 'LicenceMaker must never be given to a school (DEC-35).' }

# Every font in the app travels with its licence.
foreach ($licence in 'OFL-Inter.txt', 'OFL-NotoSans.txt', 'OFL-NotoSansDevanagari.txt') {
  if ($names -notcontains $licence) { throw "Missing font licence: $licence" }
}

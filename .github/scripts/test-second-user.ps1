# TEST-011: a second real Windows user must need the backup password once, and never again.
# It creates that user, so run it only on GitHub's throw-away machines.
if (-not $env:GITHUB_ACTIONS) { throw 'Run this only on GitHub Actions.' }
$ErrorActionPreference = 'Stop'
$root = 'C:\Users\Public\qa011'
New-Item -ItemType Directory "$root\data" -Force | Out-Null
Copy-Item tests\SchoolManager.Data.Tests\bin\Debug\net10.0 "$root\app" -Recurse
# The same permission the installer will give (DEC-17).
icacls $root /inheritance:r /grant '*S-1-5-32-545:(OI)(CI)M' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' | Out-Null
Set-Content "$root\run.cmd" @(
  '@echo off'
  'md "%~1.tmp"'
  'set "TEMP=%~1.tmp"'
  'set "TMP=%~1.tmp"'
  "set QA_TEST011=$root\data"
  "$root\app\SchoolManager.Data.Tests.exe -method ""*Test011*"" -showLiveOutput > ""%~1"" 2>&1"
  'echo EXIT %ERRORLEVEL% >> "%~1"'
  'whoami >> "%~1"')

& cmd /c "$root\run.cmd" "$root\first.txt"
Get-Content "$root\first.txt"

$plain = [guid]::NewGuid().ToString('N') + 'aA1!'
$password = ConvertTo-SecureString $plain -AsPlainText -Force
New-LocalUser qa-second -Password $password | Out-Null
Add-LocalGroupMember -SID S-1-5-32-545 -Member qa-second -ErrorAction SilentlyContinue
$login = [pscredential]::new("$env:COMPUTERNAME\qa-second", $password)
foreach ($run in 'second', 'third') {
  Start-Process cmd.exe -ArgumentList "/c $root\run.cmd $root\$run.txt" -Credential $login -LoadUserProfile -WorkingDirectory $root -Wait
  Get-Content "$root\$run.txt"
}
icacls "$root\data\keys"
Get-ChildItem "$root\data\keys" | Format-Table Name, Length

$first = Get-Content "$root\first.txt" -Raw
$second = Get-Content "$root\second.txt" -Raw
if ($first -notmatch 'FIRST USER: copies saved' -or $first -notmatch 'EXIT 0') { throw 'First user failed.' }
if ($second -notmatch 'SECOND USER: refused without the password, opened with it' -or $second -notmatch 'EXIT 0') { throw 'Second user failed.' }
$third = Get-Content "$root\third.txt" -Raw
if ($third -notmatch 'Opened silently' -or $third -match 'SECOND USER' -or $third -notmatch 'EXIT 0') { throw 'Second user, second start failed.' }

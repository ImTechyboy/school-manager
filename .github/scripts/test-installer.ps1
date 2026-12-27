# TASK-050: makes the real setup file, then installs, updates and uninstalls with setup files made for this
# check only (DEC-76). Those are deleted. The real setup files stay in artifacts.
# It installs the app and makes a Windows user, so run it only on GitHub's throw-away machines.
if (-not $env:GITHUB_ACTIONS) { throw 'Run this only on GitHub Actions.' }
$ErrorActionPreference = 'Stop'
$work = Join-Path $env:RUNNER_TEMP 'installer'
$app = 'C:\Program Files\SchoolManager'
$exe = "$app\SchoolManager.Desktop.exe"
$data = 'C:\ProgramData\SchoolManager'
$folders = $data, "$data\data", "$data\keys", "$data\backups", "$data\logs"
$everyone = [Security.Principal.SecurityIdentifier]'S-1-5-32-545'

Add-Type -Namespace Win -Name Forms -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string type, string title);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string title);
[DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr window);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr one, string two);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool PostMessage(IntPtr window, uint message, IntPtr one, IntPtr two);
'@

function Check([bool] $right, [string] $what) {
  if (-not $right) { throw "Wrong: $what" }
  Write-Host "OK: $what"
}

function WaitFor([scriptblock] $ready, [string] $what, [int] $seconds = 60) {
  $end = (Get-Date).AddSeconds($seconds)
  while ((Get-Date) -lt $end) {
    $found = & $ready
    if ($found) { return $found }
    Start-Sleep -Milliseconds 300
  }
  throw "Waited too long for: $what"
}

function RunSilent([string] $file) {
  $log = "$work\run.log"
  Remove-Item $log -ErrorAction SilentlyContinue
  $run = Start-Process $file -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$log" -PassThru
  if (-not $run.WaitForExit(240000)) { Get-Content $log -Tail 40; throw "$file did not end." }
  Write-Host "$(Split-Path $file -Leaf) ended with $($run.ExitCode)"
  if ($run.ExitCode -ne 0 -and (Test-Path $log)) { Get-Content $log -Tail 12 | Out-Host }
  $run.ExitCode
}

function InstalledVersion {
  $keys = Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' |
    Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -eq 'School Manager' }
  if (@($keys).Count -gt 1) { throw 'School Manager is listed more than once.' }
  if ($keys) { $keys.DisplayVersion } else { 'none' }
}

function AllMayChange([string] $folder) {
  $rules = (Get-Acl $folder).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
  [bool]($rules | Where-Object {
    $_.IdentityReference -eq $everyone -and $_.AccessControlType -eq 'Allow' -and
    ($_.FileSystemRights -band 'Modify') -eq 'Modify' -and
    $_.InheritanceFlags -eq 'ContainerInherit, ObjectInherit' -and $_.PropagationFlags -eq 'None' })
}

function IsRunning {
  $mutex = $null
  $open = [Threading.Mutex]::TryOpenExisting('Global\SchoolManager.Running', [ref]$mutex)
  if ($open) { $mutex.Dispose() }
  $open
}

function OpenForm {
  Start-Process "$app\unins000.exe"
  WaitFor { $w = [Win.Forms]::FindWindow([NullString]::Value, 'Remove School Manager'); if ($w -ne 0) { $w } } 'the question before removing'
}

function Part([IntPtr] $form, [string] $type, [string] $title) {
  # Form texts hold an & before the letter for the keyboard. A null title finds the first of its type.
  # The window can be there a moment before its buttons are, so they are waited for.
  $name = $(if ($title) { $title } else { [NullString]::Value })
  WaitFor { $found = [Win.Forms]::FindWindowEx($form, 0, $type, $name); if ($found -ne 0) { $found } } "the $type '$title'"
}

function Press([IntPtr] $button) { [void][Win.Forms]::PostMessage($button, 0xF5, 0, 0) }

function Answer([string] $what, [uint32] $message, [int] $button) {
  $title = 'School Manager Uninstall'
  $box = WaitFor { $w = [Win.Forms]::FindWindow('#32770', $title); if ($w -ne 0) { $w } } $what
  Start-Sleep -Milliseconds 500
  [void][Win.Forms]::PostMessage($box, $message, $button, 0)
  WaitFor { [Win.Forms]::FindWindow('#32770', $title) -ne $box } "$what to close" | Out-Null
}

New-Item -ItemType Directory $work | Out-Null

try {
  # A copy of the script, with a source file that has an empty key, stops.
  $copy = "$work\empty"
  New-Item -ItemType Directory "$copy\build", "$copy\src\SchoolManager.Domain\Licence" | Out-Null
  Copy-Item ./build/build-installer.ps1 "$copy\build"
  Set-Content "$copy\src\SchoolManager.Domain\Licence\LicenceKey.cs" 'public const string AppPublicKey = "";'
  $refused = ''
  try { & "$copy\build\build-installer.ps1" } catch { $refused = $_.Exception.Message }
  Check ($refused -like 'LicenceKey.AppPublicKey is empty*') 'the build script stops while the key is empty'
  Check (-not (Test-Path "$copy\artifacts\SchoolManagerSetup.exe")) 'no setup file was made'

  # The real script makes the one file that a school gets (TASK-050 part 2). It stays in artifacts, with a
  # second one of a higher version, for the tests on real PCs.
  & ./build/build-installer.ps1
  Check (Test-Path artifacts/SchoolManagerSetup.exe) 'the real setup file is made'
  Check (-not (Get-ChildItem artifacts/SchoolManager -Recurse -Filter '*LicenceMaker*')) 'it was not given LicenceMaker'
  $real = [version](Get-Item artifacts/SchoolManagerSetup.exe).VersionInfo.FileVersion.Trim()
  & ./build/build-installer.ps1 -Version "$($real.Major).$($real.Minor).$($real.Build + 1)"
  Check ((Test-Path artifacts/SchoolManagerSetup-update-test.exe) -and (Test-Path artifacts/SchoolManagerSetup.exe)) 'a setup file for the update test is made beside it'

  # The program inside the update-test file must know that it is the newer version (BUG-236), or an update makes no backup.
  $newer = (Get-Item artifacts/SchoolManagerSetup-update-test.exe).VersionInfo.FileVersion.Trim()
  $inside = [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path artifacts/SchoolManager-update-test/SchoolManager.Desktop.dll)).Version.ToString(3)
  Check ($newer -eq "$($real.Major).$($real.Minor).$($real.Build + 1)" -and $inside -eq $newer) 'the program in the update-test file has the version of that setup file'
  Check ($real.ToString(3) -ne $inside -and [version]$inside -gt $real) 'and it is higher than the real one'

  & ./build/publish-app.ps1 -Folder "$work\app"
  $compiler = & ./build/get-inno-setup.ps1

  New-Item -ItemType Directory "$work\wrong" | Out-Null
  Set-Content "$work\wrong\SchoolManager.Desktop.exe", "$work\wrong\LicenceMaker.exe" 'x'
  & $compiler /Qp "/DSource=$work\wrong" /DVersion=1.0.0 "/O$work\wrong" installer\SchoolManager.iss 2>&1 | Out-Host
  Check ($LASTEXITCODE -ne 0 -and -not (Test-Path "$work\wrong\SchoolManagerSetup.exe")) 'LicenceMaker cannot be packed'

  foreach ($version in '0.9.0', '1.0.0', '1.0.1') {
    & $compiler /Qp "/DSource=$work\app" "/DVersion=$version" /DPacking=zip/1 "/O$work" "/Fsetup-$version" installer\SchoolManager.iss
    if ($LASTEXITCODE -ne 0) { throw 'The script does not compile.' }
  }

  # A link that another Windows user left in place of the data folder.
  Check (-not (Test-Path $data)) 'this PC has no school yet'
  New-Item -ItemType Directory "$work\elsewhere" | Out-Null
  New-Item -ItemType Junction $data -Target "$work\elsewhere" | Out-Null
  Check ((RunSilent "$work\setup-1.0.0.exe") -ne 0 -and (InstalledVersion) -eq 'none') 'a link in place of the data folder is refused'
  Check (-not (AllMayChange "$work\elsewhere") -and -not (Get-ChildItem "$work\elsewhere")) 'the folder behind the link was not touched'
  [IO.Directory]::Delete($data)

  # Install.
  Check ((RunSilent "$work\setup-1.0.0.exe") -eq 0 -and (InstalledVersion) -eq '1.0.0') 'it installs'
  Check ((Test-Path $exe) -and -not (Get-ChildItem $app -Recurse -Include '*.pdb', '*LicenceMaker*')) 'only the program is there'
  $links = 'C:\ProgramData\Microsoft\Windows\Start Menu\Programs\School Manager.lnk', 'C:\Users\Public\Desktop\School Manager.lnk'
  Check (-not ($links | Where-Object { -not (Test-Path $_) })) 'it is in the Start menu and on the desktop'
  foreach ($folder in $folders) { Check (AllMayChange $folder) "every Windows user may change $folder" }

  # A second Windows user without administrator rights.
  foreach ($folder in $folders) { Set-Content "$folder\first.txt" 'first' }
  $plain = [guid]::NewGuid().ToString('N') + 'aA1!'
  $password = ConvertTo-SecureString $plain -AsPlainText -Force
  New-LocalUser qa-setup -Password $password | Out-Null
  Add-LocalGroupMember -SID S-1-5-32-545 -Member qa-setup -ErrorAction SilentlyContinue
  $login = [pscredential]::new("$env:COMPUTERNAME\qa-setup", $password)
  $script = 'C:\Users\Public\qa-setup.cmd'
  Set-Content $script (@('@echo off') + ($folders | ForEach-Object {
        "echo second>""$_\first.txt"" || exit 1"
        "echo second>""$_\second.txt"" || exit 2" }) + @(
      "echo second>""$app\second.txt"" && exit 3"
      'exit 0'))
  $second = Start-Process cmd.exe -ArgumentList "/c $script" -Credential $login -LoadUserProfile -WorkingDirectory C:\Users\Public -Wait -PassThru
  Check ($second.ExitCode -eq 0) "a second user may change the data and not the program (result $($second.ExitCode))"
  Check (-not ($folders | Where-Object { (Get-Content "$_\first.txt").Trim() -ne 'second' })) 'the second user changed the files of the first'
  $folders | ForEach-Object { Remove-Item "$_\first.txt", "$_\second.txt" }

  $theirs = Start-Process $exe -Credential $login -LoadUserProfile -WorkingDirectory $app -PassThru
  WaitFor { IsRunning } 'the app of the second user' | Out-Null
  Start-Sleep -Seconds 5
  $theirs.Refresh()
  Check (-not $theirs.HasExited) 'the app runs for the second user'
  Stop-Process -Id $theirs.Id -Force
  WaitFor { -not (IsRunning) } 'the app of the second user to end' | Out-Null

  # Update while the app is open. A permission that somebody took away comes back.
  Set-Content "$data\data\keep.txt" 'keep'
  icacls "$data\data" /inheritance:d | Out-Null
  icacls "$data\data" /remove:g '*S-1-5-32-545' | Out-Null
  Check (-not (AllMayChange "$data\data")) 'the permission is gone before the update'
  $mine = Start-Process $exe -PassThru
  WaitFor { $mine.Refresh(); $mine.MainWindowHandle -ne 0 } 'the first window of the app' | Out-Null
  Check ((RunSilent "$work\setup-1.0.1.exe") -eq 0 -and (InstalledVersion) -eq '1.0.1') 'it updates while the app is open'
  Check $mine.HasExited 'the update closed the app'
  Check (AllMayChange "$data\data") 'the update gave the permission back'
  Check ((Get-Content "$data\data\keep.txt") -eq 'keep') 'the update kept the data'

  # An app that setup cannot close, as that of another Windows user.
  $holder = [Threading.Mutex]::new($false, 'Global\SchoolManager.Running')
  $before = (Get-Item $exe).LastWriteTimeUtc, (Get-Item "$app\unins000.dat").LastWriteTimeUtc
  Check ((RunSilent "$work\setup-1.0.1.exe") -ne 0) 'setup stops if the app stays open'
  Check ((RunSilent "$app\unins000.exe") -ne 0 -and (Test-Path $exe)) 'so does the uninstall'
  $holder.Dispose()
  Check (-not (Compare-Object $before ((Get-Item $exe).LastWriteTimeUtc, (Get-Item "$app\unins000.dat").LastWriteTimeUtc))) 'nothing was changed'

  # An older setup file.
  foreach ($old in '1.0.0', '0.9.0') {
    Check ((RunSilent "$work\setup-$old.exe") -ne 0 -and (InstalledVersion) -eq '1.0.1') "version $old does not replace 1.0.1"
  }

  # Uninstall: silently the data stays.
  Check ((RunSilent "$app\unins000.exe") -eq 0) 'it uninstalls'
  WaitFor { -not (Test-Path $app) } 'the program folder to go' | Out-Null
  Check ((InstalledVersion) -eq 'none' -and -not ($links | Where-Object { Test-Path $_ })) 'the program is gone'
  Check ((Get-Content "$data\data\keep.txt") -eq 'keep') 'the data stays'

  # Uninstall with the question.
  Check ((RunSilent "$work\setup-1.0.1.exe") -eq 0 -and (Test-Path "$data\data\keep.txt")) 'it installs again over the kept data'
  $form = OpenForm
  Press (Part $form 'TNewButton' 'Cancel')
  WaitFor { [Win.Forms]::FindWindow([NullString]::Value, 'Remove School Manager') -eq 0 } 'the question to close' | Out-Null
  Check ((Test-Path $exe) -and (Test-Path "$data\data\keep.txt")) 'Cancel removes nothing'

  $form = OpenForm
  $remove = Part $form 'TNewButton' '&Remove'
  $word = Part $form 'TNewEdit' ''
  Check ([Win.Forms]::IsWindowEnabled($remove) -and -not [Win.Forms]::IsWindowEnabled($word)) 'without the tick only the program is removed'
  Press (Part $form 'TNewCheckBox' '')
  WaitFor { [Win.Forms]::IsWindowEnabled($word) } 'the box for DELETE' | Out-Null
  Check (-not [Win.Forms]::IsWindowEnabled($remove)) 'the tick alone is not enough'
  [void][Win.Forms]::SendMessage($word, 0xC, 0, 'delete')
  Check (-not [Win.Forms]::IsWindowEnabled($remove)) 'small letters are not enough'
  [void][Win.Forms]::SendMessage($word, 0xC, 0, 'DELETE')
  Check ([Win.Forms]::IsWindowEnabled($remove)) 'the tick and DELETE are enough'
  Press $remove
  Answer 'the last question' 0x111 6
  # A message with only OK is closed as by its cross.
  Answer 'the message at the end' 0x10 0
  WaitFor { -not (Test-Path $app) } 'the program folder to go' | Out-Null
  Check (-not (Test-Path $data)) 'the data is deleted'
}
finally {
  Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
  if (Test-Path $work) { throw 'The setup files of this check could not be deleted.' }
}

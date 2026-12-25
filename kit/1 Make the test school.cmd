@echo off
cd /d "%~dp0"
Tools\TestSchool.exe > "%TEMP%\sm-test.txt"
if errorlevel 1 (
  type "%TEMP%\sm-test.txt"
) else (
  copy /y "%TEMP%\sm-test.txt" "Test passwords.txt" >nul
  icacls "%ProgramData%\SchoolManager" /grant *S-1-5-32-545:^(OI^)^(CI^)M /T /Q >nul || echo Step H will not work on this PC.
  type "Test passwords.txt"
  echo.
  echo These made-up passwords are also in the file "Test passwords.txt".
)
del "%TEMP%\sm-test.txt"
echo.
if not "%1"=="nopause" pause

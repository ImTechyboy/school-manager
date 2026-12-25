@echo off
cd /d "%~dp0"
Tools\TestSchool.exe > "%TEMP%\sm-test.txt"
if errorlevel 1 (
  type "%TEMP%\sm-test.txt"
) else (
  copy /y "%TEMP%\sm-test.txt" "Test passwords.txt" >nul
  type "Test passwords.txt"
  echo.
  echo These made-up passwords are also in the file "Test passwords.txt".
)
del "%TEMP%\sm-test.txt"
echo.
if not "%1"=="nopause" pause

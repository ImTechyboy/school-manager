@echo off
setlocal
title School Manager - make my signing key
set "TOOL=%~dp0LicenceMaker.exe"
set "FOLDER=%USERPROFILE%\SchoolManagerKey"
set "SECRET=%FOLDER%\PRIVATE-KEY-never-share.pem"
set "SAFE=%~dp0SAFE-TO-SEND.txt"

if not exist "%TOOL%" (
  echo LicenceMaker.exe was not found. Extract the whole zip first, then try again.
  goto end
)
if exist "%SECRET%" goto already
if not exist "%FOLDER%" mkdir "%FOLDER%"

"%TOOL%" new-keys "%SECRET%" > "%SAFE%.tmp"
if errorlevel 1 goto failed
"%TOOL%" make "%SECRET%" "School Manager Test School" >> "%SAFE%.tmp"
if errorlevel 1 goto failed
findstr /v /b /c:"Private key saved" "%SAFE%.tmp" > "%SAFE%"
del "%SAFE%.tmp"

echo.
echo Done. Two files were made:
echo.
echo   1. SECRET. Never send it to anyone:
echo      %SECRET%
echo   2. Safe to send back:
echo      %SAFE%
echo.
echo Now copy the SECRET file to two USB sticks, as the README says.
goto end

:already
echo You already have a signing key, so nothing was changed.
echo It is in: %FOLDER%
goto end

:failed
if exist "%SAFE%.tmp" del "%SAFE%.tmp"
echo.
echo It did not work. Send a photo of this window. Do not send any file.

:end
echo.
pause

@echo off
setlocal
if exist "%~dp0publish\win-x64\ClipPress.App.exe" (
    start "" "%~dp0publish\win-x64\ClipPress.App.exe" %*
    exit /b 0
)
if exist "%~dp0src\ClipPress.App\bin\Release\net6.0-windows\ClipPress.App.exe" (
    start "" "%~dp0src\ClipPress.App\bin\Release\net6.0-windows\ClipPress.App.exe" %*
    exit /b 0
)
start "" "%~dp0src\ClipPress.App\bin\Debug\net6.0-windows\ClipPress.App.exe" %*

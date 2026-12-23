@echo off
rem Builds AirPodsHandoff.exe with the C# compiler that ships inside Windows. Nothing to install.
cd /d "%~dp0"
taskkill /im AirPodsHandoff.exe >nul 2>&1
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /out:AirPodsHandoff.exe /win32icon:src\app.ico /win32manifest:src\app.manifest /r:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll src\*.cs
if errorlevel 1 (echo Build failed.) else (echo Built AirPodsHandoff.exe)
pause

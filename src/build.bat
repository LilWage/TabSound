@echo off
rem Builds TabSound.exe (in this folder) with the compiler that comes with Windows.
cd /d "%~dp0"
rem on GitHub, a release's tag (like v1.2) is the version
if "%GITHUB_REF_TYPE%"=="tag" >version.txt echo %GITHUB_REF_NAME%
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize /highentropyva+ /target:winexe /main:TabSound.Program /out:TabSound.exe /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Security.dll /r:System.IO.Compression.dll /win32icon:TabSound.ico /resource:TabSound.ico,TabSound.ico /resource:sound.wav,sound.wav /resource:version.txt,version.txt TabSound.cs Updater.cs
if errorlevel 1 (pause & exit /b 1)

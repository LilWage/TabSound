@echo off
rem Builds PartySoundboard.exe (in this folder) with the compiler that comes with Windows.
cd /d "%~dp0"
rem on GitHub, a release's tag (like v2.0) is the version
if "%GITHUB_REF_TYPE%"=="tag" >version.txt echo %GITHUB_REF_NAME%
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize /highentropyva+ /target:winexe /main:PartySoundboard.Program /out:PartySoundboard.exe /win32icon:PartySoundboard.ico /win32manifest:PartySoundboard.manifest /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:Accessibility.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Security.dll /r:System.IO.Compression.dll /resource:PartySoundboard.ico,PartySoundboard.ico /resource:sound.wav,sound.wav /resource:version.txt,version.txt Net.cs Sharing.cs Pieces.cs Sounds.cs Convert.cs Vorbis.cs Keys.cs Look.cs Dashboard.cs History.cs Picture.cs Film.cs SoundsWindow.cs MainWindow.cs Updater.cs
if errorlevel 1 (pause & exit /b 1)

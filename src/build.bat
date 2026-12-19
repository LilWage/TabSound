@echo off
rem Builds PartySoundboard.exe (in this folder) with the compiler that comes with Windows.
cd /d "%~dp0"
rem on GitHub, a release's tag (like v2.0) is the version
if "%GITHUB_REF_TYPE%"=="tag" >version.txt echo %GITHUB_REF_NAME%
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize /highentropyva+ /target:winexe /main:PartySoundboard.Program /out:PartySoundboard.exe /win32icon:PartySoundboard.ico /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:Accessibility.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Security.dll /r:System.IO.Compression.dll /resource:PartySoundboard.ico,PartySoundboard.ico /resource:sound.wav,sound.wav /resource:Inter-Regular.ttf,Inter-Regular.ttf /resource:Inter-SemiBold.ttf,Inter-SemiBold.ttf /resource:version.txt,version.txt Net.cs Sharing.cs Sounds.cs Convert.cs Vorbis.cs Keys.cs Look.cs Dashboard.cs SoundsWindow.cs MainWindow.cs Updater.cs
if errorlevel 1 (pause & exit /b 1)

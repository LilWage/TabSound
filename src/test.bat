@echo off
rem Builds and runs the checks. "test.bat online" also uses the real relay and GitHub; "test.bat nosound" is
rem for PCs without a sound card; "test.bat pictures" saves how the window looks at every scale.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize /target:exe /main:PartySoundboard.Tests /out:Tests.exe /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:Accessibility.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Security.dll /r:System.IO.Compression.dll /resource:PartySoundboard.ico,PartySoundboard.ico /resource:sound.wav,sound.wav /resource:version.txt,version.txt Net.cs Sharing.cs Pieces.cs Sounds.cs Convert.cs Vorbis.cs Keys.cs Look.cs Dashboard.cs History.cs Picture.cs Film.cs SoundsWindow.cs MainWindow.cs Updater.cs Tests.cs Tests2.cs
if errorlevel 1 (pause & exit /b 1)
"%~dp0Tests.exe" %*
set RESULT=%ERRORLEVEL%
pause
exit /b %RESULT%

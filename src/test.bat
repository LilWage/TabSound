@echo off
rem Builds and runs the checks. "test.bat online" also uses the real relay; "test.bat nosound" is for PCs
rem without a sound card.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize /target:exe /main:TabSound.Tests /out:Tests.exe /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Security.dll TabSound.cs Tests.cs
if errorlevel 1 (pause & exit /b 1)
"%~dp0Tests.exe" %*
set RESULT=%ERRORLEVEL%
pause
exit /b %RESULT%

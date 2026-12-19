@echo off
rem Builds TabSound.exe (in this folder) with the compiler that comes with Windows.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize /highentropyva+ /target:winexe /main:TabSound.Program /out:TabSound.exe /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Security.dll /win32icon:TabSound.ico /resource:TabSound.ico,TabSound.ico TabSound.cs
if errorlevel 1 (pause & exit /b 1)

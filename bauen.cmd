@echo off
setlocal
cd /d "%~dp0"
set "V="
for /f "usebackq tokens=1 delims= " %%a in ("VERSION") do if not defined V set "V=%%a"
if not defined V set "V=0.0.0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" ( echo C#-Compiler von Windows nicht gefunden.> build-log.txt & exit /b 1 )
set "RES="
if exist logo.png set "RES=/resource:logo.png,DruckManager.logo.png"
> src\Version.g.cs echo namespace DruckManager { public static class AppVersion { public const string Wert = "%V%"; } }
"%CSC%" /nologo /target:winexe /codepage:65001 /optimize+ /nowarn:168,219,414,649,1998 /win32icon:app.ico /out:"3D-Druck-Manager.exe" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Xml.dll /r:System.Web.Extensions.dll %RES% src\*.cs > build-log.txt 2>&1
exit /b %errorlevel%

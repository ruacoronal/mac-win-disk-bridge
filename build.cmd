@echo off
rem Builds "Mac+Win Disk Bridge" with the C# compiler that ships with Windows.
rem Usage: build.cmd [output.exe]      (default: dist\MacWinDiskBridge.exe)
rem The installer is written next to it with "-Setup" added to the name.
setlocal
cd /d "%~dp0"
set "OUT=%~1"
if "%OUT%"=="" set "OUT=dist\MacWinDiskBridge.exe"
for %%F in ("%OUT%") do set "SETUP=%%~dpnF-Setup.exe"
if not exist dist mkdir dist
set "NET=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
"%NET%\csc.exe" /nologo /codepage:65001 /optimize+ /warn:4 /warnaserror+ /target:winexe /platform:anycpu "/out:%OUT%" ^
 /win32icon:src\app.ico /win32manifest:src\app.manifest /resource:src\Arayuz.xaml,Arayuz.xaml /resource:src\app.ico,app.ico ^
 "/lib:%NET%\WPF" /r:System.dll,System.Core.dll,System.Xml.dll,System.Xaml.dll,System.ServiceProcess.dll,WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,UIAutomationTypes.dll ^
 src\*.cs
if errorlevel 1 exit /b 1
"%NET%\csc.exe" /nologo /codepage:65001 /optimize+ /warn:4 /warnaserror+ /target:winexe /platform:anycpu "/out:%SETUP%" ^
 /win32icon:src\app.ico /win32manifest:src\app.manifest "/resource:%OUT%,app.exe" /resource:src\app.ico,app.ico /resource:setup\SetupWindow.xaml,SetupWindow.xaml ^
 "/lib:%NET%\WPF" /r:System.dll,System.Core.dll,System.Xaml.dll,WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll ^
 setup\*.cs src\Ayarlar.cs
exit /b %ERRORLEVEL%

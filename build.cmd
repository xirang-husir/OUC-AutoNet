@echo off
setlocal
set "output=%~dp0"
if not "%~1"=="" set "output=%~f1"
if not exist "%output%" mkdir "%output%" || exit /b 1
pushd "%~dp0" || exit /b 1
set "fx=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
if exist "%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
set "md=%SystemRoot%\System32\WinMetadata"
set "opts=/nologo /target:winexe /platform:anycpu /optimize+ /warnaserror+ /codepage:65001 /win32manifest:src\admin.manifest"
set "refs=/r:System.Windows.Forms.dll,System.Drawing.dll,System.Security.dll,System.Web.Extensions.dll,Microsoft.CSharp.dll"
set "shared=src\Settings.cs src\Startup.cs"

"%fx%\csc.exe" %opts% %refs% /out:"%output%\OUC-AutoNet-Setup.exe" ^
  /r:"%md%\Windows.Networking.winmd" /r:"%md%\Windows.Foundation.winmd" ^
  /r:"%fx%\System.Runtime.dll" /r:"%fx%\System.Runtime.InteropServices.WindowsRuntime.dll" ^
  %shared% src\Wifi.cs src\Portal.cs src\Connect.cs src\Setup.cs
if errorlevel 1 goto failed
"%fx%\csc.exe" %opts% %refs% /out:"%output%\OUC-AutoNet-Remove.exe" %shared% src\Remove.cs
if errorlevel 1 goto failed
popd
exit /b 0

:failed
popd
exit /b 1

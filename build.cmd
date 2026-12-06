@echo off
setlocal
rem Builds bin\CrystalUI.exe and bin\CrystalUI-Setup.exe with the Roslyn compiler from
rem Visual Studio Build Tools, against the .NET Framework 4.8 that ships with Windows.

set "CSC="
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if exist "%VSWHERE%" (
  for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.Component.MSBuild -find MSBuild\**\Bin\Roslyn\csc.exe`) do set "CSC=%%i"
)
if not defined CSC (
  echo [error] C# compiler not found. Install "Visual Studio Build Tools" with the .NET desktop workload.
  exit /b 1
)

set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "WPF=%FW%\WPF"
set "ROOT=%~dp0"
if not exist "%ROOT%bin" mkdir "%ROOT%bin"
set "ICON=%ROOT%assets\branding\crystalui.ico"
set "FONTS=%ROOT%assets\fonts"
set REFS=-r:"%FW%\mscorlib.dll" -r:"%FW%\System.dll" -r:"%FW%\System.Core.dll" -r:"%FW%\System.Xaml.dll" -r:"%FW%\Microsoft.CSharp.dll" -r:"%WPF%\PresentationCore.dll" -r:"%WPF%\PresentationFramework.dll" -r:"%WPF%\WindowsBase.dll"
set FLAGS=-nologo -noconfig -nostdlib+ -target:winexe -platform:x64 -optimize+ -langversion:latest -nowarn:1701,1702 -win32manifest:"%ROOT%src\app.manifest" -win32icon:"%ICON%"

if /i "%~1"=="setup" goto setup

rem WebView2 SDK: the browser behind the Claude/ChatGPT sign-in, fetched once from nuget.org
set "WV=1.0.4370.26"
set "WVDIR=%ROOT%lib\webview2-%WV%"
set "WVCORE=%WVDIR%\lib\net462\Microsoft.Web.WebView2.Core.dll"
set "WVLOADER=%WVDIR%\runtimes\win-x64\native\WebView2Loader.dll"
if exist "%WVCORE%" goto wvready
if not exist "%WVDIR%" mkdir "%WVDIR%"
"%WINDIR%\System32\curl.exe" -sSL -o "%WVDIR%\pkg.zip" "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/%WV%/microsoft.web.webview2.%WV%.nupkg"
if errorlevel 1 exit /b 1
"%WINDIR%\System32\tar.exe" -xf "%WVDIR%\pkg.zip" -C "%WVDIR%" lib/net462/Microsoft.Web.WebView2.Core.dll runtimes/win-x64/native/WebView2Loader.dll
if errorlevel 1 exit /b 1
:wvready

"%CSC%" %FLAGS% -out:"%ROOT%bin\CrystalUI.exe" ^
  -resource:"%FONTS%\Manrope-Bold.ttf",Manrope-Bold.ttf -resource:"%FONTS%\Manrope-SemiBold.ttf",Manrope-SemiBold.ttf ^
  -resource:"%WVCORE%",WebView2.Core.dll -resource:"%WVLOADER%",WebView2Loader.dll ^
  %REFS% -r:"%WVCORE%" -r:"%FW%\System.Drawing.dll" -r:"%FW%\System.Web.Extensions.dll" -r:"%FW%\System.Management.dll" -r:"%FW%\System.Runtime.dll" ^
  -r:"%WINDIR%\System32\WinMetadata\Windows.Foundation.winmd" -r:"%WINDIR%\System32\WinMetadata\Windows.Media.winmd" -r:"%WINDIR%\System32\WinMetadata\Windows.Storage.winmd" "%ROOT%src\*.cs"
if errorlevel 1 exit /b 1
echo OK: bin\CrystalUI.exe

if /i "%~1"=="app" exit /b 0

:setup
"%CSC%" %FLAGS% -out:"%ROOT%bin\CrystalUI-Setup.exe" ^
  -resource:"%ROOT%bin\CrystalUI.exe",CrystalUI.exe -resource:"%ROOT%assets\branding\crystalui-icon-1024.png",icon.png ^
  %REFS% "%ROOT%setup\*.cs"
if errorlevel 1 exit /b 1
echo OK: bin\CrystalUI-Setup.exe

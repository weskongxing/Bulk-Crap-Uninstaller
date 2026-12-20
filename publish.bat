@echo off
setlocal EnableExtensions

rem Fluent Uninstaller (FU) v0.7.8 — WinUI 3 Unpackaged Release Publisher
rem Release or Debug (override with FU_CONFIG or legacy BCU_CONFIG)
set "config=Release"
if defined BCU_CONFIG set "config=%BCU_CONFIG%"
if defined FU_CONFIG set "config=%FU_CONFIG%"

set "noPause=0"
if /i "%CI%"=="true" set "noPause=1"
if /i "%~1"=="--no-pause" set "noPause=1"

set "msbuild="
call :findMsbuild
if not defined msbuild (
	echo Failed to locate MSBuild.exe. Install Visual Studio Build Tools or update publish.bat.
	call :maybePause
	exit /b 1
)
echo Using MSBuild: %msbuild%

set "rootDir=%CD%"
set "solutionDir=%rootDir%\source"
set "winUiProj=%solutionDir%\BulkCrapUninstaller.WinUI\BulkCrapUninstaller.WinUI.csproj"
set "launcherProj=%solutionDir%\BCU-launcher\BCU-launcher.vcxproj"

set "publishPortable=%rootDir%\bin\publish"
set "publishFrameworkDep=%rootDir%\bin\publish-framework-dependent"
set "launcherDir=%rootDir%\bin\launcher"

set "netVerFull=net8.0-windows10.0.26100.0"

if not exist "%winUiProj%" (
	echo ERROR: Could not find WinUI 3 project at "%winUiProj%".
	call :maybePause
	exit /b 1
)

for %%D in ("%publishPortable%" "%publishFrameworkDep%" "%launcherDir%") do (
	if exist "%%~D" (
		rmdir /q /s "%%~D"
		if errorlevel 1 (call :maybePause & exit /b 1)
	)
)

rem --- Build native Win32 architecture-dispatching launcher once ----------------
echo ====== Building BCU-launcher (Win32) ======
call :buildLauncher
if errorlevel 1 (call :maybePause & exit /b 1)

rem --- 1. Portable Self-Contained (x64 & ARM64, WindowsAppSDKSelfContained=true)
rem Note: WinUI 3 Unpackaged does not support Any CPU; publish explicit x64 & ARM64.
set "variantName=Portable (Self-Contained)"
set "publishRoot=%publishPortable%"
set "selfContained=True"
set "winAppSdkSelfContained=true"

set "platform=x64"
call :publishArch
if errorlevel 1 (call :maybePause & exit /b 1)

set "platform=ARM64"
call :publishArch
if errorlevel 1 (call :maybePause & exit /b 1)

call :finalizeBundle "%publishPortable%"
if errorlevel 1 (call :maybePause & exit /b 1)

rem --- 2. Framework-Dependent (x64 & ARM64, requires .NET 8 + Windows App Runtime 1.8)
set "variantName=Framework-Dependent"
set "publishRoot=%publishFrameworkDep%"
set "selfContained=False"
set "winAppSdkSelfContained=false"

set "platform=x64"
call :publishArch
if errorlevel 1 (call :maybePause & exit /b 1)

set "platform=ARM64"
call :publishArch
if errorlevel 1 (call :maybePause & exit /b 1)

call :finalizeBundle "%publishFrameworkDep%"
if errorlevel 1 (call :maybePause & exit /b 1)

if exist "%launcherDir%" rmdir /q /s "%launcherDir%"

echo.
echo ====== Publishing Fluent Uninstaller (FU) v0.7.8 finished! ======
echo   Portable (Self-Contained) : %publishPortable%
echo   Framework-Dependent       : %publishFrameworkDep%
call :maybePause
exit /b 0


rem -------------------------------------------------------------

:publishArch
set "identifier=win-%platform%"
if /i "%platform%"=="ARM64" set "identifier=win-arm64"
if /i "%platform%"=="x64" set "identifier=win-x64"
set "target=%publishRoot%\%identifier%"

echo.
echo ====== Publishing %variantName% [%identifier%] ======
if not exist "%target%" mkdir "%target%"

rem Publish all pure .NET CLI / helper executables first
call :publishHelperProjects
if errorlevel 1 exit /b 1

rem Publish the sole WinUI 3 Unpackaged host last so resources.pri & WinAppSDK assets stay intact
call :publishWinUiProject "%winUiProj%"
if errorlevel 1 exit /b 1

exit /b 0

rem -------------------------------------------------------------

:publishHelperProjects
for /r "%solutionDir%" %%F in (*.csproj) do (
	call :publishHelperIfEligible "%%~fF"
	if errorlevel 1 exit /b 1
)
exit /b 0

:publishHelperIfEligible
rem Skip the WinUI 3 host (published separately with WinAppSDK properties) and test projects
if /i "%~nx1"=="BulkCrapUninstaller.WinUI.csproj" exit /b 0
if /i "%~nx1"=="BulkCrapUninstallerTests.csproj" exit /b 0

findstr /i /c:"exe</OutputType>" "%~1" >nul
if errorlevel 1 exit /b 0

echo   [Helper] %~nx1 (%identifier%, SelfContained=%selfContained%)
%msbuild% "%~1" /restore /m /p:filealignment=512 /t:Publish /p:DeployOnBuild=true /p:PublishSingleFile=False /p:SelfContained=%selfContained% /p:PublishProtocol=FileSystem /p:Configuration=%config% /p:Platform="%platform%" /p:TargetFramework=%netVerFull% /p:RuntimeIdentifier=%identifier% /p:PublishDir="%target%" /p:PublishReadyToRun=false /p:PublishTrimmed=False /verbosity:minimal
if errorlevel 1 exit /b 1

exit /b 0

rem -------------------------------------------------------------

:publishWinUiProject
echo   [WinUI3] %~nx1 (%identifier%, SelfContained=%selfContained%, WindowsAppSDKSelfContained=%winAppSdkSelfContained%)
%msbuild% "%~1" /restore /m /p:filealignment=512 /t:Publish /p:DeployOnBuild=true /p:PublishSingleFile=False /p:SelfContained=%selfContained% /p:WindowsPackageType=None /p:WindowsAppSDKSelfContained=%winAppSdkSelfContained% /p:AppxPackageSigningEnabled=false /p:GenerateAppxPackageOnBuild=false /p:PublishProtocol=FileSystem /p:Configuration=%config% /p:Platform="%platform%" /p:TargetFramework=%netVerFull% /p:RuntimeIdentifier=%identifier% /p:PublishDir="%target%" /p:PublishReadyToRun=false /p:PublishTrimmed=False /verbosity:minimal
if errorlevel 1 exit /b 1

exit /b 0

rem -------------------------------------------------------------

:finalizeBundle
set "bundleRoot=%~1"
set "x64Dir=%bundleRoot%\win-x64"

copy /y "%launcherDir%\BCU-launcher.exe" "%bundleRoot%\FluentUninstaller.exe" >nul
if errorlevel 1 (
	echo ERROR: Failed to copy BCU-launcher.exe to "%bundleRoot%\FluentUninstaller.exe"
	exit /b 1
)

for %%A in (BCU_manual.html FU_manual.html Licence.txt PrivacyPolicy.txt NOTICE) do (
	if exist "%x64Dir%\%%A" (
		copy /y "%x64Dir%\%%A" "%bundleRoot%\%%A" >nul
		if errorlevel 1 exit /b 1
	)
)

if /i "%config%"=="Release" (
	del /f /s /q "%bundleRoot%\*.pdb" >nul 2>&1
)

exit /b 0

rem -------------------------------------------------------------

:buildLauncher
%msbuild% "%launcherProj%" /t:Build /m /p:Configuration=%config% /p:Platform=Win32 "/p:SolutionDir=%solutionDir%\\" /verbosity:minimal
if errorlevel 1 exit /b 1
exit /b 0

rem -------------------------------------------------------------

:findMsbuild
set "vswhere=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"

if exist "%vswhere%" (
	for /f "usebackq delims=" %%I in (`"%vswhere%" -latest -products * -requires Microsoft.Component.MSBuild -find MSBuild\**\Bin\amd64\MSBuild.exe`) do (
		set msbuild="%%~fI"
		goto :eof
	)
)

for /f "delims=" %%I in ('where msbuild 2^>nul') do (
	set msbuild="%%~fI"
	goto :eof
)

goto :eof

rem -------------------------------------------------------------

:maybePause
if "%noPause%"=="0" pause
goto :eof

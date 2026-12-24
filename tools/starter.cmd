@echo off
rem Builds TryMeStart.exe from Starter\Start.cpp. Usage: starter.cmd <folder for the exe> [check]
rem "check" builds Start-check.exe instead, which draws into files for the tests.
rem Needs the C++ tools of Visual Studio or of its Build Tools, and a Windows SDK. VSBUILDTOOLS = their folder, if they are not found.
setlocal
set "PATH=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer;%PATH%"
if not defined VSBUILDTOOLS for /f "delims=" %%i in ('vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath 2^>nul') do set "VSBUILDTOOLS=%%i"
if not exist "%VSBUILDTOOLS%\VC\Auxiliary\Build\vcvars64.bat" (
    echo starter NOT built: no C++ tools found
    exit /b 3
)
call "%VSBUILDTOOLS%\VC\Auxiliary\Build\vcvars64.bat" >nul 2>nul
where /q cl || (
    echo starter NOT built: vcvars64.bat did not find the compiler
    exit /b 3
)
where /q rc || (
    echo starter NOT built: no Windows SDK found
    exit /b 3
)
set SRC=%~dp0..\Starter
if not exist "%SRC%\obj" mkdir "%SRC%\obj"
pushd "%SRC%"
if "%2"=="check" (
    cl /nologo /std:c++20 /EHsc /W4 /O2 /MT /utf-8 /DUNICODE /DNOMINMAX /DWIN32_LEAN_AND_MEAN /DCHECK Start.cpp /Fo"obj\\" /Fe"%~1\Start-check.exe" /link user32.lib gdi32.lib dwmapi.lib advapi32.lib ntdll.lib CoreMessaging.lib WindowsApp.lib
) else (
    rc /nologo /fo obj\Start.res Start.rc && cl /nologo /std:c++20 /EHsc /W4 /O2 /GL /MT /utf-8 /DUNICODE /DNOMINMAX /DWIN32_LEAN_AND_MEAN Start.cpp obj\Start.res /Fo"obj\\" /Fe"%~1\TryMeStart.exe" /link /LTCG /SUBSYSTEM:WINDOWS /MANIFEST:NO /DELAYLOAD:shell32.dll delayimp.lib user32.lib gdi32.lib dwmapi.lib shell32.lib advapi32.lib ntdll.lib CoreMessaging.lib WindowsApp.lib
)
set CODE=%ERRORLEVEL%
popd
exit /b %CODE%

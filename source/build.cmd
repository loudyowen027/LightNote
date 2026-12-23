@echo off
rem Builds LightNote.exe, LightNote-Setup.exe and LightNote-Portable.zip into the parent folder.
setlocal
cd /d "%~dp0"
set CSC="%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /highentropyva+ /platform:x64 /win32manifest:app.manifest /win32icon:LightNote.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll
set PDIR=bin\LightNote-Portable
if not exist %PDIR% mkdir %PDIR%
%CSC% /out:%PDIR%\LightNote.exe /resource:LightNote.ico,LightNote.ico /r:System.Security.dll /r:System.Web.Extensions.dll LightNote.cs Editor.cs Grid.cs Workspace.cs MainForm.cs TabStrip.cs Lang.cs Vault.cs Syntax.cs Calc.cs SafeRtf.cs Update.cs Extras.cs
if errorlevel 1 goto failed
%CSC% /out:..\LightNote-Setup.exe /resource:%PDIR%\LightNote.exe,app Setup.cs
if errorlevel 1 goto failed
copy /y portable.txt %PDIR%\portable.txt >nul
powershell -NoProfile -Command "Compress-Archive -Path '%PDIR%' -DestinationPath '..\LightNote-Portable.zip' -Force"
if errorlevel 1 goto failed
copy /y %PDIR%\LightNote.exe ..\LightNote.exe >nul 2>nul
if errorlevel 1 echo Note: ..\LightNote.exe is in use and was not replaced. Close LightNote and run this again.
rmdir /s /q bin
echo OK
exit /b 0
:failed
echo BUILD FAILED
exit /b 1

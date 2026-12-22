@echo off
rem Membuat LightNote.exe, LightNote-Setup.exe dan LightNote-Portable.zip di folder atas.
setlocal
cd /d "%~dp0"
set CSC="%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /highentropyva+ /platform:x64 /win32manifest:app.manifest /win32icon:LightNote.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll
set PDIR=bin\LightNote-Portable
if not exist %PDIR% mkdir %PDIR%
%CSC% /out:%PDIR%\LightNote.exe /resource:LightNote.ico,LightNote.ico /r:System.Security.dll LightNote.cs Editor.cs Grid.cs Workspace.cs MainForm.cs TabStrip.cs Memory.cs Vault.cs Syntax.cs Calc.cs SafeRtf.cs
if errorlevel 1 goto gagal
%CSC% /out:..\LightNote-Setup.exe /resource:%PDIR%\LightNote.exe,app Setup.cs
if errorlevel 1 goto gagal
copy /y portable.txt %PDIR%\portable.txt >nul
powershell -NoProfile -Command "Compress-Archive -Path '%PDIR%' -DestinationPath '..\LightNote-Portable.zip' -Force"
if errorlevel 1 goto gagal
copy /y %PDIR%\LightNote.exe ..\LightNote.exe >nul 2>nul
if errorlevel 1 echo Catatan: ..\LightNote.exe sedang dipakai, jadi belum diganti. Tutup LightNote lalu ulangi.
rmdir /s /q bin
echo OK
exit /b 0
:gagal
echo BUILD GAGAL
exit /b 1

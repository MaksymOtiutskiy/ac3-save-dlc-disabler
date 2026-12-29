@echo off
rem Uses the C# compiler that ships with Windows (.NET Framework 4).
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist dist mkdir dist
"%CSC%" /nologo /codepage:65001 /optimize+ /warnaserror+ /out:dist\Ac3SaveDlcDisabler.exe src\*.cs || exit /b 1
"%CSC%" /nologo /codepage:65001 /warnaserror+ /out:dist\Tests.exe src\SaveFile.cs src\DlcFiles.cs tests\Tests.cs || exit /b 1
dist\Tests.exe

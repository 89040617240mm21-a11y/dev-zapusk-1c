@echo off
rem Сборка smena-parolya.exe без Visual Studio (.NET Framework csc.exe). Подбор паролей вырезан.
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set OUTDIR=..\dist
if not exist "%OUTDIR%" mkdir "%OUTDIR%"
set OUT=%OUTDIR%\smena-parolya-1c.exe
"%CSC%" /nologo /target:winexe /out:"%OUT%" Program.cs PgApi.cs /r:System.dll /r:System.Core.dll /r:System.Data.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:libs\Npgsql.dll /r:libs\System.Threading.Tasks.Extensions.dll
if errorlevel 1 ( echo Build failed! & exit /b 1 )
copy /Y libs\Npgsql.dll "%OUTDIR%\" >nul
copy /Y libs\System.Threading.Tasks.Extensions.dll "%OUTDIR%\" >nul
copy /Y libs\System.Runtime.CompilerServices.Unsafe.dll "%OUTDIR%\" >nul
copy /Y libs\PasswordChanger1C-big.exe.config "%OUTDIR%\smena-parolya-1c.exe.config" >nul
echo Done: %OUT%

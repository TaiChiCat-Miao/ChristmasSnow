@echo off
taskkill /f /im ChristmasSnow.exe >nul 2>&1
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /unsafe /codepage:65001 /win32icon:app.ico /out:ChristmasSnow.exe ChristmasSnow.cs /r:System.Drawing.dll /r:System.Windows.Forms.dll
if %errorlevel% equ 0 start "" ChristmasSnow.exe

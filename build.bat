@echo off
rem Rebuilds DeskTodo.exe with the C# compiler that ships with Windows.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:anycpu /win32manifest:app.manifest /win32icon:app.ico /resource:app.ico,app.ico /reference:System.Net.Http.dll /reference:System.Security.dll /out:DeskTodo.exe src\*.cs
pause

@echo off
setlocal
dotnet publish "%~dp0src\dtt-power.csproj" -c Release -o "%~dp0src\bin\publish"
if errorlevel 1 exit /b 1
copy /y "%~dp0src\bin\publish\dtt-power.exe" "%~dp0dtt-power.exe" >nul
if errorlevel 1 exit /b 1
echo "%~dp0dtt-power.exe"

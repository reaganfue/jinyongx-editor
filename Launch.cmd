@echo off
setlocal
pushd "%~dp0" || exit /b 1
dotnet build "src\JinYongX.csproj" -c Release --nologo
if errorlevel 1 goto failed
start "" "src\bin\Release\net8.0-windows\JinYongX.Editor.exe" %*
if errorlevel 1 goto failed
popd
exit /b 0
:failed
popd
pause
exit /b 1

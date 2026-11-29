@echo off
setlocal
pushd "%~dp0" || exit /b 1
dotnet run --project "src\Touch8.App\Touch8.App.csproj" --configuration Release
set "run_exit_code=%errorlevel%"
popd
exit /b %run_exit_code%

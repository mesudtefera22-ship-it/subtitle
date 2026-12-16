@echo off
REM Needs the free ".NET 8 SDK": https://dotnet.microsoft.com/download/dotnet/8.0  (install once, no other tools)
dotnet publish SubtitleOverlay.App\SubtitleOverlay.App.csproj -c Release -o out
if errorlevel 1 (echo BUILD FAILED & pause & exit /b 1)
echo.
echo Done. Your program is: %cd%\out\SubtitleOverlay.exe
pause

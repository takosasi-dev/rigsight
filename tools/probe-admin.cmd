@echo off
rem Phase 0: collect sensor facts as administrator. Reads only. Output goes to probe-out (not committed).
setlocal
set "EXE=%~dp0..\src\RigSight.Probe\bin\Release\net10.0-windows\win-x64\RigSight.Probe.exe"
set "OUT=%~dp0..\probe-out"
net session >nul 2>&1
if errorlevel 1 (
  echo Please right-click this file and choose "Run as administrator".
  pause
  exit /b 1
)
if not exist "%EXE%" (
  echo RigSight.Probe.exe was not found. Build it first: dotnet build src\RigSight.Probe -c Release -r win-x64
  pause
  exit /b 1
)
if not exist "%OUT%" mkdir "%OUT%"
echo [1/6] dump 1
"%EXE%" dump --out "%OUT%\admin1.json" > "%OUT%\admin-dump.txt"
echo [2/6] dump 2
"%EXE%" dump --out "%OUT%\admin2.json" >> "%OUT%\admin-dump.txt"
echo [3/6] diff
"%EXE%" diff "%OUT%\admin1.json" "%OUT%\admin2.json" > "%OUT%\admin-diff.txt"
echo [4/6] wmi / procs / power
"%EXE%" wmi > "%OUT%\admin-wmi.json"
"%EXE%" procs > "%OUT%\admin-procs.txt"
"%EXE%" power > "%OUT%\admin-power.txt"
echo [5/6] bench (60 seconds, please do not touch the PC)
"%EXE%" bench --count 60 --interval 1000 > "%OUT%\admin-bench.txt"
echo [6/6] fps (10 seconds, please run a game in the foreground)
"%EXE%" fps --seconds 10 > "%OUT%\admin-fps.json"
echo done. Results are in %OUT%
pause

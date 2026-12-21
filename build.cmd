@echo off
setlocal
cd /d "%~dp0"
set "SPT_ROOT=C:\SPT"
if not "%~1"=="" set "SPT_ROOT=%~1"
if not exist "%SPT_ROOT%\BepInEx\core\BepInEx.dll" goto missing
if not exist "%SPT_ROOT%\BepInEx\core\0Harmony.dll" goto missing
if not exist "%SPT_ROOT%\EscapeFromTarkov_Data\Managed\UnityEngine.dll" goto missing
if not exist "%SPT_ROOT%\EscapeFromTarkov_Data\Managed\UnityEngine.CoreModule.dll" goto missing
dotnet build KaiSoundTransfer.csproj -c Release -o release -p:SptRoot="%SPT_ROOT%" > build.log 2>&1
set "RC=%errorlevel%"
type build.log
if not "%RC%"=="0" (
  echo BUILD FAILED. Please share build.log.
  pause
  exit /b 1
)
echo.
powershell.exe -NoProfile -Command "$ErrorActionPreference='Stop'; $base=Join-Path 'release' ([guid]::NewGuid().ToString('N')); $dest=$base+'/BepInEx/plugins/KaiSoundTransfer'; New-Item -ItemType Directory -Force -Path $dest | Out-Null; Copy-Item -LiteralPath 'release/KaiSoundTransfer.dll','LICENSE','README.md' -Destination $dest -Force; Compress-Archive -LiteralPath ($base+'/BepInEx') -DestinationPath 'release/KaiSoundTransfer-0.8.0.zip' -Force; Remove-Item -LiteralPath $base -Recurse -Force; Get-FileHash -Algorithm SHA256 -LiteralPath 'release/KaiSoundTransfer.dll','release/KaiSoundTransfer-0.8.0.zip' | Format-List"
if errorlevel 1 (
 echo Packaging failed. Check PowerShell output.
 pause
 exit /b 1
)
echo Build successful. Package: release\KaiSoundTransfer-0.8.0.zip
echo Copy release\KaiSoundTransfer.dll to:
echo %SPT_ROOT%\BepInEx\plugins\KaiSoundTransfer\KaiSoundTransfer.dll
pause
exit /b 0
:missing
echo ERROR: Required client references not found under %SPT_ROOT%.
echo Pass your SPT root as the first argument to build.cmd.
pause
exit /b 1

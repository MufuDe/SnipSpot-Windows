@echo off
chcp 65001 >nul
setlocal
set "SRC=%~dp0SnipSpot.exe"
set "TARGET=%LOCALAPPDATA%\Programs\SnipSpot"

if not exist "%SRC%" (
  echo 没找到 SnipSpot.exe，请把本文件和 SnipSpot.exe 放在同一个文件夹里。
  pause
  exit /b 1
)

if not exist "%TARGET%" mkdir "%TARGET%"
copy /y "%SRC%" "%TARGET%\SnipSpot.exe" >nul
if errorlevel 1 (
  echo 复制失败，请关掉正在运行的 SnipSpot 再试。
  pause
  exit /b 1
)

powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$s=New-Object -ComObject WScript.Shell;" ^
  "$p=Join-Path ([Environment]::GetFolderPath('Programs')) 'SnipSpot.lnk';" ^
  "$l=$s.CreateShortcut($p); $l.TargetPath='%TARGET%\SnipSpot.exe'; $l.IconLocation='%TARGET%\SnipSpot.exe,0'; $l.WorkingDirectory='%TARGET%'; $l.Save();" ^
  "$r=Join-Path ([Environment]::GetFolderPath('Startup')) 'SnipSpot.lnk';" ^
  "$q=$s.CreateShortcut($r); $q.TargetPath='%TARGET%\SnipSpot.exe'; $q.IconLocation='%TARGET%\SnipSpot.exe,0'; $q.WorkingDirectory='%TARGET%'; $q.Save()"

start "" "%TARGET%\SnipSpot.exe"
echo.
echo 已安装到：%TARGET%
echo 已创建开始菜单快捷方式，并设置为开机自启（不想要就删掉「启动」文件夹里的 SnipSpot）。
echo.
pause

@echo off
chcp 65001 >nul
taskkill /f /im SnipSpot.exe >nul 2>nul
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path ([Environment]::GetFolderPath('Programs')) 'SnipSpot.lnk');" ^
  "Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path ([Environment]::GetFolderPath('Startup')) 'SnipSpot.lnk')"
rmdir /s /q "%LOCALAPPDATA%\Programs\SnipSpot" >nul 2>nul
echo 已卸载。截图历史和设置还在 %%APPDATA%%\SnipSpot，不需要可以手动删掉。
pause

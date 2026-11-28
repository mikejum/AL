@echo off
rem Сборка готовой версии AL: архив «AL ДД.ММ.ГГГГ.zip» на рабочем столе.
rem Что и как собирается – в начале release\Собрать готовую версию.ps1.
chcp 65001 >nul
rem Всегда x64: ACE/OLEDB имеет ту же разрядность, что и программа.
set "release_powershell=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if exist "%SystemRoot%\Sysnative\WindowsPowerShell\v1.0\powershell.exe" set "release_powershell=%SystemRoot%\Sysnative\WindowsPowerShell\v1.0\powershell.exe"
"%release_powershell%" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0release\Собрать готовую версию.ps1" %*
set "build_exit_code=%errorlevel%"
pause
exit /b %build_exit_code%

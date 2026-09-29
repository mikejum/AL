@echo off
rem Сборка готовой версии AL: архив «AL ДД.ММ.ГГГГ.zip» на рабочем столе.
rem Что и как собирается – в начале release\Собрать готовую версию.ps1.
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0release\Собрать готовую версию.ps1" %*
pause

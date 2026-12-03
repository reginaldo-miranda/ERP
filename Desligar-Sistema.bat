@echo off
chcp 65001 >nul 2>&1
TITLE ERP - Encerrando Sistema
color 0C

cd /d "%~dp0"

echo.
echo  ============================================
echo     ERP - Encerrando o Sistema
echo  ============================================
echo.

echo  [1/1] Parando containers (erp-web + erp-db)...
docker compose down
if %errorlevel% neq 0 (
    echo.
    echo  [ERRO] Falha ao parar os containers.
    echo.
    pause
    exit /b 1
)

echo.
echo  ============================================
echo     Sistema desligado com sucesso!
echo  ============================================
echo.
ping 127.0.0.1 -n 4 >nul

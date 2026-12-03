@echo off
chcp 65001 >nul 2>&1
TITLE ERP - Iniciando Sistema
color 0A

cd /d "%~dp0"

echo.
echo  ============================================
echo     ERP - Iniciando Sistema
echo  ============================================
echo.
echo  Diretorio: "%CD%"
echo.

:: -----------------------------------------------
:: 1. Verificar se o Docker esta instalado e ativo
:: -----------------------------------------------
echo  [1/3] Verificando Docker...
where docker >nul 2>&1
if %errorlevel% neq 0 (
    echo.
    echo  [ERRO] Docker nao encontrado no PATH!
    echo  Instale o Docker Desktop e tente novamente.
    echo.
    pause
    exit /b 1
)

docker info >nul 2>&1
if %errorlevel% equ 0 goto DOCKER_OK

echo         Docker Desktop nao esta ativo. Tentando iniciar...
if exist "C:\Program Files\Docker\Docker\Docker Desktop.exe" (
    start "" "C:\Program Files\Docker\Docker\Docker Desktop.exe"
) else (
    echo.
    echo  [ERRO] Inicie o Docker Desktop manualmente e tente novamente.
    echo.
    pause
    exit /b 1
)

set /a DOCKER_TRIES=0
:WAIT_DOCKER
set /a DOCKER_TRIES+=1
if %DOCKER_TRIES% gtr 45 (
    echo.
    echo  [ERRO] Docker nao iniciou a tempo. Verifique o Docker Desktop.
    echo.
    pause
    exit /b 1
)
ping 127.0.0.1 -n 3 >nul
docker info >nul 2>&1
if %errorlevel% neq 0 goto WAIT_DOCKER

:DOCKER_OK
echo         OK - Docker ativo
echo.

:: -----------------------------------------------
:: 2. Subir containers com Docker Compose
:: -----------------------------------------------
echo  [2/3] Subindo containers (erp-db + erp-web)...
docker compose up -d
if %errorlevel% neq 0 (
    echo.
    echo  [ERRO] Falha ao subir os containers com Docker Compose.
    echo.
    pause
    exit /b 1
)
echo         OK
echo.

:: -----------------------------------------------
:: 3. Aguardar aplicacao responder na porta 5219
:: -----------------------------------------------
echo  [3/3] Aguardando ERP responder em http://localhost:5219 ...
set /a WEB_TRIES=0
:WAIT_WEB
set /a WEB_TRIES+=1
if %WEB_TRIES% gtr 60 (
    echo.
    echo  [AVISO] O sistema ainda esta compilando ou demorou para responder.
    echo          Acompanhe com: docker compose logs -f erp-web
    goto OPEN_BROWSER
)
curl.exe -s -o NUL --noproxy "*" http://localhost:5219 >nul 2>&1
if %errorlevel% neq 0 (
    ping 127.0.0.1 -n 3 >nul
    goto WAIT_WEB
)
echo         OK - Sistema respondendo!

:OPEN_BROWSER
echo.
echo  ============================================
echo     SISTEMA INICIADO COM SUCESSO!
echo  ============================================
echo.
echo   Login:    http://localhost:5219/login
echo   Swagger:  http://localhost:5219/swagger
echo   Banco:    localhost:5432 (erp_db)
echo.
echo   Usuario padrao: admin@erp.com / Admin@123
echo   Para desligar:  execute Desligar-Sistema.bat
echo.
echo  ============================================
echo.

start "" "http://localhost:5219/login"
pause

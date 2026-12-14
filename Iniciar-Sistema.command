#!/bin/bash
set -e

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
API_NFE_DIR="$(cd "$SCRIPT_DIR/.." && pwd)/api_nfe"
API_INTEGRACOES_DIR="$(cd "$SCRIPT_DIR/.." && pwd)/api_integracoes"

echo "============================================"
echo "   ERP + APIs - Iniciando Sistema"
echo "============================================"
echo ""

# 1. Verificar se o Docker está instalado e ativo
echo "[1/5] Verificando Docker..."
if ! command -v docker >/dev/null 2>&1; then
    echo "[ERRO] Docker não encontrado no PATH! Instale o Docker Desktop e tente novamente."
    read -r -p "Pressione Enter para fechar..."
    exit 1
fi

if ! docker info >/dev/null 2>&1; then
    echo "      Docker Desktop não está ativo. Tentando iniciar..."
    if [ -d "/Applications/Docker.app" ]; then
        open -a Docker
    else
        echo "[ERRO] Inicie o Docker Desktop manualmente e tente novamente."
        read -r -p "Pressione Enter para fechar..."
        exit 1
    fi

    for i in $(seq 1 45); do
        if docker info >/dev/null 2>&1; then
            break
        fi
        sleep 2
    done

    if ! docker info >/dev/null 2>&1; then
        echo "[ERRO] Docker não iniciou a tempo. Verifique o Docker Desktop."
        read -r -p "Pressione Enter para fechar..."
        exit 1
    fi
fi
echo "      OK - Docker ativo"
echo ""

# 2. Subir api_nfe
echo "[2/5] Subindo API NF-e (api_nfe_db + api_nfe_app)..."
if [ -d "$API_NFE_DIR" ] && [ -f "$API_NFE_DIR/docker-compose.yml" ]; then
    (cd "$API_NFE_DIR" && docker compose up -d)
    echo "      OK - API NF-e iniciada (porta 3333)"
else
    echo "[AVISO] Diretório $API_NFE_DIR não encontrado. Pulando api_nfe."
fi
echo ""

# 3. Subir api_integracoes
echo "[3/5] Subindo API Integrações (postgres + redis + api_integracoes_app)..."
if [ -d "$API_INTEGRACOES_DIR" ] && [ -f "$API_INTEGRACOES_DIR/docker-compose.yml" ]; then
    (cd "$API_INTEGRACOES_DIR" && docker compose up -d)
    echo "      OK - API Integrações iniciada (porta 3000)"
else
    echo "[AVISO] Diretório $API_INTEGRACOES_DIR não encontrado. Pulando api_integracoes."
fi
echo ""

# 4. Subir ERP
echo "[4/5] Subindo ERP (erp-db + erp-web)..."
cd "$SCRIPT_DIR"
docker compose up -d
echo "      OK - ERP iniciado"
echo ""

# 5. Aguardar erp-web responder na porta 5219
echo "[5/5] Aguardando ERP responder em http://localhost:5219 ..."
READY=0
for i in $(seq 1 60); do
    CODE=$(curl -s --noproxy "*" -o /dev/null -w "%{http_code}" http://localhost:5219/login || true)
    if [ "$CODE" = "200" ]; then
        READY=1
        break
    fi
    sleep 3
done

if [ "$READY" -eq 1 ]; then
    echo "      OK - Sistema respondendo!"
else
    echo "[AVISO] O sistema ainda está compilando ou demorou para responder."
    echo "        Acompanhe com: docker compose logs -f erp-web"
fi

echo ""
echo "============================================"
echo "   SISTEMA INICIADO COM SUCESSO!"
echo "============================================"
echo ""
echo "  ERP Login:        http://localhost:5219/login"
echo "  Swagger:          http://localhost:5219/swagger"
echo "  API NF-e:         http://localhost:3333"
echo "  API Integrações:  http://localhost:3000"
echo "  Banco ERP:        localhost:5432 (erp_db)"
echo ""
echo "  Usuário padrão: admin@erp.com / Admin@123"
echo "  Para desligar:  execute Desligar-Sistema.command"
echo ""
echo "============================================"

open "http://localhost:5219/login"
read -r -p "Pressione Enter para fechar esta janela..."

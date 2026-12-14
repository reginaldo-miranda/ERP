#!/bin/bash

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
API_NFE_DIR="$(cd "$SCRIPT_DIR/.." && pwd)/api_nfe"
API_INTEGRACOES_DIR="$(cd "$SCRIPT_DIR/.." && pwd)/api_integracoes"

echo "============================================"
echo "   ERP + APIs - Desligando Sistema"
echo "============================================"
echo ""

cd "$SCRIPT_DIR"
echo "[1/3] Parando containers do ERP (erp-web + erp-db)..."
docker compose down

if [ -d "$API_NFE_DIR" ] && [ -f "$API_NFE_DIR/docker-compose.yml" ]; then
    echo "[2/3] Parando containers da API NF-e (api_nfe_app + api_nfe_db)..."
    (cd "$API_NFE_DIR" && docker compose down)
else
    echo "[2/3] Diretório api_nfe não encontrado, pulando."
fi

if [ -d "$API_INTEGRACOES_DIR" ] && [ -f "$API_INTEGRACOES_DIR/docker-compose.yml" ]; then
    echo "[3/3] Parando containers da API Integrações (api_integracoes_app + postgres + redis)..."
    (cd "$API_INTEGRACOES_DIR" && docker compose down)
else
    echo "[3/3] Diretório api_integracoes não encontrado, pulando."
fi

echo ""
echo "Sistema desligado com sucesso (dados preservados nos volumes)."
read -r -p "Pressione Enter para fechar esta janela..."

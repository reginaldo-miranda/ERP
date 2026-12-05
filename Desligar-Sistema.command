#!/bin/bash

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
API_NFE_DIR="$(cd "$SCRIPT_DIR/.." && pwd)/api_nfe"

echo "============================================"
echo "   ERP + API NF-e - Desligando Sistema"
echo "============================================"
echo ""

cd "$SCRIPT_DIR"
echo "[1/2] Parando containers do ERP (erp-web + erp-db)..."
docker compose down

if [ -d "$API_NFE_DIR" ] && [ -f "$API_NFE_DIR/docker-compose.yml" ]; then
    echo "[2/2] Parando containers da API NF-e (api_nfe_app + api_nfe_db)..."
    (cd "$API_NFE_DIR" && docker compose down)
else
    echo "[2/2] Diretório api_nfe não encontrado, pulando."
fi

echo ""
echo "Sistema desligado com sucesso (dados preservados nos volumes)."
read -r -p "Pressione Enter para fechar esta janela..."

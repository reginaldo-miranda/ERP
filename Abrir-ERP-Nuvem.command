#!/bin/bash

URL="http://177.153.35.25/login"

echo "============================================"
echo "   ERP (Nuvem Locaweb) - Abrindo Sistema"
echo "============================================"
echo ""
echo "Verificando conexão com $URL ..."

CODE=$(curl -sS --noproxy "*" --connect-timeout 5 --max-time 10 -o /dev/null -w "%{http_code}" "$URL" 2>/dev/null || echo "000")

case "$CODE" in
    200|301|302|303|307|308)
        echo "OK - Servidor respondendo (HTTP $CODE)."
        echo "Abrindo navegador..."
        open "$URL"
        exit 0
        ;;
    *)
        echo ""
        echo "[ERRO] Não foi possível conectar ao sistema na nuvem (HTTP $CODE)."
        echo "       Verifique sua conexão com a internet ou se o servidor"
        echo "       em 177.153.35.25 está ativo."
        echo ""
        read -r -p "Pressione Enter para fechar..."
        exit 1
        ;;
esac

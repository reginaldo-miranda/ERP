#!/bin/bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
PROJECTS_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
VPS_HOST="root@177.153.35.25"
REMOTE_PROJECTS="/opt/projetos"
HEALTH_URL="http://177.153.35.25/login"

REPOS=("ERP" "api_nfe" "api_integracoes")

echo "============================================"
echo "   ERP + APIs - Sync GitHub & Deploy Locaweb"
echo "============================================"
echo ""

# 1. Sincronizar os 3 repositórios com o GitHub
for repo in "${REPOS[@]}"; do
    REPO_PATH="$PROJECTS_DIR/$repo"
    if [ ! -d "$REPO_PATH/.git" ]; then
        echo "[ERRO] Repositório Git não encontrado em: $REPO_PATH"
        read -r -p "Pressione Enter para fechar..."
        exit 1
    fi

    echo ">>> Verificando $repo ..."
    if [ -n "$(git -C "$REPO_PATH" status --porcelain)" ]; then
        echo ""
        echo "[$repo] Há alterações locais não commitadas:"
        git -C "$REPO_PATH" status -sb
        echo ""
        read -r -p "Deseja commitar tudo em $repo antes do push? (s/N): " RESP
        if [[ "$RESP" =~ ^[sS]$ ]]; then
            read -r -p "Mensagem do commit (Enter = 'chore: atualizacao de deploy'): " MSG
            MSG="${MSG:-chore: atualizacao de deploy}"
            git -C "$REPO_PATH" add -A
            git -C "$REPO_PATH" commit -m "$MSG"
        else
            echo "[CANCELADO] Faça o commit manualmente em $repo e tente novamente."
            read -r -p "Pressione Enter para fechar..."
            exit 1
        fi
    fi

    echo ">>> Enviando $repo para o GitHub (origin main)..."
    git -C "$REPO_PATH" push origin main
    echo ""
done

# 2. Garantir chave SSH carregada no ssh-agent para Agent Forwarding (-A)
if ! ssh-add -l >/dev/null 2>&1; then
    echo ">>> Carregando chave SSH local para autenticação no GitHub pela VPS..."
    ssh-add "$HOME/.ssh/id_ed25519"
fi

# 3. Atualizar códigos na Locaweb e rebuildar containers
echo ">>> Conectando na Locaweb ($VPS_HOST) e atualizando os 3 repositórios..."
ssh -A "$VPS_HOST" bash -s <<EOF
set -euo pipefail
export GIT_SSH_COMMAND="ssh -o StrictHostKeyChecking=accept-new"

for repo in ERP api_nfe api_integracoes; do
    echo "---> git pull em $REMOTE_PROJECTS/\$repo"
    git -C "$REMOTE_PROJECTS/\$repo" pull --ff-only origin main
done

echo "---> Build e subida dos containers de produção..."
cd "$REMOTE_PROJECTS/ERP"
docker compose -f docker-compose.prod.yml up -d --build

echo ""
echo "---> Status dos containers:"
docker compose -f docker-compose.prod.yml ps
EOF

# 4. Verificar saúde do ERP
echo ""
echo ">>> Verificando resposta do ERP em $HEALTH_URL ..."
sleep 3
CODE=$(curl -sS --noproxy "*" --connect-timeout 5 --max-time 15 -o /dev/null -w "%{http_code}" "$HEALTH_URL" 2>/dev/null || echo "000")
echo "HTTP Status: $CODE"

echo ""
echo "Deploy concluído!"
read -r -p "Pressione Enter para fechar..."

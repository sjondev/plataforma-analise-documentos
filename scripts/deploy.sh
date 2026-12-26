#!/usr/bin/env bash
# Coloca uma versão no ar no servidor, com backup antes, migrações seguras e volta automática se falhar.
#
#   scripts/deploy.sh v0.5.0        # versão = tag das imagens no registro
#   scripts/deploy.sh --voltar      # volta para a versão anterior (só o código; o banco fica como está)
#
# Passos: baixa as imagens -> backup -> aplica as migrações (uma vez, num contêiner separado) -> troca a versão ->
# espera tudo ficar saudável -> testa a página e a API. Se algo falhar depois das migrações, volta para a versão
# anterior. Regra das migrações (ver docs/operacao/deploy.md): toda migração precisa funcionar também com o código
# da versão anterior (só adicionar; remover coluna ou tabela fica para uma versão seguinte). É isso que torna a
# volta automática segura sem restaurar o banco.
#
# Variáveis: SEM_BACKUP=1 (pula o backup), SEM_PULL=1 (usa imagens já presentes, para teste local).
set -euo pipefail

cd "$(dirname "$0")/.."
STATE=.deploy
mkdir -p "$STATE"
log() { printf '[%s] %s\n' "$(date -u +%H:%M:%S)" "$*" | tee -a "$STATE/historico.log"; }
compose() { docker compose -f docker-compose.yml -f deploy/docker-compose.prod.yml "$@"; }

[ -f .env ] || { echo "Falta o .env (veja deploy/.env.producao.example)."; exit 1; }
set -a
# shellcheck disable=SC1091
. ./.env
set +a

ANTERIOR="$(cat "$STATE/versao-atual" 2>/dev/null || true)"
if [ "${1:-}" = "--voltar" ]; then
  NOVA="$(cat "$STATE/versao-anterior" 2>/dev/null || true)"
  [ -n "$NOVA" ] || { echo "Não há versão anterior registrada."; exit 1; }
  VOLTANDO=1
else
  NOVA="${1:?informe a versão (tag), por exemplo v0.5.0}"
  VOLTANDO=0
fi
export VERSAO="$NOVA"

smoke() {
  # A página abre pelo Caddy (HTTPS) e a API responde pronta (banco, fila, armazenamento...).
  local url="https://${DOMINIO}"
  for _ in $(seq 1 30); do
    if curl -fsS -o /dev/null --max-time 5 ${CURL_INSEGURO:+-k} "$url/" &&
       curl -fsS -o /dev/null --max-time 5 ${CURL_INSEGURO:+-k} "$url/api/v1/auth/csrf"; then
      return 0
    fi
    sleep 2
  done
  return 1
}

# Grava a versão no .env, para os comandos manuais (docker compose ps/logs) e os scripts de backup usarem a mesma.
gravar_versao() {
  if grep -q '^VERSAO=' .env; then sed -i "s/^VERSAO=.*/VERSAO=$1/" .env; else echo "VERSAO=$1" >> .env; fi
}

subir() {
  compose up -d --no-build --wait --wait-timeout 300 --remove-orphans
}

voltar() {
  if [ -z "$ANTERIOR" ]; then
    log "FALHOU e não há versão anterior para voltar. Veja: docker compose logs api"
    exit 1
  fi
  log "FALHOU: voltando para $ANTERIOR"
  export VERSAO="$ANTERIOR"
  subir && smoke && gravar_versao "$ANTERIOR" && log "Voltou para $ANTERIOR. A versão $NOVA não ficou no ar." ||
    log "A volta também falhou. Restaure o backup: scripts/restaurar.sh <pasta> (lista em ${BACKUP_DIR:-./backups})"
  exit 1
}

log "Deploy de ${NOVA} (no ar: ${ANTERIOR:-nenhuma})"

if [ "${SEM_PULL:-0}" != "1" ]; then
  log "Baixando imagens"
  compose pull --quiet api worker worker-ai web tts
fi

log "Subindo serviços de dados"
compose up -d --wait --wait-timeout 300 sqlserver redis rabbitmq storage clamav qdrant embeddings

if [ "$VOLTANDO" = "0" ] && [ "${SEM_BACKUP:-0}" != "1" ] && [ -n "$ANTERIOR" ]; then
  log "Backup antes de mudar o banco"
  scripts/backup.sh | tail -1 | tee -a "$STATE/historico.log"
fi

if [ "$VOLTANDO" = "0" ]; then
  log "Aplicando migrações"
  if ! compose run --rm --no-deps -T api --migrar 2>&1 | tail -3 | tee -a "$STATE/historico.log"; then
    log "As migrações falharam. Nada mudou na versão no ar (${ANTERIOR:-nenhuma})."
    exit 1
  fi
fi

log "Trocando a versão"
subir || voltar
smoke || voltar

[ -n "$ANTERIOR" ] && [ "$ANTERIOR" != "$NOVA" ] && echo "$ANTERIOR" > "$STATE/versao-anterior"
echo "$NOVA" > "$STATE/versao-atual"
gravar_versao "$NOVA"
docker image prune -f >/dev/null
log "No ar: $NOVA em https://${DOMINIO}"

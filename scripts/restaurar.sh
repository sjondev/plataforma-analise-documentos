#!/usr/bin/env bash
# Restaura um backup feito por scripts/backup.sh. SUBSTITUI os dados atuais (banco, arquivos e vetores).
#
#   scripts/restaurar.sh backups/2026-12-02_150000
#   scripts/restaurar.sh backups/2026-12-02_150000 --sim     # sem a pergunta de confirmação
#
# Passos: confere os SHA-256, para API, workers e web, restaura o banco, os arquivos e os vetores, marca como
# "interrompido" o que estava no meio do processamento (a fila não faz parte do backup) e sobe tudo de novo.
set -euo pipefail

SRC="${1:?informe a pasta do backup}"
SRC="$(cd "$SRC" && pwd)"
cd "$(dirname "$0")/.."
set -a
# shellcheck disable=SC1091
. ./.env
set +a
compose() { docker compose "$@"; }
log() { printf '[%s] %s\n' "$(date -u +%H:%M:%S)" "$*"; }

log "Conferindo o backup"
(cd "$SRC" && sha256sum --quiet -c SHA256SUMS)
cat "$SRC/MANIFESTO.txt"

if [ "${2:-}" != "--sim" ]; then
  read -r -p "Isto apaga os dados atuais e coloca os do backup. Digite RESTAURAR para continuar: " answer
  [ "$answer" = "RESTAURAR" ] || { echo "Cancelado."; exit 1; }
fi

log "Parando API, workers e web"
compose stop web api worker worker-ai >/dev/null
compose up -d --wait sqlserver storage qdrant >/dev/null
NET="$(docker inspect "$(compose ps -q storage)" --format '{{range $k, $v := .NetworkSettings.Networks}}{{$k}} {{end}}' | tr ' ' '\n' | grep '_dados$')"
sql() { compose exec -T sqlserver sh -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -Q "$0"' "$1"; }

log "1/4 Banco de dados"
compose exec -T sqlserver mkdir -p /var/opt/mssql/backup
compose cp "$SRC/banco.bak" sqlserver:/var/opt/mssql/backup/banco.bak
compose exec -T -u 0 sqlserver chown mssql /var/opt/mssql/backup/banco.bak
sql "IF DB_ID(N'$SQLSERVER_DATABASE') IS NOT NULL ALTER DATABASE [$SQLSERVER_DATABASE] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
     RESTORE DATABASE [$SQLSERVER_DATABASE] FROM DISK = N'/var/opt/mssql/backup/banco.bak' WITH REPLACE, CHECKSUM;
     ALTER DATABASE [$SQLSERVER_DATABASE] SET MULTI_USER;" >/dev/null
compose exec -T sqlserver rm -f /var/opt/mssql/backup/banco.bak

log "2/4 Arquivos"
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp --network "$NET" -e AWS_ACCESS_KEY_ID="$S3_ACCESS_KEY" -e AWS_SECRET_ACCESS_KEY="$S3_SECRET_KEY" \
  -e AWS_DEFAULT_REGION=us-east-1 -v "$SRC/arquivos:/backup:ro" --entrypoint sh amazon/aws-cli:2.22.35 -c "
  aws --endpoint-url http://storage:8333 s3 mb s3://$S3_BUCKET >/dev/null 2>&1 || true
  aws --endpoint-url http://storage:8333 s3 sync /backup s3://$S3_BUCKET --delete --only-show-errors"

log "3/4 Vetores"
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp --network "$NET" -v "$SRC/vetores:/backup:ro" --entrypoint sh curlimages/curl:8.11.1 -c '
  set -eu
  for f in /backup/*.snapshot; do
    [ -e "$f" ] || continue
    c=$(basename "$f" .snapshot)
    curl -fsS -X DELETE "http://qdrant:6333/collections/$c" >/dev/null || true
    curl -fsS -X POST "http://qdrant:6333/collections/$c/snapshots/upload?priority=snapshot&wait=true" -F "snapshot=@$f" >/dev/null
  done'

log "4/4 Trabalho interrompido"
# O que estava na fila no momento do backup não volta: fica como falha, com o motivo, e a pessoa usa
# "Tentar de novo" (processamento) ou "Refazer índice" (busca do chat).
sql "SET NOCOUNT ON; USE [$SQLSERVER_DATABASE];
     UPDATE app.Documents SET Status = 'Failed', FailureReason = N'O processamento foi interrompido por uma restauração de backup. Use Tentar de novo.'
       WHERE Status IN ('Uploaded', 'Queued', 'Processing');
     UPDATE app.Documents SET IndexStatus = 'Failed', IndexFailureReason = N'A indexação foi interrompida por uma restauração de backup. Refaça o índice.'
       WHERE IndexStatus = 'Indexing';
     SELECT @@ROWCOUNT;" >/dev/null

log "Subindo a aplicação"
compose up -d --no-build --wait api worker worker-ai web >/dev/null
log "Restauração concluída a partir de $SRC"

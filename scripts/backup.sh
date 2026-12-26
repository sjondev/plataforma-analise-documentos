#!/usr/bin/env bash
# Backup completo da instalação com Docker Compose (servidor VPS ou máquina local).
#
#   scripts/backup.sh                 # grava em ./backups/AAAA-MM-DD_HHMMSS
#   BACKUP_DIR=/srv/backups scripts/backup.sh
#
# O que entra: banco SQL Server (backup nativo com CHECKSUM), arquivos do armazenamento S3 (PDFs e imagens das
# páginas) e snapshots do Qdrant (vetores da busca, para não precisar recalcular). Redis (cache) e RabbitMQ
# (mensagens em trânsito) não entram: são refeitos sozinhos. O .env (segredos) também não entra: guarde-o à parte,
# num cofre de senhas. Roda com a aplicação no ar (o backup do SQL Server é consistente online).
set -euo pipefail

cd "$(dirname "$0")/.."
set -a
# shellcheck disable=SC1091
. ./.env
set +a

KEEP_DAYS="${BACKUP_KEEP_DAYS:-14}"
ROOT="${BACKUP_DIR:-./backups}"
DEST="$ROOT/$(date -u +%Y-%m-%d_%H%M%S)"
mkdir -p "$DEST/arquivos" "$DEST/vetores"
DEST="$(cd "$DEST" && pwd)"
compose() { docker compose "$@"; }
NET="$(docker inspect "$(compose ps -q storage)" --format '{{range $k, $v := .NetworkSettings.Networks}}{{$k}} {{end}}' | tr ' ' '\n' | grep '_dados$')"
log() { printf '[%s] %s\n' "$(date -u +%H:%M:%S)" "$*"; }

log "1/4 Banco de dados ($SQLSERVER_DATABASE)"
compose exec -T sqlserver sh -c 'mkdir -p /var/opt/mssql/backup && SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -Q "$0"' \
  "BACKUP DATABASE [$SQLSERVER_DATABASE] TO DISK = N'/var/opt/mssql/backup/banco.bak' WITH INIT, COPY_ONLY, COMPRESSION, CHECKSUM" >/dev/null
compose cp sqlserver:/var/opt/mssql/backup/banco.bak "$DEST/banco.bak"
compose exec -T sqlserver rm -f /var/opt/mssql/backup/banco.bak
MIGRATION="$(compose exec -T sqlserver sh -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -h -1 -W -d "$0" -Q "SET NOCOUNT ON; SELECT TOP 1 MigrationId FROM app.__EFMigrationsHistory ORDER BY MigrationId DESC"' "$SQLSERVER_DATABASE" | tr -d '\r')"

log "2/4 Arquivos (bucket $S3_BUCKET)"
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp --network "$NET" -e AWS_ACCESS_KEY_ID="$S3_ACCESS_KEY" -e AWS_SECRET_ACCESS_KEY="$S3_SECRET_KEY" \
  -e AWS_DEFAULT_REGION=us-east-1 -v "$DEST/arquivos:/backup" amazon/aws-cli:2.22.35 \
  --endpoint-url http://storage:8333 s3 sync "s3://$S3_BUCKET" /backup --only-show-errors

log "3/4 Vetores (Qdrant)"
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp --network "$NET" -v "$DEST/vetores:/backup" --entrypoint sh curlimages/curl:8.11.1 -c '
  set -eu
  for c in $(curl -fsS http://qdrant:6333/collections | grep -o "\"name\":\"[^\"]*\"" | cut -d\" -f4); do
    name=$(curl -fsS -X POST "http://qdrant:6333/collections/$c/snapshots?wait=true" | grep -o "\"name\":\"[^\"]*\"" | head -1 | cut -d\" -f4)
    curl -fsS -o "/backup/$c.snapshot" "http://qdrant:6333/collections/$c/snapshots/$name"
    curl -fsS -X DELETE "http://qdrant:6333/collections/$c/snapshots/$name" >/dev/null
  done'

log "4/4 Manifesto e conferência"
(
  cd "$DEST"
  {
    echo "criado_em=$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    echo "banco=$SQLSERVER_DATABASE"
    echo "ultima_migracao=$MIGRATION"
    echo "versao_do_codigo=$(git -C "$OLDPWD" rev-parse --short HEAD 2>/dev/null || echo desconhecida)"
    echo "arquivos=$(find arquivos -type f | wc -l)"
    echo "colecoes_de_vetores=$(find vetores -type f | wc -l)"
  } > MANIFESTO.txt
  find . -type f ! -name SHA256SUMS ! -name MANIFESTO.txt -print0 | sort -z | xargs -0 sha256sum > SHA256SUMS
)
log "Pronto: $DEST ($(du -sh "$DEST" | cut -f1))"

if [ "$KEEP_DAYS" -gt 0 ]; then
  find "$ROOT" -mindepth 1 -maxdepth 1 -type d -name '20*' -mtime +"$KEEP_DAYS" -print -exec rm -rf {} + | sed 's/^/Apagado backup antigo: /'
fi

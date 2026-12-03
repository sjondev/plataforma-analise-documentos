#!/usr/bin/env bash
# Copia o backup mais recente (ou a pasta indicada) para fora do servidor, no armazenamento criado em cloud/.
#
#   scripts/enviar-backup.sh                       # o mais recente de BACKUP_DIR
#   scripts/enviar-backup.sh /srv/backups/2026-12-02_030000
#
# Destino pelo .env (o mesmo NUVEM do cloud/nuvem.sh):
#   NUVEM=azure  BACKUP_AZURE_CONTA=<conta> e BACKUP_AZURE_CHAVE=<chave>   (ou AZURE_STORAGE_CONNECTION_STRING)
#   NUVEM=aws    BACKUP_S3_BUCKET=<bucket>  (a permissão vem da máquina; fora da AWS, AWS_ACCESS_KEY_ID e
#                AWS_SECRET_ACCESS_KEY; BACKUP_S3_ENDPOINT para outro provedor compatível com S3)
# Agendar logo depois do backup:
#   0 3 * * * cd /opt/plataforma && scripts/backup.sh && scripts/enviar-backup.sh >> /var/log/plataforma-backup.log 2>&1
set -euo pipefail
cd "$(dirname "$0")/.."
set -a
# shellcheck disable=SC1091
. ./.env
set +a

ROOT="${BACKUP_DIR:-./backups}"
SRC="${1:-$(find "$ROOT" -mindepth 1 -maxdepth 1 -type d -name '20*' | sort | tail -1)}"
[ -n "$SRC" ] && [ -f "$SRC/SHA256SUMS" ] || { echo "Nenhum backup completo encontrado em $ROOT"; exit 1; }
SRC="$(cd "$SRC" && pwd)"
NOME="$(basename "$SRC")"
NUVEM="${NUVEM:-azure}"
echo "Enviando $NOME para $NUVEM"

case "$NUVEM" in
  azure)
    docker run --rm --network host -v "$SRC:/backup:ro" \
      -e AZURE_STORAGE_ACCOUNT="${BACKUP_AZURE_CONTA:-}" -e AZURE_STORAGE_KEY="${BACKUP_AZURE_CHAVE:-}" \
      -e AZURE_STORAGE_CONNECTION_STRING="${AZURE_STORAGE_CONNECTION_STRING:-}" \
      mcr.microsoft.com/azure-cli:2.67.0 \
      az storage blob upload-batch --only-show-errors --no-progress --overwrite false \
        --destination "${BACKUP_AZURE_CONTAINER:-backups}" --destination-path "$NOME" --source /backup >/dev/null
    ;;
  aws)
    # --network host: usa a permissão da máquina (IMDSv2) sem precisar de chave.
    docker run --rm --network host -v "$SRC:/backup:ro" \
      -e AWS_ACCESS_KEY_ID -e AWS_SECRET_ACCESS_KEY -e AWS_DEFAULT_REGION="${AWS_DEFAULT_REGION:-sa-east-1}" \
      amazon/aws-cli:2.22.35 ${BACKUP_S3_ENDPOINT:+--endpoint-url "$BACKUP_S3_ENDPOINT"} \
      s3 sync /backup "s3://${BACKUP_S3_BUCKET:?defina BACKUP_S3_BUCKET}/$NOME" --only-show-errors
    ;;
  *) echo "NUVEM precisa ser azure ou aws"; exit 1 ;;
esac
echo "Enviado: $NOME"

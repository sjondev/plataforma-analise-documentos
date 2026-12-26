#!/usr/bin/env bash
# Cria (ou mostra/apaga) a infraestrutura na nuvem escolhida. A troca é uma variável só:
#
#   cloud/nuvem.sh plan                 # Azure (padrão)
#   NUVEM=aws cloud/nuvem.sh plan       # AWS
#   cloud/nuvem.sh apply | output | destroy
#
# Os valores (nome, tamanho, chave SSH, seu IP...) ficam em cloud/comum/variaveis.tfvars e servem para as duas.
# Login antes: "az login" (Azure) ou "aws configure"/SSO (AWS). "apply" cria recursos PAGOS.
set -euo pipefail
cd "$(dirname "$0")"
NUVEM="${NUVEM:-azure}"
case "$NUVEM" in azure | aws) ;; *) echo "NUVEM precisa ser azure ou aws (recebido: $NUVEM)"; exit 1 ;; esac
VARS="$PWD/comum/variaveis.tfvars"
[ -f "$VARS" ] || { echo "Crie $VARS a partir de comum/variaveis.tfvars.example"; exit 1; }
ACAO="${1:-plan}"
shift || true
terraform -chdir="$NUVEM" init -input=false >/dev/null
case "$ACAO" in
  plan | apply | destroy) terraform -chdir="$NUVEM" "$ACAO" -var-file="$VARS" "$@" ;;
  *) terraform -chdir="$NUVEM" "$ACAO" "$@" ;;
esac

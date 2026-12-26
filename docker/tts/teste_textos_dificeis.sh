#!/usr/bin/env bash
# Textos que já derrubaram o serviço de voz ou mudaram o sentido. Cada um precisa virar áudio (HTTP 200).
# Uso: docker/tts/teste_textos_dificeis.sh [url]   (padrão http://127.0.0.1:8080/synthesize)
set -euo pipefail
URL="${1:-http://127.0.0.1:8080/synthesize}"
textos=(
  "Protocolo 1234567890123456 registrado."
  "Chave de acesso da nota fiscal: 35241212345678000190550010000012341000012345."
  "Código de barras: 23790000000000000000000000000000000000000000000."
  "O locatário pagará 1/2 do valor e 3/4 da dívida."
  "Variação de -3,5% e desconto de -R\$ 200,00."
  "Audiência às 14:30 do dia 10/03/2025, processo 0001234-56.2024.8.26.0100."
)
falhas=0
for t in "${textos[@]}"; do
  corpo=$(python3 -c 'import json,sys; print(json.dumps({"text": sys.argv[1]}))' "$t")
  status=$(curl -s -o /dev/null -w '%{http_code}' -H 'Content-Type: application/json' -d "$corpo" "$URL")
  if [ "$status" = "200" ]; then echo "ok   $t"; else echo "FALHA ($status) $t"; falhas=$((falhas+1)); fi
done
exit "$falhas"

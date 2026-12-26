# Voz Cadu: pacote para o leitor de PDFs

Copiado do Neural Voice Studio, commit f3518b7. Não edite aqui: as mudanças são feitas lá.

- `voz.json`: modelo (endereço fixo e SHA-256), parâmetros e regras de som.
- `src/nvs/text/` e `dictionaries/termos.tsv`: leitura de contratos, leis e editais. Uso: `from nvs.text import normalize`.
  Mantenha as duas pastas na mesma posição relativa. Chame com o texto do documento ainda com as quebras de linha.
- `src/nvs/text/fonetica.py`: regras de som. Hoje nenhuma fica ligada (ver `voz.json`).
- Teste de clareza, com o tempo exato de cada trecho suspeito:
  `pip install faster-whisper numpy` e
  `PYTHONPATH=src python -m nvs.cli clareza --texto-cru --url http://127.0.0.1:8080/synthesize --voz pt_BR-cadu-medium --out saida`
  `--texto-cru` testa o normalizador de quem responde. Sem essa opção, o texto já vai por extenso.
  Só aceita endereço deste computador; para outro host, use `--permitir-host NOME`.
  `/synthesize` aceita até 6.000 caracteres; os 4 documentos cabem.

O modelo é CC0. O piper-tts e o espeak-ng são GPL-3.0: a licença para vender o aplicativo ainda não está decidida.

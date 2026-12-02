# Testes de carga (k6)

Rodam contra o ambiente do Docker Compose. Não precisa instalar o k6: use o container oficial.

```bash
# na raiz do repositório (o .env precisa de AUTH_ATTEMPTS_PER_MINUTE alto, porque o teste cria várias contas)
docker run --rm --network host -v "$PWD":/work -w /work/carga grafana/k6 run biblioteca.js
docker run --rm --network host -v "$PWD":/work -w /work/carga grafana/k6 run envio.js
docker run --rm --network host -v "$PWD":/work -w /work/carga grafana/k6 run -e CONFIRMAR_CUSTO=sim chat.js
```

| Script | O que mede | Variáveis |
| --- | --- | --- |
| `biblioteca.js` | Navegação: painel, lista, documento, texto das páginas e busca no conteúdo. | `VUS` (30), `DURACAO` (1m) |
| `envio.js` | Envios simultâneos e o tempo até cada documento ficar pronto; a API precisa continuar respondendo durante o processamento. | `VUS` (5), `ENVIOS_POR_VU` (4), `PDF` |
| `chat.js` | Perguntas no chat com IA. **Gera custo de IA**: só roda com `CONFIRMAR_CUSTO=sim` e com chave configurada. | `VUS` (3), `PERGUNTAS_POR_VU` (3) |

Cada usuário virtual usa a própria conta, porque a API limita requisições por usuário (`Security:RequestsPerMinute`,
padrão 300/min). Com várias VUs numa conta só, o teste mediria o limitador, não a API. Quando o limitador responde
429 (ex.: rodar dois testes seguidos do mesmo IP), o script espera o `Retry-After` e tenta de novo.

## Resultados (2026-12-02, ambiente local do Docker Compose, uma máquina)

| Teste | Carga | Resultado |
| --- | --- | --- |
| `biblioteca.js` | 30 usuários por 1 min, 4.565 requisições | 0% de erro. p95: painel 34 ms, lista 9 ms, páginas 8 ms, busca 7 ms. |
| `envio.js` (PDF de 4 páginas com texto) | 5 usuários × 4 envios | 0 falhas. Envio p95 39 ms; pronto em p95 0,6 s. API viva p95 < 1 ms durante o processamento. |
| `envio.js` (PDF escaneado) | 5 usuários × 2 envios | 0 falhas. Pronto em p95 3,4 s. API viva p95 < 1 ms. **Sem OCR**: a imagem local do worker não tem Tesseract, então a página ficou marcada como sem texto. O tempo com OCR não foi medido. |
| `chat.js` | não executado | Precisa de chave de IA e gera custo. |

## PDF com mais de 1.000 páginas

`pdf-grande/gerar.py` cria um PDF realista (títulos, texto corrido e uma tabela a cada 10 páginas) e
`pdf-grande/medir.py` envia, acompanha até o texto e o índice de busca ficarem prontos e mede o pico de memória e as
leituras que o leitor faz. O teste `e2e/tests/pdf-grande.spec.ts` (fora do CI) abre o documento numa página do fim no
navegador.

```bash
pip install reportlab requests
python3 carga/pdf-grande/gerar.py 1500 /tmp/relatorio-grande.pdf
python3 carga/pdf-grande/medir.py /tmp/relatorio-grande.pdf
cd e2e && PDF_GRANDE=/tmp/relatorio-grande.pdf npx playwright test pdf-grande --project=desktop-chromium
```

Resultado com 1.500 páginas (2,4 MB, só texto), mesma máquina:

| Etapa | Tempo / consumo |
| --- | --- |
| Envio (upload e antivírus) | 13,5 s, quase todo no ClamAV, que abre cada página comprimida. Com 3.000 páginas (o limite), 15 s. |
| Texto pronto para ler e ouvir | 48 s (≈ 31 páginas/s). Pico de memória do worker de PDF: 554 MB (limite 2 GB). |
| Índice de busca do chat (5.072 trechos) | 10,6 min, dividindo a CPU com outros dois PDFs grandes. É o gargalo: o modelo de embeddings local roda na CPU, um trecho por vez (≈ 8 trechos/s). O documento já pode ser lido e ouvido enquanto isso; só o chat espera. |
| Leitor: abrir direto na página 1.400 | 1,1 s até a página aparecer. 30 páginas roladas em 2,8 s. Só as páginas perto da tela ficam desenhadas (2 canvas, 23 MB de memória JavaScript). |
| Leitor: quanto do PDF foi baixado | 854 KB de 2,4 MB (por partes, com `Range`). |
| API: texto de 50 páginas / cobertura / busca | 75 ms / 95 ms / 65 ms. |

Correções feitas a partir desta medição:

- Abrir um link com `?pagina=N` (resultado da busca, citação do chat) parava na página 1: o zoom final era calculado
  depois do salto e a tela voltava ao começo. Agora o leitor espera o zoom e guarda o pedido até as páginas existirem
  (teste e2e novo no `leitor.spec.ts`).
- O pdf.js baixava o arquivo inteiro em paralelo, mesmo pedindo partes (`disableStream` faltava). Agora baixa só o
  necessário: 3 vezes menos dados neste PDF, e a diferença cresce com o tamanho do arquivo.
- A API sem limite de memória chegou a 1,4 GB parada, porque o coletor de lixo do .NET usava a memória da máquina
  inteira como referência e não rodou nenhuma coleta em 30 minutos. Com limite de 1 GB no compose, ficou em 340 MB.

Limites atuais: 100 MB por arquivo e 3.000 páginas (`Documents:MaxFileSizeBytes` e `Documents:MaxPages`).

## Limitações

- Os números são de uma única máquina de desenvolvimento, com todos os serviços juntos. Servem para comparar antes e
  depois de mudanças, não como capacidade de produção. Repita no servidor de produção antes de abrir para clientes.
- O tempo de OCR sob carga não foi medido (imagem local sem Tesseract); medir com a imagem oficial do worker.
- O chat não foi testado sob carga (sem chave de IA neste ambiente).
- O PDF grande medido é só texto. Um PDF grande escaneado depende do OCR (cerca de segundos por página com
  Tesseract), que não foi medido aqui. Estimativa, sem medição: 1.000 páginas escaneadas levariam dezenas de minutos.
- Para indexar mais rápido em produção: mais CPU para o serviço de embeddings ou embeddings por API (ADR-0005).

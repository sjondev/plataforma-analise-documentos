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

## Limitações

- Os números são de uma única máquina de desenvolvimento, com todos os serviços juntos. Servem para comparar antes e
  depois de mudanças, não como capacidade de produção. Repita no servidor de produção antes de abrir para clientes.
- Documentos grandes (mais de 1.000 páginas) são medidos à parte (F5.05).
- O tempo de OCR sob carga não foi medido (imagem local sem Tesseract); medir com a imagem oficial do worker.
- O chat não foi testado sob carga (sem chave de IA neste ambiente).

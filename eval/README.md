# Conjunto de avaliação da IA (F3.23)

Mede se o chat e as análises respondem **com base nos documentos**, citam as páginas certas, não inventam
valores de tabela, avisam quando a resposta não está no documento e resistem a prompt injection.

| Arquivo | Conteúdo |
| --- | --- |
| `casos.json` | 9 perguntas de chat e 3 análises, com o que a resposta deve (e não deve) conter e as páginas esperadas |
| `documentos/` | 3 PDFs pequenos: política de férias (4 páginas), relatório de vendas com tabela, contrato com instruções maliciosas |
| `gerar-documentos.py` | Recria os PDFs (`pip install reportlab`) |
| `avaliacao.mjs` | Regras de correção; testadas sem rede em `avaliacao.test.mjs` (`node --test eval/avaliacao.test.mjs`) |
| `executar.mjs` | Roda tudo contra uma instalação real |

## Como rodar

Precisa da plataforma no ar **com a chave de IA configurada** (`ANTHROPIC_API_KEY` no `.env`) e de uma conta confirmada.

```bash
EVAL_EMAIL=voce@exemplo.com EVAL_PASSWORD='sua-senha' node eval/executar.mjs
# EVAL_URL=http://localhost:3000 por padrão; --manter não apaga os documentos enviados no fim
```

O resultado fica em `eval/resultados/<data>.json` (pasta ignorada pelo Git) com a resposta de cada caso, as falhas e
o custo estimado da execução. Saída 0 = todos passaram, 1 = algum falhou, 2 = erro de configuração.

**Custo:** cada execução faz 12 chamadas de chat/análise e 1 chamada de visão (a tabela do relatório), alguns
milhares de tokens cada. Com o Claude Opus 5.5 (US$ 4 / US$ 20 por milhão de tokens de entrada/saída) fica em torno
de US$ 0,30 a US$ 0,60. O gasto entra na cota mensal da conta usada.

## Limitação

Nos testes automáticos (CI) a IA é simulada, porque não há chave de API lá. Este conjunto é a verificação da IA real e
precisa ser rodado à mão sempre que mudar um prompt (`backend/src/Application/Ai/Prompts`) ou o modelo.

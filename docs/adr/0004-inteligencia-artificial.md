# ADR-0004 — Inteligência artificial: provedores, custos e segurança

- Status: aceito
- Data: 2026-12-02

## Contexto

A fase 3 usa IA para três coisas: interpretar elementos visuais das páginas (gráficos, tabelas, diagramas,
fórmulas), gerar análises do documento inteiro (resumos e modos) e responder perguntas no chat com referências.
O dono do projeto tem acesso ao Claude (Anthropic) e à OpenAI e pediu os dois conectores, com o Claude como padrão.
Chamadas de IA custam dinheiro por token, podem falhar e recebem texto não confiável (o conteúdo dos PDFs).

## Decisão

### Abstração

- A aplicação depende só de `IAiGateway` (texto, saída estruturada em JSON Schema, streaming) e
  `IEmbeddingService` (vetores). Nenhum caso de uso conhece SDK de provedor.
- Por baixo, os conectores usam `Microsoft.Extensions.AI` (`IChatClient`):
  - **Anthropic (padrão)**: SDK oficial `Anthropic` (C#), modelo padrão `claude-opus-5-5`.
  - **OpenAI**: SDK oficial `OpenAI` via `Microsoft.Extensions.AI.OpenAI`; o modelo precisa ser configurado.
  - `Ai:Provider=None` desliga a IA. As telas mostram o motivo, nada finge funcionar.
- Visão: o worker de IA envia **a imagem PNG renderizada da página** (≤ 1600 px no lado maior) e o texto da página.
  O PDF original nunca sai do servidor.

### Separação de workers

- `Worker:Role=Pdf`: abre PDFs, faz OCR (Tesseract `por`), renderiza páginas e indexa. Não tem chaves de IA.
- `Worker:Role=Ai`: chama o provedor de IA. Só lê as imagens já renderizadas, nunca o PDF.
  Um PDF malicioso que explore o parser não alcança as chaves.

### Custos e cota

- Cada chamada registra tokens de entrada/saída e custo estimado (`AiUsages`), por usuário, operação e documento.
- Cota mensal em dólares por usuário (`Ai:MonthlyBudgetUsdPerUser`, padrão US$ 5). Ao atingir, a API responde
  429 `ai_quota_exceeded` **antes** de chamar o provedor.
- Preços configuráveis por modelo (`Ai:Prices`). A validação de inicialização exige preço para o modelo configurado.
- Cache no Redis por hash do arquivo + versão do prompt + modo + modelo (30 dias): repetir uma análise não gasta.

### Prompts versionados

- Prompts são arquivos `Application/Ai/Prompts/*.vN.md` embutidos no assembly. Cada resultado salvo guarda a versão
  (ex.: `visual@1`, `analysis@1+summarize-part@1`). Mudar um prompt = novo arquivo `v2`, e o cache antigo deixa de valer.

### Proteção contra prompt injection

- O conteúdo do documento só vai na mensagem do usuário, dentro de marcações `<documento>`/`<pagina>`. Nunca nas instruções.
- `<` e `>` do conteúdo viram `‹` e `›`, então o texto do PDF não consegue fechar a marcação nem abrir outra.
- Toda instrução de sistema começa com as regras de segurança (`common-safety.v1.md`): o conteúdo é dado, não comando.
- Saída estruturada validada por JSON Schema; resposta inválida é tentada uma vez e depois descartada com erro claro.
- Testado em `IntelligenceTests.Texto_do_documento_nao_consegue_se_passar_por_instrucao` e nos testes unitários.

## Consequências

- Trocar de provedor é configuração (`Ai:Provider`), sem mudar casos de uso.
- Nos testes de integração, a IA é o único serviço simulado (`FakeAiChatClient`), porque não há chave de API no CI.
  A integração real com Claude/OpenAI precisa ser validada com uma chave (ver conjunto de avaliação em `eval/`).
- A chave da API é cobrada à parte dos planos de chat (Claude Pro/Max, ChatGPT Plus).

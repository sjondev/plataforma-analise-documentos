# ADR-0006 — Estudo, repetição espaçada, comparação e exportação

- Status: aceito
- Data: 2026-12-02

## Contexto

A fase 4 transforma a leitura em estudo: modo estudo, flashcards, questionários com correção, destaques no PDF,
categorias, busca no conteúdo, comparação entre documentos, exportação e um painel com números reais.
Regras do produto: nada de função de mentira, tudo que depende de IA explica quando a IA não está configurada,
e cada limitação fica documentada.

## Decisão

- **Gerações de IA assíncronas** (`StudyGeneration`, `Comparison`): mesmo caminho das análises (outbox → RabbitMQ →
  worker de IA → evento SignalR `studyProgress`). O conteúdo do documento é montado por `DocumentContentBuilder`
  (extraído do `AnalysisRunner`): inteiro quando cabe, senão resumos por partes reaproveitados.
- **Saída estruturada validada**: prompts versionados `flashcards.v1`, `quiz.v1`, `compare.v1` e `analysis.v2`
  (modo `Study`). A resposta passa por `CompleteStructuredAsync<T>` e por uma limpeza no worker (itens incompletos e
  páginas inexistentes são descartados).
- **Repetição espaçada SM-2** no domínio (`Flashcard.Review`): `Again` = 10 minutos e lapso; 1ª revisão 1 dia
  (4 com `Easy`), 2ª 6 dias (3 com `Hard`), depois intervalo × facilidade (`Hard` usa ×1,2 em vez da
  facilidade, `Easy` multiplica mais 1,3); a facilidade começa em 2,5 e muda pela fórmula do SM-2 (cai em `Again` e
  `Hard`, sobe em `Easy`), com mínimo de 1,3. Escolhido por ser simples, conhecido e testável sem IA.
- **Correção do questionário no servidor**: o gabarito nunca vai para o navegador antes do envio. A tentativa guarda
  as respostas e a nota.
- **Destaques ancorados na página**: retângulos normalizados (0–1) da seleção na camada de texto do pdf.js, mais o
  texto citado. Funcionam em qualquer zoom e não dependem do texto ser único na página.
- **Busca no conteúdo**: `LIKE` no texto das páginas (inclusive OCR), com trecho em volta. Simples e exata; a busca
  semântica continua sendo a do chat (ADR-0005).
- **Exportação**: Markdown direto e PDF gerado com PdfPig e a fonte Liberation Sans embutida (licença SIL OFL,
  arquivo incluído), para acentos do português funcionarem sem depender de fontes do servidor. Desde a fase 7, a
  DejaVu Sans (licença Bitstream Vera, arquivo incluído) entra como fonte de apoio para símbolos (✓, ★, ⚠, setas,
  matemática), e as tabelas saem em grade.
- **Histórico derivado** das tabelas existentes (documentos, progresso, análises, conversas, flashcards, tentativas,
  comparações, destaques), sem tabela de eventos nova.

## Limitações conhecidas

- Geração de flashcards, questionários, modo estudo e comparação só foram validados com a IA simulada dos testes;
  falta validar com uma chave real (Anthropic ou OpenAI).
- As perguntas de autoavaliação do modo estudo ganharam gabarito comentado na fase 7 (`analysis@3`, seção `## Gabarito`,
  escondida até a pessoa pedir). Não há correção automática da resposta escrita; correção existe só nos questionários.
- Busca no conteúdo é literal (contém o texto), sem ranking por relevância nem sinônimos.
- Histórico: revisões de flashcards e destaques aparecem agrupados por dia e documento, e só a revisão mais recente
  de cada flashcard conta, porque não guardamos cada revisão individual.
- O PDF exportado tem formatação simples (títulos, listas, parágrafos e tabelas em grade, sem negrito no meio do
  texto). Emoji não cabem no PdfPig: os comuns viram o símbolo equivalente (✅ → ✔) e os demais são omitidos; o
  Markdown exportado mantém todos.
- Destaques dependem da camada de texto: em página escaneada (só OCR) dá para anotar a página inteira, mas não
  selecionar um trecho.

## Consequências

- Nenhuma infraestrutura nova; reaproveita fila, cache, cota de IA e SignalR.
- Uma migração (`EstudoOrganizacao`) cria as tabelas de categorias, destaques, flashcards, gerações, questionários,
  tentativas e comparações.

# Rotas da API por fluxo

Todas as rotas ficam em `/api/v1`. O contrato completo (campos, tipos e respostas) está em
[`openapi-v1.json`](openapi-v1.json) e no Swagger (`/swagger`, só em desenvolvimento).

Regras que valem para todas:

- **Sessão por cookie** (`HttpOnly`, `Secure`, `SameSite=Strict`). Sem sessão, a API responde 401.
- **CSRF**: toda chamada que altera algo (POST, PUT, DELETE) envia o cabeçalho `X-XSRF-TOKEN` com o token de
  `GET /auth/csrf`. Peça um token novo depois de login e logout.
- **Dono**: cada documento, pasta, conversa, análise e áudio pertence a um usuário. Recurso de outra pessoa responde
  **404** (nunca 403), para não revelar que existe.
- **Erros** no formato Problem Details (RFC 9457), com `code` quando a interface precisa tratar o caso
  (ex.: `ai_quota_exceeded`, `ai_not_configured`, `tts_unavailable`, `duplicate`).
- **Limites de taxa**: login e cadastro mais restritos; chat e análises com limite próprio (`Security:AiRequestsPerMinute`).

## 1. Conta

| Rota | Para quê |
| --- | --- |
| `GET /auth/csrf` | Token antiforgery. O app chama ao abrir e depois de login/logout. |
| `POST /auth/register` | Cria a conta e envia o e-mail de confirmação (não faz login). |
| `POST /auth/confirm-email` | Confirma o e-mail com os dados do link. |
| `POST /auth/resend-confirmation` | Reenvia o link. Sempre 202, exista ou não a conta. |
| `POST /auth/login` | Cria a sessão. Conta sem e-mail confirmado não entra. |
| `GET /auth/me` | Usuário logado (401 sem sessão). |
| `POST /auth/logout` | Encerra a sessão no servidor. |
| `POST /auth/forgot-password` | Envia o link de nova senha. Sempre 202. |
| `POST /auth/reset-password` | Troca a senha e encerra todas as sessões. |

**Fluxo:** csrf → register → (e-mail) → confirm-email → login → csrf de novo → app.

## 2. Biblioteca

| Rota | Para quê |
| --- | --- |
| `POST /documents` | Envia um PDF (multipart, campo `file`, até 100 MB). Antivírus e validação antes de aceitar. Responde 201 com o documento em `Queued`. Arquivo igual a outro da biblioteca responde 409 `duplicate`, a menos que `?allowDuplicate=true`. |
| `GET /documents` | Lista com busca (título e texto), filtros (pasta, etiqueta, favorito, situação), ordenação e paginação. |
| `GET /documents/recent` | Abertos recentemente. |
| `GET /documents/{id}` | Detalhe e situação: processamento (`status`, `stage`, `progressPercent`), páginas sem texto, páginas por OCR, índice de busca (`indexStatus`) e análise visual (`visualStatus`, `visualStatusReason`). |
| `PUT /documents/{id}/title`, `/folder`, `/favorite`, `/tags` | Organização. |
| `POST /documents/{id}/reprocess` | Tenta de novo um documento com falha. |
| `DELETE /documents/{id}` | Apaga documento, texto, imagens das páginas, índice de busca, análises e o vínculo com conversas. |
| `GET/POST /folders`, `PUT/DELETE /folders/{id}` | Pastas (apagar não apaga documentos). |
| `GET /tags` | Etiquetas com contagem. |

## 3. Processamento (assíncrono)

O envio só coloca o documento na fila. Os workers fazem o resto e avisam o navegador pelo SignalR
(`/api/hubs/documents`), só para o dono:

1. **Worker de PDF** (sem internet, sem chaves de IA): extrai o texto e a estrutura (títulos, parágrafos, notas),
   faz **OCR** (Tesseract, português) nas páginas sem texto, renderiza as páginas com gráficos/tabelas/imagens.
   Evento `documentProgress` a cada etapa. Ao terminar, `status = Ready`.
2. **Índice de busca** (worker de PDF): divide o texto em trechos com contexto (título, seção, páginas), gera os
   embeddings e grava no Qdrant com o dono. Evento `documentInsights` (`indexStatus`: `Indexing` → `Indexed`).
3. **Análise visual** (worker de IA, só lê as imagens renderizadas): interpreta gráficos, tabelas, diagramas,
   fórmulas e anotações, e indexa o resultado para o chat. Evento `documentInsights` (`visualStatus`).

| Rota | Para quê |
| --- | --- |
| `GET /documents/{id}/coverage` | Relatório de cobertura: por página, de onde veio o texto (camada de texto ou OCR, com confiança), se tem elementos visuais, se foram analisados e o motivo de qualquer limitação. |
| `GET /documents/{id}/elements?page=N` | Elementos visuais interpretados: explicação, fatos, interpretação (separados), dados da tabela ou do gráfico (valores aproximados marcados), modelo e versão do prompt. |
| `POST /documents/{id}/elements/reanalyze` | Refaz a análise visual das páginas que ficaram sem (IA desligada, falha, cota). 202. |
| `POST /documents/{id}/index` | Refaz o índice de busca (documento antigo, falha ou troca de modelo de embeddings). 202. |

## 4. Leitura e "Ouvir"

| Rota | Para quê |
| --- | --- |
| `GET /documents/{id}/file` | PDF original, com `Range` (206) para o leitor baixar por partes. |
| `GET /documents/{id}/pages?from=&to=` | Texto das páginas (até 50 por vez), inclusive o texto do OCR. Usado pelo "Ouvir" e pela busca no texto. |
| `GET/PUT /documents/{id}/progress` | Onde parou (página e frase do "Ouvir"). |
| `GET/POST /documents/{id}/bookmarks`, `DELETE .../{bookmarkId}` | Marcadores. |

## 4.1 Áudio baixável do "Ouvir" (adição da Fase 2)

O servidor transforma o texto do documento (inteiro, um capítulo ou um intervalo de páginas) em **MP3**, que fica
guardado para baixar e ouvir offline quantas vezes a pessoa quiser. A voz padrão é gratuita e roda no próprio servidor
(Piper, português do Brasil, container `tts`); pode ser trocada por um serviço de voz externo só pelo `.env`
(`TTS_PROVIDER=Http`). Detalhes e contrato do serviço de voz: [ADR-0006](../adr/0006-audio-baixavel.md).

| Rota | Para quê |
| --- | --- |
| `GET /audio/status` | Se o serviço de voz está no ar (`available`, e `reason` se não estiver), o provedor (`Local` ou `Http`) e as vozes (`id`, `name`, `language`, `isDefault`, `isPaid`). A tela usa para mostrar ou explicar o recurso. |
| `GET /documents/{id}/audios` | Áudios do documento, do mais novo para o mais antigo, com `status`, `progressPercent`, `durationSeconds`, `sizeBytes` e `skippedPages`. |
| `POST /documents/{id}/audios` | Pede um áudio. Corpo (tudo opcional): `pageStart`, `pageEnd` (sem páginas = documento inteiro), `title` (nome do capítulo), `voice` (sem = padrão), `speed` (0,5 a 2). **202** com o áudio em `Queued`; **200** com o existente se já houver um igual (mesmas páginas, voz e velocidade) pronto ou em andamento. |
| `GET /documents/{id}/audios/{audioId}` | Um áudio e a situação dele. |
| `GET /documents/{id}/audios/{audioId}/file` | O MP3 (`audio/mpeg`), com `Range` (206). Por padrão vem como anexo (`attachment`, nome "Documento - Capítulo.mp3"); `?download=false` para tocar no navegador. 409 se ainda não está pronto. |
| `POST /documents/{id}/audios/{audioId}/retry` | Tenta de novo um áudio com falha. 202. |
| `DELETE /documents/{id}/audios/{audioId}` | Apaga o áudio e o arquivo. Se ainda estiver sendo gerado, a geração para. |

**Fluxo:**

1. A tela chama `GET /audio/status`. Se `available = false`, mostra o `reason` e não oferece o botão de gerar.
2. `POST /documents/{id}/audios`. A API valida antes de enfileirar e responde com o status HTTP normal se algo impedir:
   404 (documento de outra pessoa), 409 (documento ainda processando, 3 áudios já sendo gerados pela pessoa ou limite
   de áudios do documento), 400 (páginas fora do documento, velocidade fora da faixa, voz que não existe),
   503 `tts_unavailable` (serviço de voz fora do ar).
3. O **worker de PDF** lê o texto das páginas (inclusive o do OCR), divide em partes no fim das frases e pede o MP3 de
   cada parte ao serviço de voz, juntando tudo num arquivo só. O andamento chega pelo SignalR no evento
   **`audioProgress`** (`audioId`, `documentId`, `status`: `Queued` → `Generating` → `Ready` ou `Failed`,
   `progressPercent`, `failureReason`). Páginas sem texto são puladas e contadas em `skippedPages`.
4. Pronto: `GET .../file` baixa o MP3. O arquivo de um áudio pronto não muda, então o navegador pode guardá-lo.
5. Falhou (serviço de voz fora do ar depois de 3 tentativas, só páginas sem texto, texto acima de
   `Audio:MaxCharactersPerAudio`): `failureReason` explica; `retry` tenta de novo.

Apagar o documento apaga também todos os áudios dele.

## 5. Chat com referências

| Rota | Para quê |
| --- | --- |
| `GET /ai/status` | Se a IA está configurada (e o motivo se não estiver), provedor, modelo e gasto do mês × limite. A interface usa para explicar por que o chat está indisponível. |
| `POST /conversations` | Cria uma conversa sobre 1 a 10 documentos do usuário. 201. |
| `GET /conversations?documentId=` | Conversas (todas ou só as de um documento). |
| `GET /conversations/{id}` | Conversa com mensagens e referências. |
| `PUT /conversations/{id}/title`, `DELETE /conversations/{id}` | Renomear e apagar. |
| `POST /conversations/{id}/messages` | Pergunta. Resposta em **Server-Sent Events**. |

**Fluxo de uma pergunta** (`POST /conversations/{id}/messages`, corpo `{ "question": "..." }`):

1. Antes do streaming, a API valida e responde com o status HTTP normal se algo impedir:
   404 (conversa de outra pessoa), 503 `ai_not_configured`, 409 (documento ainda processando ou sem índice),
   429 `ai_quota_exceeded` (cota mensal) ou 429 de limite de taxa.
2. Busca híbrida: páginas citadas na pergunta ("página 15", "páginas 10 e 20") entram com prioridade; busca
   semântica no Qdrant (sempre filtrada pelo dono e pelos documentos da conversa) e busca por palavras no SQL Server,
   combinadas por RRF. Se a busca semântica estiver fora do ar, segue só com palavras e avisa.
3. Eventos, nesta ordem:
   - `sources`: trechos encontrados, numerados `[1]`, `[2]`... com documento, página(s), seção e trecho.
   - `delta` (vários): o texto da resposta conforme a IA escreve. Referências no formato `[n]`.
   - `error` (opcional): a resposta foi interrompida (ex.: provedor fora do ar).
   - `done`: a mensagem salva, com `citations` (só as referências usadas), `grounding`
     (`Grounded`, `Partial`, `NotFound`, `Unanswered`) e `usesExternalKnowledge`.
4. Se nada for encontrado, a resposta diz isso (`NotFound`) em vez de inventar. Conhecimento de fora do documento
   só aparece em parágrafo começando com "Conhecimento externo:" e marca `usesExternalKnowledge`.

Na interface, clicar numa referência abre a página no PDF (lado a lado no computador; no celular troca para a aba do PDF).
Links diretos: `/documentos/{id}?pagina=N`.

## 6. Análises do documento

| Rota | Para quê |
| --- | --- |
| `POST /documents/{id}/analyses` | Pede uma análise: `Quick`, `Detailed`, `Executive`, `Technical`, `Critical` ou `Custom` (com `instruction`). 202 com a análise em `Queued` (ou já `Done`, reaproveitada do cache). |
| `GET /documents/{id}/analyses` | Histórico. |
| `GET /documents/{id}/analyses/{analysisId}` | Resultado em Markdown, com páginas no formato `[p. N]`, modelo e versão do prompt. |
| `DELETE /documents/{id}/analyses/{analysisId}` | Apaga do histórico. |

**Fluxo:** a API valida (dono, documento pronto, IA configurada, cota) e põe na fila. O worker de IA lê o
documento inteiro: se cabe numa chamada, analisa direto; se não, resume por partes (cada resumo parcial fica salvo
e é reaproveitado) e analisa os resumos, sem truncar o documento. O progresso chega pelo evento `analysisProgress`.
O resultado fica em cache no Redis por hash do arquivo + modo + instrução + versão do prompt + modelo: repetir a
mesma análise não gasta tokens (`fromCache = true`).

## 7. Sistema

| Rota | Para quê |
| --- | --- |
| `GET /system/info` | Versão e ambiente. |
| `GET /health/live`, `GET /health/ready` | Saúde (fora de `/api/v1`). `ready` verifica SQL Server, Redis, RabbitMQ, storage, antivírus, Qdrant e embeddings. |

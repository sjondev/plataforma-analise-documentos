# Rotas da API por fluxo

Todas as rotas ficam em `/api/v1`. O contrato completo (campos, tipos e respostas) está em
[`openapi-v1.json`](openapi-v1.json) e no Swagger (`/swagger`, só em desenvolvimento).

Regras que valem para todas:

- **Sessão por cookie** (`HttpOnly`, `Secure`, `SameSite=Strict`) no app web, ou **token** (`Authorization: Bearer`) no aplicativo do celular (ver "Aplicativo do celular"). Sem sessão, a API responde 401.
- **CSRF**: toda chamada que altera algo (POST, PUT, DELETE) envia o cabeçalho `X-XSRF-TOKEN` com o token de
  `GET /auth/csrf`. Peça um token novo depois de login e logout.
- **Dono**: cada documento, pasta, conversa, análise e áudio pertence a um usuário. Recurso de outra pessoa responde
  **404** (nunca 403), para não revelar que existe.
- **Erros** no formato Problem Details (RFC 9457), com `code` quando a interface precisa tratar o caso
  (ex.: `ai_quota_exceeded`, `ai_not_configured`, `tts_unavailable`, `duplicate`). Vale também quando o cliente pede outro formato
  (o chat pede `Accept: text/event-stream`): o erro vem em JSON com o status certo.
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

### Aplicativo do celular (tokens)

O aplicativo (Flutter, pasta `mobile/`) não usa cookie. Ele manda `Authorization: Bearer <access token>` e o
cabeçalho `X-App-Client`. Sem cookie de sessão, CSRF não se aplica: requisições com esses cabeçalhos dispensam o
`X-XSRF-TOKEN` (um site de terceiros não consegue mandá-los pelo navegador, porque a API não libera CORS para eles).
Se houver cookie de sessão, o token antiforgery continua obrigatório.

| Rota | Para quê |
| --- | --- |
| `POST /auth/app/login` | `{ email, password }`. Mesmas regras do login web (bloqueio, e-mail não confirmado = 403). Devolve `accessToken` (15 minutos), `accessTokenExpiresAt`, `refreshToken` e `user`. |
| `POST /auth/app/refresh` | `{ refreshToken }`. Devolve um par novo; o refresh token anterior deixa de valer. Reusar um refresh token já trocado encerra a sessão inteira (sinal de que foi copiado) e responde 401. |
| `POST /auth/app/logout` | `{ refreshToken }`. Encerra a sessão. Sempre 204. |

A sessão do app é a mesma tabela de sessões do web: sair, trocar a senha ou excluir a conta faz o access token
parar de valer na hora (a API confere a sessão a cada requisição), sem esperar os 15 minutos. A sessão dura 30 dias
desde a última renovação. As demais rotas (`register`, `forgot-password`, `me` etc.) funcionam igual com o token.
O SignalR recebe o token na query (`/api/hubs/documents?access_token=...`), porque o WebSocket não leva cabeçalho.

**Fluxo do app:** register → (e-mail) → confirm-email (pelo link, no navegador) → app/login → guarda os tokens no
armazenamento seguro → chamadas com Bearer → app/refresh antes de vencer (ou ao receber 401) → app/logout.

### Seus dados (LGPD)

| Rota | Para quê |
| --- | --- |
| `GET /account/export` | Baixa um ZIP com tudo da conta: perfil, documentos originais, texto das páginas, análises, conversas, estudo, destaques, uso de IA, termos aceitos, sessões e registro de atividades. Fica registrado no histórico de atividades. |
| `DELETE /account` | Corpo `{ "password": "..." }`. Senha errada: 400 "Senha incorreta.". Certa: apaga a conta e tudo dela, encerra a sessão e responde 204. Os arquivos guardados e o índice de busca são apagados pelo worker, a partir de mensagens gravadas na mesma transação (outbox), então não se perdem se o worker estiver parado. |

| `GET /account/terms/confidential-mode` | Termo do modo sigiloso: `{ term, version, title, text, acceptedVersion, acceptedAt, needsAcceptance }`. `needsAcceptance` é verdadeiro se a pessoa nunca aceitou ou aceitou uma versão anterior. O texto está em Markdown simples (um item de lista por linha). |
| `POST /account/terms/confidential-mode/acceptances` | Corpo `{ "version": 1 }`. Grava o aceite com a versão, a data e o navegador ou aparelho (User-Agent), e registra `privacy.term_accepted` no histórico de atividades. Responde o mesmo corpo do `GET`. Versão diferente da atual: 409 "O termo do modo sigiloso mudou...". Cada aceite é um registro novo (o histórico fica guardado) e entra no `termos-aceitos.json` do `GET /account/export`. |

**Fluxo:** tela Conta → "Baixar meus dados" → `GET /account/export`. "Excluir conta" → senha → `DELETE /account` → tela de entrar.

**Modo sigiloso:** biblioteca → "Modo sigiloso" → `GET /account/terms/confidential-mode` → se `needsAcceptance`,
popup com o termo → "Li e aceito" → `POST .../acceptances` → escolher o PDF. O PDF é aberto no aparelho e nunca é
enviado: não há rota para ele. Sem internet, web e app usam o último termo guardado no aparelho (se já aceito).

A retenção roda sozinha na API a cada 6 horas (sem rota): registro de atividades com mais de 180 dias, sessões
encerradas há mais de 30 dias, uso de IA com mais de 400 dias e contas sem e-mail confirmado há mais de 7 dias são
apagados. Os prazos ficam na seção `Privacy` da configuração.

## 2. Biblioteca

| Rota | Para quê |
| --- | --- |
| `POST /documents` | Envia um PDF (multipart, campo `file`, até 100 MB). Antivírus e validação antes de aceitar. Responde 201 com o documento em `Queued`. Arquivo igual a outro da biblioteca responde 409 `duplicate`, a menos que `?allowDuplicate=true`. |
| `GET /documents` | Lista com busca (título e texto), filtros (pasta, etiqueta, categoria `categoryId` ou `uncategorized=true`, favorito, situação), ordenação e paginação. |
| `GET /documents/recent` | Abertos recentemente. |
| `GET /documents/{id}` | Detalhe e situação: processamento (`status`, `stage`, `progressPercent`), páginas sem texto, páginas por OCR, índice de busca (`indexStatus`) e análise visual (`visualStatus`, `visualStatusReason`). |
| `PUT /documents/{id}/title`, `/folder`, `/favorite`, `/tags`, `/category` | Organização. `category` recebe `{ "categoryId": null }` para tirar a categoria. |
| `POST /documents/{id}/reprocess` | Tenta de novo um documento com falha. |
| `DELETE /documents/{id}` | Apaga documento, texto, imagens das páginas, índice de busca, análises, destaques, flashcards, questionários, comparações que o incluem e o vínculo com conversas. |
| `GET/POST /folders`, `PUT/DELETE /folders/{id}` | Pastas (apagar não apaga documentos). |
| `GET /tags` | Etiquetas com contagem. |
| `GET/POST /categories`, `PUT/DELETE /categories/{id}` | Categorias com cor (`gray`, `blue`, `green`, `yellow`, `orange`, `red`, `purple`, `pink`) e contagem de documentos. Nome repetido (sem diferenciar maiúsculas) responde 409; máximo de 50. Apagar tira a categoria dos documentos, sem apagá-los. |
| `GET /search?q=&documentId=` | Busca dentro do texto dos PDFs (inclusive OCR), por relevância: até 50 páginas, com trecho em volta e o motivo (`match`): `Exact` (frase exata), `Words` (as palavras, sem acento e em qualquer ordem, pontuação BM25) ou `Meaning` (mesmo assunto por embeddings, acha sinônimos). As três listas são juntas pela mesma fusão do chat (RRF), com peso maior para a frase exata. `meaningAvailable` = `false` quando a busca por sentido está fora do ar (segue só com palavras). Abre direto na página (`/documentos/{id}?pagina=N`). |

**Busca por sentido: limite medido.** Um trecho só entra pelo sentido com semelhança (cosseno) de pelo menos 0,35. Com o
modelo local padrão (`paraphrase-multilingual-MiniLM-L12-v2`), num relatório de teste, buscas com o mesmo assunto em outras
palavras ficaram entre 0,37 e 0,59 ("previsões a cada trimestre", "faturamento por área geográfica",
"correção pela inflação") e buscas sem relação ficaram em 0,24 ou menos ("lucro", "contrato de aluguel", "futebol").
A margem é pequena: sinônimos mais distantes podem não aparecer e, de vez em quando, um trecho pouco relacionado
aparece marcado como "parecido pelo sentido". Embeddings por API (ADR-0005) tendem a separar melhor.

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
| `GET /documents/{id}/pages/{page}/ocr-layout` | Posição das palavras de uma página digitalizada (`lines`: `y`, `h` e `words` com `text`, `x`, `w`, tudo em frações da página, 0 a 1). O leitor monta com isso uma camada de texto invisível sobre a imagem, para selecionar, copiar e destacar trechos como numa página com texto. Vazia em páginas com texto próprio e em páginas digitalizadas processadas antes da fase 7. 404 se o documento não é seu ou a página não existe. |
| `GET/PUT /documents/{id}/progress` | Onde parou (página e frase do "Ouvir"). |
| `GET/POST /documents/{id}/bookmarks`, `DELETE .../{bookmarkId}` | Marcadores. |

## 4.1 Áudio baixável do "Ouvir" (melhoria da Fase 8)

O servidor transforma o texto do documento (inteiro, um capítulo ou um intervalo de páginas) em **MP3**, que fica
guardado para baixar e ouvir offline quantas vezes a pessoa quiser. A voz padrão é gratuita e roda no próprio servidor
(Piper, português do Brasil, container `tts`, vozes Faber, Cadu e Jeff); pode ser trocada por um serviço de voz externo
só pelo `.env` (`TTS_PROVIDER=Http`). Com `AZURE_SPEECH_KEY` e `AZURE_SPEECH_REGION`, aparecem também **vozes neurais
pagas** da Azure (`isPaid = true`, ids com o prefixo `azure:`), com cota mensal de caracteres por pessoa. Detalhes e contrato do serviço de voz: [ADR-0013](../adr/0013-audio-baixavel.md).

| Rota | Para quê |
| --- | --- |
| `GET /audio/status` | Se o serviço de voz está no ar (`available`, e `reason` se não estiver), o provedor da voz do servidor (`Local` ou `Http`), as vozes (`id`, `name`, `language`, `isDefault`, `isPaid`) e, se houver voz paga, `paidQuota` (`usedCharacters`, `limitCharacters` do mês da pessoa). A voz padrão é sempre grátis. |
| `GET /audio/library` | Para o botão "Baixar áudio" da biblioteca: o áudio do documento inteiro de cada documento da pessoa numa chamada só (`documentId`, `audioId`, `status`, `progressPercent`, `durationSeconds`, `sizeBytes`, `failureReason`). Vale o pronto mais novo; senão o que está sendo gerado; senão a última falha. Documentos sem esse áudio não aparecem. |
| `GET /documents/{id}/audios` | Áudios do documento, do mais novo para o mais antigo, com `status`, `progressPercent`, `durationSeconds`, `sizeBytes`, `skippedPages`, `provider` e `isPaid`. |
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
   503 `tts_unavailable` (serviço de voz fora do ar), 429 `tts_quota_exceeded` (voz paga: o trecho passaria da cota do
   mês; a estimativa é o texto das páginas pedidas).
3. Voz do servidor (`Local`): o **worker de PDF** (sem internet) gera. Voz online (paga ou `Http`): o **worker de IA**
   (com internet) gera. Os dois leem o texto das páginas (inclusive o do OCR), dividem em partes no fim das frases e
   pedem o MP3 de cada parte ao provedor da voz, juntando tudo num arquivo só. O andamento chega pelo SignalR no evento
   **`audioProgress`** (`audioId`, `documentId`, `status`: `Queued` → `Generating` → `Ready` ou `Failed`,
   `progressPercent`, `failureReason`). Páginas sem texto são puladas e contadas em `skippedPages`.
4. Pronto: `GET .../file` baixa o MP3. O arquivo de um áudio pronto não muda, então o navegador pode guardá-lo.
5. Falhou (serviço de voz fora do ar depois de 3 tentativas, só páginas sem texto, texto acima de
   `Audio:MaxCharactersPerAudio`): `failureReason` explica; `retry` tenta de novo (voz paga: confere a cota de novo; o
   áudio falho não conta na cota).

**Na biblioteca (sem abrir o documento):** ao lado do play de cada documento pronto há o botão "Baixar áudio". Um
toque pede o áudio do documento inteiro com a voz padrão (`POST /documents/{id}/audios` sem corpo; se o último falhou,
`retry`), mostra o andamento e, quando fica pronto, baixa sozinho na web; no app, avisa e abre o "Compartilhar" para
salvar o MP3. Se já estiver pronto, o botão baixa direto.

**Voz paga e privacidade:** com voz paga, o texto do trecho vai para a Microsoft (Azure) gerar o áudio; a tela avisa
antes de gerar. O modo sigiloso não tem MP3 (o documento nem chega ao servidor), então nunca usa voz online.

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
| `GET /documents/{id}/analyses/{analysisId}/export?format=Md\|Pdf` | Baixa a análise em Markdown ou PDF (com documento, modo, data, modelo e versão do prompt). No PDF, tabelas saem em grade (cabeçalho repetido em cada página) e símbolos usam uma fonte de apoio; emoji comuns viram o símbolo equivalente e os outros são omitidos (o Markdown mantém tudo). |

O modo `Study` (modo estudo) gera um material de estudo: visão geral, explicações por assunto, exemplos práticos,
glossário, revisão por assunto com perguntas de autoavaliação numeradas (**P1.**, **P2.**…) e, por último, `## Gabarito`
com a resposta de cada pergunta, o porquê e a página (prompt `analysis@3`), sempre com `[p. N]`. A web e o app escondem o
gabarito até a pessoa tocar em "Mostrar gabarito". Materiais gerados antes (`analysis@2`) não têm gabarito. Aceita
`instruction` opcional como assunto (ex.: "só o capítulo 3").

**Fluxo:** a API valida (dono, documento pronto, IA configurada, cota) e põe na fila. O worker de IA lê o
documento inteiro: se cabe numa chamada, analisa direto; se não, resume por partes (cada resumo parcial fica salvo
e é reaproveitado) e analisa os resumos, sem truncar o documento. O progresso chega pelo evento `analysisProgress`.
O resultado fica em cache no Redis por hash do arquivo + modo + instrução + versão do prompt + modelo: repetir a
mesma análise não gasta tokens (`fromCache = true`).

## 7. Destaques e anotações

| Rota | Para quê |
| --- | --- |
| `GET /documents/{id}/highlights` | Destaques e anotações do documento, por página. |
| `POST /documents/{id}/highlights` | Cria. Destaque de trecho: `page`, `rects` (retângulos normalizados 0–1 da seleção na página), `quote` (texto selecionado), `color` (`yellow`, `green`, `blue`, `pink`) e `note` opcional. Anotação da página inteira: sem `rects`, com `note` obrigatória. |
| `PUT /documents/{id}/highlights/{highlightId}` | Troca cor e anotação. |
| `DELETE /documents/{id}/highlights/{highlightId}` | Apaga. |

**Fluxo:** no leitor, selecionar texto mostra a barra "Destacar / Anotar". A interface converte a seleção em
retângulos relativos à página (por isso o destaque continua no lugar em qualquer zoom) e envia. Clicar num destaque
da lista abre a página. Link direto: `/documentos/{id}?painel=notas`.

## 8. Estudo: flashcards e questionários

| Rota | Para quê |
| --- | --- |
| `POST /documents/{id}/study/generations` | Pede à IA flashcards ou questionário: `kind` (`Flashcards` ou `Quiz`), `count` (3 a 40) e `topic` opcional. 202 com a geração em `Queued`. Mesmas validações das análises (dono, documento pronto, IA configurada, cota). |
| `GET /documents/{id}/study/generations` | Gerações do documento e situação (`Queued`, `Running`, `Done`, `Failed`). |
| `GET /documents/{id}/flashcards` | Flashcards do documento com a próxima revisão. |
| `POST /documents/{id}/flashcards` | Cria um flashcard manual (frente, verso, página opcional). |
| `PUT/DELETE /documents/{id}/flashcards/{cardId}` | Edita ou apaga. |
| `GET /flashcards/due?documentId=&limit=` | Flashcards para revisar agora (todos os documentos ou um), os mais atrasados primeiro, com o total e a próxima revisão. |
| `POST /flashcards/{cardId}/review` | Registra a resposta: `Again`, `Hard`, `Good` ou `Easy`. Devolve a próxima data. Cada revisão fica registrada (`FlashcardReviews`). |
| `GET /flashcards/{cardId}/reviews` | Todas as revisões do flashcard (nota, data e intervalo agendado), da mais recente para a mais antiga. |
| `GET /flashcards/stats?days=&documentId=` | Desempenho nos últimos `days` dias (1 a 365, padrão 30): revisões, quantas lembrou (tudo menos `Again`) e a porcentagem, cartões diferentes, dias seguidos, contagem por nota e por dia (horário de Brasília). |
| `GET /documents/{id}/quizzes` | Questionários do documento com a melhor nota. |
| `GET /quizzes/{quizId}` | Perguntas e alternativas, **sem** o gabarito. |
| `POST /quizzes/{quizId}/attempts` | Envia as respostas (`answers`: índice da alternativa por pergunta, `null` = em branco). A correção é feita no servidor e devolve, por pergunta, se acertou, a alternativa certa, a explicação e a página. |
| `GET /quizzes/{quizId}/attempts` | Tentativas anteriores e notas. |
| `DELETE /quizzes/{quizId}` | Apaga o questionário e as tentativas. |

**Fluxo de geração:** a API grava a geração e põe a mensagem na fila (outbox). O worker de IA monta o conteúdo do
documento (inteiro ou resumos por partes, como nas análises), pede um JSON validado, descarta itens incompletos
(sem frente/verso, sem explicação ou com a alternativa certa fora da lista), ignora páginas que não existem no
documento e salva.
O progresso chega pelo evento SignalR `studyProgress`.

**Repetição espaçada (SM-2):** `Again` volta em 10 minutos e conta um lapso; nas demais, 1ª revisão em 1 dia
(4 se `Easy`), 2ª em 6 dias (3 se `Hard`) e depois intervalo × facilidade (facilidade mínima 1,3; `Hard` reduz,
`Easy` aumenta). Detalhes em [ADR-0013](../adr/0006-estudo-e-repeticao-espacada.md).

## 9. Comparação de documentos

| Rota | Para quê |
| --- | --- |
| `POST /comparisons` | Compara 2 a 5 documentos do usuário, com `focus` opcional. 202 com a comparação em `Queued` (ou `Done` vinda do cache). |
| `GET /comparisons` | Comparações feitas. |
| `GET /comparisons/{id}` | Resultado em Markdown: pontos em comum, diferenças, contradições e conclusão, com referências no formato `[D2 p. 5]` (documento 2, página 5). |
| `GET /comparisons/{id}/export?format=Md\|Pdf` | Baixa em Markdown ou PDF, com a legenda D1, D2... |
| `DELETE /comparisons/{id}` | Apaga. |

**Fluxo:** igual ao das análises. O worker monta o conteúdo de cada documento dividindo o espaço entre eles (resumos
por partes quando não cabem), pede a comparação e guarda em cache no Redis (hash dos arquivos + foco + versão do
prompt + modelo). Progresso pelo evento `studyProgress`. Na interface, clicar em `[D2 p. 5]` abre aquele documento
naquela página.

## 10. Painel e histórico

| Rota | Para quê |
| --- | --- |
| `GET /dashboard` | Números reais da conta: documentos por situação, favoritos, armazenamento e páginas, progresso de leitura, flashcards para revisar e revisados em 7 dias, questionários respondidos em 30 dias e nota média, destaques, uso de IA no mês e a atividade mais recente ("continuar de onde parei"). |
| `GET /history?limit=&before=` | Histórico, mais recente primeiro: leitura, análises, conversas, flashcards revisados, questionários, comparações e destaques. Para a próxima página, envie `before = nextBefore`. |

O histórico é montado a partir das tabelas que já existem (não há tabela de eventos paralela). Revisões de flashcards
vêm do registro de cada revisão e aparecem agrupadas por dia e documento, com quantas a pessoa lembrou
("3 flashcards revisados, lembrou de 2"). Destaques também aparecem agrupados por dia e documento. Revisões feitas
antes desse registro existir (fase 7) não entram no histórico nem na estatística: só a data da última revisão de cada
cartão tinha sido guardada, sem a nota.

## 11. Sistema

| Rota | Para quê |
| --- | --- |
| `GET /system/info` | Versão e ambiente. |
| `GET /health/live`, `GET /health/ready` | Saúde (fora de `/api/v1`). `ready` verifica SQL Server, Redis, RabbitMQ, storage, antivírus, Qdrant e embeddings. |

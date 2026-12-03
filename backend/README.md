# Backend

API (ASP.NET Core) e workers em .NET 8. Arquitetura descrita em [ADR-0001](../docs/adr/0001-arquitetura-geral.md).

## Requisitos

- .NET SDK 8.0
- Docker (para os testes de integração com banco real e para subir o ambiente completo)

## Executar a API localmente

```bash
cd backend
dotnet run --project src/API
```

Em desenvolvimento o Swagger fica em `http://localhost:<porta>/swagger`.

## Endpoints de infraestrutura

| Rota | Uso |
| --- | --- |
| `GET /health/live` | O processo está de pé. Não verifica dependências. |
| `GET /health/ready` | Verifica SQL Server, Redis, RabbitMQ e storage que estiverem configurados. |
| `GET /api/v1/system/info` | Versão do backend e ambiente. |

## Autenticação (app web)

Login por cookie `ad_session` (HttpOnly, SameSite=Lax, Secure fora do desenvolvimento): o JavaScript nunca lê a credencial.
Cada login cria uma sessão no banco; logout encerra a sessão no servidor e o cookie antigo deixa de valer.

Fluxo do frontend:

1. `GET /api/v1/auth/csrf` ao abrir o app → guarda `token`.
2. Envia o token no cabeçalho `X-XSRF-TOKEN` em todo POST, PUT, PATCH e DELETE (sem ele: 400).
3. `POST /api/v1/auth/register` → `POST /api/v1/auth/login` → busca um novo token em `/auth/csrf`.
4. `GET /api/v1/auth/me` diz quem está logado (401 se ninguém).
5. `POST /api/v1/auth/logout`.

Conta nova precisa confirmar o e-mail antes de entrar (403 até confirmar). Rotas de recuperação:

| Rota | O que faz |
| --- | --- |
| `POST /auth/confirm-email` | `{ userId, token }` do link `/confirmar-email` |
| `POST /auth/resend-confirmation` | `{ email }` — sempre 202 |
| `POST /auth/forgot-password` | `{ email }` — sempre 202, não revela se a conta existe |
| `POST /auth/reset-password` | `{ userId, token, newPassword }` — encerra todas as sessões abertas |

O link de confirmação vale 24 horas; o de nova senha, 2 horas e uma única vez. As chaves que assinam cookies e
links ficam no banco (tabela `DataProtectionKeys`), então continuam valendo depois de reiniciar a API.

Regras: senha com pelo menos 10 caracteres; 5 senhas erradas bloqueiam a conta por 15 minutos (423);
e-mail desconhecido e senha errada recebem a mesma resposta. Cadastro, login, falhas e logout ficam na tabela de auditoria.

## Proteções HTTP

- Rate limiting: 300 requisições/minuto por usuário (ou IP) e 10/minuto por IP nas rotas de senha. Estouro → 429 com `Retry-After`.
  O limite é por instância da API; com várias instâncias, o total multiplica (limite distribuído via Redis fica para a fase 5).
- CORS só para as origens configuradas, com cookie.
- Cabeçalhos: `nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, CSP `default-src 'none'` e HSTS fora do desenvolvimento.

## Autorização

- **Fechado por padrão**: toda rota exige login, a não ser que tenha `[AllowAnonymous]`. Esquecer o atributo fecha a rota.
- Papéis: `Usuario` (todo cadastro) e `Administrador`. Policy `Admin` exige o papel de administrador.
- Policy `ResourceOwner`: só o dono acessa um recurso (`IOwnedResource`). **Administrador não tem exceção**;
  documentos são dados pessoais. Quem não é dono recebe 404, para não confirmar que o recurso existe.
- Na camada Application, use `ICurrentUser` para saber quem está na requisição.

Erros sempre voltam como Problem Details (`application/problem+json`) com `traceId`, que aparece também nos logs.

## Documentos, biblioteca e leitor

Todas as rotas exigem login. Documento, pasta ou marcador de outra pessoa responde **404**, igual a um id que não existe.
Rotas que alteram dados exigem o cabeçalho `X-XSRF-TOKEN`.

### Fluxo de envio e processamento

1. `POST /api/v1/documents` (multipart, campo `file`, `folderId` opcional). A API copia o arquivo para um temporário privado,
   confere o tamanho (`Documents__MaxFileSizeBytes`, padrão 100 MB → **413**/**422**), passa no **ClamAV** (vírus → **422**;
   antivírus fora do ar → **503**, falha fechada), confere a assinatura `%PDF` (**422**), calcula o SHA-256 e procura duplicado
   do mesmo usuário (**409** com `code: "duplicate"` e `existingDocumentId`; `?allowDuplicate=true` envia mesmo assim).
2. O arquivo vai para o storage em `users/{usuario}/documents/{documento}.pdf`. O registro e a mensagem `ProcessDocument`
   são gravados **na mesma transação** (outbox do MassTransit no SQL Server); a resposta é **201** com status `Queued`.
3. O **worker** consome a fila `process-document`: baixa o PDF, conta as páginas (limite `Documents__MaxPages`) e extrai o texto
   página a página com PdfPig, salvando cada página. Se cair no meio, a nova tentativa pula as páginas prontas.
   Página sem texto vira `NoText` com a explicação de que o OCR chega na fase 3.
4. A cada página o worker publica `DocumentProgressChanged`; a API repassa pelo **SignalR** (`/api/hubs/documents`,
   evento `documentProgress`) só para o dono. O backplane Redis faz funcionar com várias instâncias da API.
5. Falhas: arquivo ruim (corrompido, com senha, páginas demais, tempo esgotado) falha na hora, com motivo em português.
   Falha de infraestrutura repete 3 vezes (5 s, 30 s, 2 min) e depois vai para a fila `process-document_error`;
   o documento fica `Failed` e pode ser reenviado para a fila com `POST /documents/{id}/reprocess`.

### Rotas

| Método e rota | O que faz | Respostas principais |
| --- | --- | --- |
| `POST /api/v1/documents` | Envia um PDF (ver fluxo acima) | 201, 400, 409, 413, 422, 503 |
| `GET /api/v1/documents` | Lista com `Search` (título, nome e texto), `FolderId`, `Unfiled`, `Tag`, `Favorite`, `Status`, `Sort` (`Recent`, `Title`, `Created`, `Size`, `LastOpened`), `Page`, `PageSize` (até 100) | 200, 400 |
| `GET /api/v1/documents/recent?take=5` | Abertos recentemente ("Continuar lendo") | 200 |
| `GET /api/v1/documents/{id}` | Detalhes, situação e progresso | 200, 404 |
| `PUT /api/v1/documents/{id}/title` | Renomeia (`{ title }`) | 200, 400, 404 |
| `PUT /api/v1/documents/{id}/folder` | Move (`{ folderId }`, nulo = sem pasta) | 200, 404 |
| `PUT /api/v1/documents/{id}/favorite` | Favorita (`{ isFavorite }`) | 200, 404 |
| `PUT /api/v1/documents/{id}/tags` | Substitui as etiquetas (`{ tags: [] }`, até 20; cria as novas) | 200, 400, 404 |
| `DELETE /api/v1/documents/{id}` | Exclui registro, texto, marcadores e progresso; o arquivo é apagado pelo worker (fila `delete-stored-file`, com novas tentativas) | 204, 404 |
| `POST /api/v1/documents/{id}/reprocess` | Recoloca na fila um documento com falha | 202, 404, 409 |
| `GET /api/v1/documents/{id}/pages?from=1&to=50` | Texto extraído (até 50 páginas por chamada) | 200, 404 |
| `GET /api/v1/documents/{id}/file` | PDF original, com suporte a `Range` | 200, 206, 404, 416 |
| `GET/PUT /api/v1/documents/{id}/progress` | Página atual e frase do "Ouvir"; o PUT marca o documento como aberto | 200, 400, 404 |
| `GET/POST /api/v1/documents/{id}/bookmarks` | Lista e cria marcadores (`{ page, label }`) | 200, 201, 400, 404 |
| `DELETE /api/v1/documents/{id}/bookmarks/{bookmarkId}` | Remove marcador | 204, 404 |
| `GET/POST /api/v1/folders`, `PUT/DELETE /api/v1/folders/{id}` | Pastas (um nível de subpasta). Apagar pasta não apaga documentos | 200, 201, 204, 404, 409 |
| `GET /api/v1/tags` | Etiquetas com contagem | 200 |
| `GET /api/v1/audio/status` | Serviço de voz no ar e vozes disponíveis | 200 |
| `GET/POST /api/v1/documents/{id}/audios` | Áudios baixáveis do documento; pede um novo (inteiro, capítulo ou páginas) | 200, 202, 400, 404, 409, 503 |
| `GET /api/v1/documents/{id}/audios/{audioId}` e `.../file` | Situação do áudio e o MP3 (com `Range`) | 200, 206, 404, 409, 416 |
| `POST .../audios/{audioId}/retry`, `DELETE .../audios/{audioId}` | Tenta de novo um áudio com falha; apaga | 202, 204, 404, 409 |

Fluxo e regras do áudio baixável: [`docs/api/rotas.md`](../docs/api/rotas.md#41-áudio-baixável-do-ouvir-melhoria-da-fase-8) e [ADR-0013](../docs/adr/0013-audio-baixavel.md).

## Configuração

A API **não inicia** se faltar alguma configuração obrigatória; a mensagem de erro diz qual.
Nenhum segredo fica no repositório: no desenvolvimento use `dotnet user-secrets` ou o `.env` do Docker Compose;
em produção, variáveis de ambiente ou o cofre de segredos da cloud.

| Chave (variável de ambiente) | Obrigatória | Descrição |
| --- | --- | --- |
| `ConnectionStrings__SqlServer` | sim | Conexão do SQL Server |
| `ConnectionStrings__Redis` | sim | Conexão do Redis (`host:porta`) |
| `ConnectionStrings__RabbitMq` | sim | URI `amqp://usuario:senha@host:5672/` |
| `Storage__ServiceUrl` | sim | URL do serviço S3 compatível |
| `Storage__Bucket` | sim | Bucket dos documentos (padrão `documentos`) |
| `Storage__AccessKey` / `Storage__SecretKey` | sim | Credenciais S3 |
| `Storage__HealthUrl` | não | URL de saúde do storage (SeaweedFS: `/healthz`) |
| `Email__Host`, `Email__Port`, `Email__UseTls` | sim (host) | Servidor SMTP. Em produção use TLS. |
| `Email__UserName` / `Email__Password` | não | Credenciais SMTP |
| `Email__FromAddress` | sim | Remetente dos e-mails |
| `App__FrontendBaseUrl` | sim | Endereço do app web, usado nos links de e-mail |
| `Security__AllowedOrigins__0` (`__1`...) | sim | Origens do frontend liberadas no CORS |
| `Security__RequestsPerMinute` | não | Limite geral por usuário/IP (padrão 300) |
| `Security__AuthAttemptsPerMinute` | não | Limite por IP em login, cadastro e senha (padrão 10) |
| `Database__ApplyMigrationsOnStartup` | não | `true` aplica migrations ao iniciar (só desenvolvimento) |
| `MalwareScan__Host` / `MalwareScan__Port` | sim (API) | Endereço do clamd (padrão porta 3310) |
| `Documents__MaxFileSizeBytes` | não | Tamanho máximo de upload (padrão 104857600 = 100 MB) |
| `Documents__MaxPages` | não | Máximo de páginas por PDF (padrão 3000) |
| `Worker__ConcurrentDocuments` | não | Documentos processados ao mesmo tempo por worker (padrão 2) |
| `Worker__DocumentTimeout` | não | Tempo máximo por documento (padrão `00:10:00`) |
| `Tts__Provider` | não | Voz do áudio baixável: `Local` (Piper no container `tts`, padrão) ou `Http` (serviço de voz externo) |
| `Tts__LocalUrl` | não | Endereço do container `tts` (padrão `http://tts:8080`) |
| `Tts__HttpUrl` / `Tts__HttpApiKey` | se `Http` | Endereço e chave (Bearer) do serviço de voz externo |
| `Audio__MaxCharactersPerAudio` | não | Texto máximo por áudio (padrão 1.000.000 ≈ 17 h) |
| `Audio__MaxActivePerUser` | não | Áudios na fila ou sendo gerados por pessoa (padrão 3) |
| `Worker__ConcurrentAudioJobs` / `Worker__AudioJobTimeout` | não | Áudios ao mesmo tempo por worker (padrão 1) e tempo máximo (padrão `06:00:00`) |

Exemplo com user-secrets:

```bash
cd backend/src/API
dotnet user-secrets set "ConnectionStrings:SqlServer" "Server=localhost,1433;Database=AnaliseDocumentos;User Id=sa;Password=<sua senha>;TrustServerCertificate=true"
```

## Banco de dados

Migrations ficam em `src/Infrastructure/Persistence/Migrations`.

```bash
cd backend
dotnet tool restore
dotnet ef migrations add <Nome> -p src/Infrastructure -s src/API -o Persistence/Migrations
```

Sessões usam `rowversion`. `Documents` não usa de propósito: usuário (título, pasta, favorito) e worker (situação, progresso) alteram colunas diferentes e o EF grava só as colunas alteradas.

O EF Core está na versão 9 (compatível com .NET 8), exigida pelo MassTransit.

## Testes

```bash
cd backend
dotnet test
```

Os testes de integração sobem SQL Server, Redis, RabbitMQ, SeaweedFS, ClamAV e o serviço de voz (`docker/tts`, construído
na hora; `TTS_TEST_IMAGE=<imagem>` usa uma já pronta) reais com Testcontainers, e rodam o
worker de verdade no mesmo processo; então o Docker precisa estar rodando. Incluem acesso de outro usuário (IDOR),
o arquivo de teste de vírus EICAR, arquivo acima do limite, PDF corrompido, retomada e o canal em tempo real.

Para atualizar o contrato da API e os tipos do frontend:

```bash
OPENAPI_EXPORT=$PWD/../docs/api/openapi-v1.json dotnet test tests/IntegrationTests --filter Swagger_document
cd ../frontend && npm run api:types
``` A primeira execução baixa as imagens e demora mais.

## Problemas comuns

- **Testes de integração falham com erro de Docker**: confirme que `docker ps` funciona para o seu usuário.
- **Build falha com aviso de análise de código**: o projeto trata avisos como erro de propósito. Corrija o aviso em vez de desligá-lo.

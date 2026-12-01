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

Entidades editáveis usam `rowversion` para detectar edições simultâneas (erro 409 para o cliente).

## Testes

```bash
cd backend
dotnet test
```

Os testes de integração sobem SQL Server, Redis, RabbitMQ e SeaweedFS reais com Testcontainers,
então o Docker precisa estar rodando. A primeira execução baixa as imagens e demora mais.

## Problemas comuns

- **Testes de integração falham com erro de Docker**: confirme que `docker ps` funciona para o seu usuário.
- **Build falha com aviso de análise de código**: o projeto trata avisos como erro de propósito. Corrija o aviso em vez de desligá-lo.

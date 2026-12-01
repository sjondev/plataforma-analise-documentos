# ADR-0001 — Arquitetura geral

- Status: aceito
- Data: 2026-12-01

## Contexto

A plataforma recebe PDFs em português, processa cada página (texto, OCR, tabelas, gráficos),
indexa o conteúdo para busca semântica e oferece resumos, modos de análise e chat com referências.
O processamento é pesado (documentos com milhares de páginas) e não pode bloquear a API.
A primeira interface é web (PWA usada principalmente no Safari do iPhone); depois vem um app Flutter
que consome as mesmas APIs.

## Decisão

Monorepo com quatro partes independentes:

| Pasta | Conteúdo |
| --- | --- |
| `backend/` | Solução .NET 8: `Domain`, `Application`, `Infrastructure`, `API`, `Workers` e testes |
| `frontend/` | React + TypeScript + Vite, publicado como PWA |
| `mobile/` | App Flutter (fase 6) |
| `docker/`, `cloud/`, `scripts/`, `security/`, `docs/` | Infraestrutura, automação, políticas e documentação |

### Camadas do backend

- **Domain**: entidades, value objects e regras que não dependem de nada externo.
- **Application**: casos de uso (comandos e consultas), validação (FluentValidation) e interfaces
  para o que é externo (armazenamento, fila, IA, relógio). Não conhece EF Core, HTTP nem RabbitMQ.
- **Infrastructure**: implementações das interfaces: EF Core/SQL Server, Redis, RabbitMQ, S3/MinIO,
  provedores de IA, OCR.
- **API**: ASP.NET Core Web API. Autenticação, autorização, versionamento, Swagger, SignalR.
  Só traduz HTTP para casos de uso.
- **Workers**: processos separados que consomem a fila e executam o pipeline de documentos.
  Rodam em containers próprios, com limite de CPU/memória e sem acesso à internet quando lidam com o PDF.

Dependências apontam para dentro: `API`/`Workers` → `Infrastructure` → `Application` → `Domain`.

CQRS é usado de forma leve: comandos e consultas são classes separadas em `Application`;
consultas de leitura pesada (biblioteca, dashboard) podem ler direto com projeções `AsNoTracking`.
Não há barramento de mediação genérico; cada caso de uso é um serviço injetado. Isso evita uma
dependência e uma camada de indireção sem ganho real.

### Serviços de infraestrutura

| Serviço | Uso |
| --- | --- |
| SQL Server | Dados relacionais (usuários, documentos, páginas, resumos, conversas, auditoria) |
| Redis | Cache, estado temporário, backplane do SignalR, rate limiting distribuído |
| RabbitMQ | Fila de processamento, com retry e fila de mensagens mortas |
| SeaweedFS (dev) / S3 (produção) | PDFs originais e imagens de páginas (ver ADR-0002) |
| Qdrant | Índice vetorial (decisão detalhada em ADR próprio na fase 3) |

### Comunicação

- Frontend ↔ API: HTTPS/JSON versionado (`/api/v1/...`), erros em Problem Details (RFC 9457).
- API → Workers: mensagens na fila (padrão outbox para não perder mensagens).
- Workers → Frontend: eventos via SignalR (passando pela API e pelo backplane Redis).

## Consequências

- Cada parte roda e é testada isoladamente; o `docker compose` sobe o conjunto.
- A API continua disponível mesmo com muitos documentos em processamento.
- O app Flutter reaproveita 100% das regras, pois todas ficam no backend.
- Mais serviços para operar; aceitável porque cada um resolve um problema concreto listado acima.

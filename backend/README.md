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

Erros sempre voltam como Problem Details (`application/problem+json`) com `traceId`, que aparece também nos logs.

## Configuração

| Chave | Descrição |
| --- | --- |
| `ConnectionStrings__SqlServer` | Conexão do SQL Server |
| `ConnectionStrings__Redis` | Conexão do Redis |
| `ConnectionStrings__RabbitMq` | URI `amqp://` do RabbitMQ |
| `Storage__HealthUrl` | URL de saúde do storage (MinIO: `/minio/health/live`) |

## Testes

```bash
cd backend
dotnet test
```

## Problemas comuns

- **Build falha com aviso de análise de código**: o projeto trata avisos como erro de propósito. Corrija o aviso em vez de desligá-lo.

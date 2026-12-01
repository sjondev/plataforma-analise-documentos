# Plataforma de Análise de Documentos

Plataforma para ler, ouvir, interpretar e estudar documentos PDF em português com ajuda de IA.

| Pasta | O que tem |
| --- | --- |
| [`backend/`](backend/README.md) | API e workers em .NET 8 |
| `frontend/` | App web (React + TypeScript + Vite, PWA) |
| `mobile/` | App Flutter (fase 6) |
| `docker/` | Arquivos de apoio do Docker Compose |
| `cloud/` | Infraestrutura de deploy (fase 5) |
| `docs/adr/` | Decisões de arquitetura |
| `scripts/` | Automação de desenvolvimento |
| `security/` | Políticas e verificações de segurança |

Arquitetura: [ADR-0001](docs/adr/0001-arquitetura-geral.md).

## Subir o ambiente completo com Docker

Requisitos: Docker com Compose v2.

```bash
cp .env.example .env     # troque todas as senhas
docker compose up --build
```

| Serviço | Endereço |
| --- | --- |
| API | http://127.0.0.1:8080 (Swagger em `/swagger`, saúde em `/health/ready`) |
| E-mails enviados (Mailpit) | http://127.0.0.1:8025 |
| SQL Server, Redis, RabbitMQ, storage | só na rede interna `dados`, sem porta publicada |

Os serviços de dados e o worker ficam numa rede interna sem acesso à internet. A API aplica as migrations ao subir no ambiente de desenvolvimento.

Para apagar todos os dados locais: `docker compose down -v`.

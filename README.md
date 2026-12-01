# Plataforma de Análise de Documentos

Plataforma para ler, ouvir, interpretar e estudar documentos PDF em português com ajuda de IA.

| Pasta | O que tem |
| --- | --- |
| [`backend/`](backend/README.md) | API e workers em .NET 8 |
| [`frontend/`](frontend/README.md) | App web (React + TypeScript + Vite, PWA) |
| `mobile/` | App Flutter (fase 6) |
| `docker/` | Arquivos de apoio do Docker Compose |
| `cloud/` | Infraestrutura de deploy (fase 5) |
| `docs/adr/` | Decisões de arquitetura |
| `scripts/` | Automação de desenvolvimento |
| `security/` | Políticas e verificações de segurança |

Arquitetura: [ADR-0001](docs/adr/0001-arquitetura-geral.md). Contrato da API: [`docs/api/openapi-v1.json`](docs/api/openapi-v1.json).

## O que já funciona

- Conta: cadastro, confirmação de e-mail, login, sessões, recuperação de senha.
- Biblioteca: enviar PDFs (até 100 MB) com verificação antivírus, aviso de duplicado, pastas, etiquetas, favoritos, busca no título e no texto.
- Processamento em segundo plano com progresso em tempo real; páginas sem texto (escaneadas) ficam marcadas para o OCR da fase 3.
- Leitor: rolagem contínua, zoom, miniaturas, busca no texto, marcadores, continuar de onde parou.
- Ouvir: leitura em voz alta em português, frase a frase, com velocidade e voz ajustáveis.

## Subir o ambiente completo com Docker

Requisitos: Docker com Compose v2.

```bash
cp .env.example .env     # troque todas as senhas
docker compose up --build
```

| Serviço | Endereço |
| --- | --- |
| App web | http://127.0.0.1:3000 |
| API | http://127.0.0.1:8080 (Swagger em `/swagger`, saúde em `/health/ready`) |
| E-mails enviados (Mailpit) | http://127.0.0.1:8025 |
| SQL Server, Redis, RabbitMQ, storage, antivírus | só na rede interna `dados`, sem porta publicada |

Os serviços de dados e o worker ficam numa rede interna sem acesso à internet (o worker ainda roda com sistema de arquivos somente leitura). O ClamAV também acessa a internet, só para atualizar as assinaturas; na primeira subida ele leva 1 a 3 minutos para ficar pronto. A API aplica as migrations ao subir no ambiente de desenvolvimento.

Para apagar todos os dados locais: `docker compose down -v`.

## Qualidade

Cada push roda o CI (`.github/workflows/ci.yml`): build com avisos como erro, testes do backend com containers reais,
lint, tipos e testes do frontend, auditoria de dependências, build das imagens Docker e busca de segredos.

Documentação da API: `docs/api/openapi-v1.json` (também em `/swagger` no ambiente de desenvolvimento).

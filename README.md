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

Arquitetura: [ADR-0001](docs/adr/0001-arquitetura-geral.md), IA em [ADR-0004](docs/adr/0004-inteligencia-artificial.md), busca em [ADR-0005](docs/adr/0005-busca-semantica-qdrant.md), estudo em [ADR-0013](docs/adr/0006-estudo-e-repeticao-espacada.md), monitoramento em [ADR-0007](docs/adr/0007-observabilidade.md), LGPD em [ADR-0008](docs/adr/0008-privacidade-lgpd.md), publicação em [ADR-0009](docs/adr/0009-publicacao-e-nuvem.md), aplicativo em [ADR-0010](docs/adr/0010-aplicativo-flutter.md), documentos no aparelho em [ADR-0011](docs/adr/0011-documentos-no-aparelho.md), modo sigiloso em [ADR-0012](docs/adr/0012-modo-sigiloso.md). Rotas da API: [`docs/api/rotas.md`](docs/api/rotas.md). O que falta: [`docs/pendencias.md`](docs/pendencias.md).
Rotas da API explicadas por fluxo: [`docs/api/rotas.md`](docs/api/rotas.md). Contrato: [`docs/api/openapi-v1.json`](docs/api/openapi-v1.json).

## O que já funciona

- Conta: cadastro, confirmação de e-mail, login, sessões, recuperação de senha.
- Biblioteca: enviar PDFs (até 100 MB) com verificação antivírus, aviso de duplicado, pastas, etiquetas, favoritos, busca no título e no texto.
- Processamento em segundo plano com progresso em tempo real, estrutura da página e OCR (Tesseract, português) nas páginas escaneadas.
- Leitor: rolagem contínua, zoom, miniaturas, busca no texto, marcadores, continuar de onde parou.
- Ouvir: leitura em voz alta em português, frase a frase, com velocidade e voz ajustáveis (inclui o texto do OCR).
- Áudio baixável: o servidor gera um MP3 do documento inteiro, de um capítulo ou de páginas, para ouvir offline
  (voz gratuita Piper em português, no próprio servidor; troca de voz pelo `.env`, ver [ADR-0013](docs/adr/0013-audio-baixavel.md)).
- Assistente no leitor (precisa de chave de IA):
  - chat com referências clicáveis que abrem a página;
  - análises rápida, detalhada, executiva, técnica, crítica e personalizada;
  - interpretação de gráficos e tabelas;
  - relatório de cobertura de cada página;
  - modo estudo, flashcards com repetição espaçada e questionários corrigidos com explicação;
  - comparação de 2 a 5 documentos com referências `[D2 p. 5]`;
  - exportação de análises e comparações em PDF e Markdown.
- Destaques e anotações presos ao trecho do PDF, categorias com cor e busca dentro do conteúdo dos PDFs.
- Início com números reais, "continuar de onde parei" e histórico; telas Estudar e Comparar.
- Aplicativo Android e iPhone em Flutter (`mobile/`): biblioteca, envio, leitor com Ouvir, chat, análises,
  flashcards e questionários, com uso sem internet. Ainda não publicado em loja. Veja [`mobile/README.md`](mobile/README.md).

## Inteligência artificial

O provedor padrão é o **Claude** (Anthropic, modelo `claude-opus-5-5`); a OpenAI também é suportada. Sem chave, tudo
o que não depende de IA funciona (OCR, busca por palavras, leitor), e as telas explicam o que falta.

```bash
# no .env
ANTHROPIC_API_KEY=sk-ant-...     # chave da API (console.anthropic.com), cobrada à parte do plano do Claude
# ANTHROPIC_MODEL=claude-sonnet-5-5   # opcional: modelo mais barato
# AI_MONTHLY_BUDGET_USD=5 (cota por usuário); AI_PROVIDER=OpenAI com OPENAI_API_KEY / OPENAI_MODEL para usar a OpenAI
```

Cada usuário tem uma cota mensal (padrão US$ 5, `AI_MONTHLY_BUDGET_USD` no `.env`); o gasto aparece no chat.
A qualidade da IA real é medida pelo [conjunto de avaliação](eval/README.md).

A busca semântica usa um modelo de embeddings local (container `embeddings`), numa imagem própria em ONNX só com
CPU (`docker/embeddings`, ~1,5 GB, ~800 MB de RAM). A primeira subida constrói a imagem e baixa o modelo (precisa
de internet); depois roda sem internet. Ver [a avaliação](docs/avaliacoes/embeddings-imagem-menor.md).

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
| SQL Server, Redis, RabbitMQ, storage, antivírus, Qdrant, embeddings, voz (`tts`) | só na rede interna `dados`, sem porta publicada |

Os serviços de dados e o worker de PDF ficam numa rede interna sem acesso à internet (o worker ainda roda com sistema de arquivos somente leitura). O `worker-ai` é o único worker com internet e com as chaves de IA, e só lê as imagens das páginas, nunca o PDF. O ClamAV também acessa a internet, só para atualizar as assinaturas; na primeira subida ele leva 1 a 3 minutos para ficar pronto. A API aplica as migrations ao subir no ambiente de desenvolvimento.

Para apagar todos os dados locais: `docker compose down -v`.

### Monitoramento (opcional)

```bash
echo "OTLP_ENDPOINT=http://observabilidade:4317" >> .env
docker compose --profile observabilidade up -d
```

Abra o Grafana em http://127.0.0.1:3001 → Dashboards → Plataforma. Lá estão o painel (envios, processamento, fila,
erros e tempo da API, CPU, memória, IA) e os alertas (Alerting → Alert rules). Traces em Explore → Tempo, logs em
Explore → Loki. Detalhes e limitações no [ADR-0007](docs/adr/0007-observabilidade.md).

### Backup e restauração

```bash
scripts/backup.sh                              # banco, arquivos e vetores em ./backups/<data>
scripts/restaurar.sh backups/<data>            # substitui os dados atuais pelos do backup
```

Como agendar, o que entra e o teste de restauração feito: [`docs/operacao/backup.md`](docs/operacao/backup.md).

### Produção

Servidor com Docker (VPS) e HTTPS automático, deploy com backup, migrações e volta automática:
[`docs/operacao/deploy.md`](docs/operacao/deploy.md). Máquina pronta na Azure (padrão) ou na AWS, trocando com
`NUVEM=azure|aws`: [`cloud/README.md`](cloud/README.md). Decisão no [ADR-0009](docs/adr/0009-publicacao-e-nuvem.md).

### Quando algo dá errado

[`docs/operacao/problemas.md`](docs/operacao/problemas.md): sintomas comuns, como confirmar a causa e o que fazer.

## Qualidade

Cada push roda o CI (`.github/workflows/ci.yml`): build com avisos como erro, testes do backend com containers reais,
lint, tipos e testes do frontend, auditoria de dependências, build das imagens Docker, busca de segredos, e os testes
de ponta a ponta no Chrome, no Safari e no iPhone com o ambiente completo, seguidos de uma varredura do OWASP ZAP.

| Pasta | O que tem |
| --- | --- |
| [`e2e/`](e2e/README.md) | Testes de ponta a ponta (Playwright). |
| [`carga/`](carga/README.md) | Testes de carga (k6) e os últimos resultados. |
| [`security/`](security/README.md) | Controles de segurança e resultado da última varredura. |
| [`eval/`](eval/README.md) | Conjunto de avaliação da IA (precisa de chave). |

Documentação da API: `docs/api/openapi-v1.json` (também em `/swagger` no ambiente de desenvolvimento).

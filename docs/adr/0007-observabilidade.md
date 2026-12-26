# ADR-0007 — Observabilidade com OpenTelemetry

- Status: aceito
- Data: 2026-12-02

## Contexto

A plataforma tem uma API e dois workers (PDF e IA) ligados por fila. Quando algo fica lento ou falha, é preciso
saber onde: na API, na fila, no processamento do PDF ou no provedor de IA. Também é preciso acompanhar CPU, memória,
fila acumulada e o custo de IA, e ser avisado antes do usuário reclamar. A produção pode ser um servidor VPS, a Azure
(padrão) ou a AWS, então a solução não pode depender de um fornecedor.

## Decisão

- **OpenTelemetry** na API e nos workers, exportando por **OTLP** (gRPC) para o endereço em
  `Observability:OtlpEndpoint` (`OTLP_ENDPOINT` no `.env`). Vazio = desligado (nada é coletado).
  O mesmo protocolo funciona com Grafana, Azure Monitor e AWS CloudWatch através de um coletor OpenTelemetry.
- **Traces**: requisições HTTP da API, chamadas HTTP de saída (IA, embeddings), SQL Server, mensagens do MassTransit
  e o span "Processar documento" do worker. O trace segue da API até o worker pela fila (um envio aparece inteiro).
- **Métricas** (`Application/Common/Observability/Telemetry.cs`, só `System.Diagnostics`, sem dependência do
  OpenTelemetry nas regras de negócio):
  `documentos.enviados`, `documentos.processados` (pronto/falha), `documentos.processamento.duracao`,
  `paginas.processadas` (texto/ocr/sem_texto), `ia.chamadas` (ok/erro), `ia.tokens`, `ia.custo`, `ia.duracao`;
  mais CPU e memória do processo, runtime do .NET, HTTP e MassTransit.
- **Logs**: o Serilog continua no console (JSON em produção) e também vai por OTLP, com o id do trace.
- **Ambiente local e servidor pequeno**: perfil `observabilidade` do Compose com `grafana/otel-lgtm` (Grafana,
  Prometheus, Tempo e Loki num container), painel "Plataforma de Análise de Documentos" e 9 alertas provisionados
  (`docker/observabilidade`). O Prometheus também lê a fila do RabbitMQ (plugin `rabbitmq_prometheus`).

## Alertas

API com mais de 5% de erros 5xx, API lenta (p95 > 2 s), API sem reportar, fila de processamento acima de 50,
mensagens na fila de erro, mais de 5 documentos com falha em 15 min, memória acima de 1,5 GB, CPU acima de 90%,
custo de IA acima de US$ 20 por dia. Os limites ficam em `docker/observabilidade/alertas.yaml`.

## Consequências e limitações

- Os alertas aparecem no Grafana, mas **ninguém é notificado** até configurar um contact point (e-mail, Teams,
  Slack, WhatsApp via webhook). Isso depende de conta/serviço de envio e fica para o deploy.
- O `grafana/otel-lgtm` é para desenvolvimento e servidor pequeno: guarda os dados num volume só, sem alta
  disponibilidade. Na Azure ou na AWS, troque o `OTLP_ENDPOINT` para um coletor que envie ao serviço gerenciado.
- O Grafana local fica só em `127.0.0.1` e entra sem senha (padrão da imagem). Não publique essa porta.
- Não há métricas do SQL Server, do Redis e do Qdrant por dentro (só o lado do cliente, nos traces).

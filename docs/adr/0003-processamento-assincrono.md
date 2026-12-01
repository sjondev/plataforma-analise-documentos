# ADR-0003: Processamento assíncrono de documentos

- Situação: aceita
- Data: 2026-12-01

## Contexto

Extrair texto (e, nas próximas fases, OCR, gráficos e IA) de PDFs grandes leva de segundos a minutos. A requisição de
envio não pode esperar por isso, o processamento não pode se perder se um processo cair, e o usuário precisa ver o andamento.

## Decisão

- **RabbitMQ + MassTransit 8** (licença Apache 2.0; a versão 9 é comercial). Filas nomeadas em kebab-case.
- **Outbox transacional** do MassTransit no SQL Server na API: o documento e a mensagem `ProcessDocument` são gravados
  na mesma transação. Nunca existe documento sem mensagem, nem mensagem sem documento.
- **Worker separado** (processo e container próprios, sem internet, sem root, somente leitura, com limite de CPU e memória)
  consome a fila com concorrência configurável. O trabalho é **idempotente e retomável**: o estado fica por página no banco.
- **Erros**: problema do arquivo falha na hora (sem repetir); problema de infraestrutura repete com espera crescente e,
  esgotado, vai para a fila `_error` e o documento fica `Failed`, podendo ser reprocessado pelo usuário.
- **Progresso** publicado pelo worker como evento; a API repassa pelo **SignalR**, com **backplane Redis** para várias instâncias.
  O cliente recarrega o estado ao reconectar, então perder um evento não deixa a tela errada.
- **Exclusão de arquivo** também passa pela fila (com novas tentativas), para não deixar arquivo órfão se o storage falhar.
- MassTransit exige EF Core 9; ele roda em .NET 8, então a plataforma segue em .NET 8 com EF Core 9.

## Consequências

- Mais peças para operar (RabbitMQ), compensadas por robustez e escala horizontal do worker.
- O mesmo pipeline recebe as próximas etapas (OCR, análise com IA) como novas filas/consumidores.

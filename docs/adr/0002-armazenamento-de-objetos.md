# ADR-0002 — Armazenamento de objetos no desenvolvimento

- Status: aceito
- Data: 2026-12-01

## Contexto

Os PDFs originais e as imagens de páginas ficam num armazenamento compatível com S3, fora do SQL Server.
O plano inicial usava MinIO no desenvolvimento. A imagem oficial do MinIO deixou de ser publicada no
Docker Hub (a pull de `minio/minio` falha), e a alternativa no `quay.io` não está acessível no nosso
ambiente de build.

## Decisão

Usar **SeaweedFS** (`chrislusf/seaweedfs`, licença Apache 2.0) com a API S3 ligada (`server -s3`)
no Docker Compose e nos testes de integração. A aplicação fala apenas o protocolo S3, configurado por
`Storage:ServiceUrl`, `Storage:Bucket`, `Storage:AccessKey` e `Storage:SecretKey`.

## Consequências

- Em produção qualquer serviço S3 compatível serve (AWS S3, Cloudflare R2, Backblaze B2, Azure via gateway),
  sem mudar código.
- Health check usa `GET /healthz` do SeaweedFS no desenvolvimento.
- Se o MinIO voltar a ser publicado, trocar é só mudar a imagem no Compose.

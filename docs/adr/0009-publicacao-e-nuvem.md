# ADR-0009 — Publicação: servidor com Docker, Azure (padrão) ou AWS

- Status: aceito
- Data: 2026-12-02

## Contexto

Por enquanto a plataforma vai rodar localmente para testes e demonstrações. Depois, num servidor VPS com Docker, e
mais adiante na Azure ou na AWS. A troca entre os dois provedores precisa ser simples, e a Azure é o padrão.

## Decisão

- **Uma forma de rodar só**: a mesma stack do Docker Compose em todos os lugares. Produção é o compose principal mais
  `deploy/docker-compose.prod.yml` (imagens do ghcr.io, Caddy com HTTPS automático, SMTP real, sem portas internas).
- **Nuvem = uma máquina com Docker criada por Terraform**, com módulos equivalentes em `cloud/azure` e `cloud/aws`
  (mesmas variáveis, mesmas saídas). `NUVEM=azure|aws` em `cloud/nuvem.sh` escolhe o módulo. O deploy, o backup e
  a restauração não mudam de uma nuvem para a outra.
- **Deploy** com `scripts/deploy.sh`: backup antes, migrações num passo separado (`api --migrar`), troca de versão,
  teste por HTTPS e volta automática. As migrações seguem a regra "expandir agora, contrair depois", para a versão
  anterior do código continuar funcionando com o banco novo.
- **Pipeline**: tag `v*` gera as imagens; a publicação no servidor só roda com `DEPLOY_HABILITADO=true` e passa pela
  aprovação do ambiente `producao` do GitHub.
- **IP real atrás do proxy**: a API confia no `X-Forwarded-For` só de redes privadas do Docker (`Security:TrustedProxies`).

## Alternativas consideradas

- Serviços gerenciados desde o início (Azure SQL, Container Apps, Blob; RDS, ECS, S3): melhor para escalar, mas
  cada nuvem teria uma arquitetura diferente, custo fixo maior e a troca deixaria de ser simples. Fica como passo
  seguinte (ver `cloud/README.md`).
- Kubernetes: complexidade desproporcional para uma máquina só.

## Consequências

- Trocar de nuvem é recriar a máquina com `NUVEM=aws` e restaurar o último backup nela.
- Sem alta disponibilidade: uma máquina, alguns segundos fora do ar em cada troca de versão.
- O backup do banco e dos arquivos é responsabilidade nossa (scripts), não do provedor, até migrar para serviços gerenciados.

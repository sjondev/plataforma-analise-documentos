# Nuvem: Azure (padrão) ou AWS

A plataforma roda igual em qualquer servidor com Docker (ver `docs/operacao/deploy.md`). Esta pasta cria esse
servidor na Azure ou na AWS com Terraform. **A troca é uma variável só: `NUVEM=azure` (padrão) ou `NUVEM=aws`.**
O resto (deploy, backup, restauração, pipeline) é o mesmo nas duas.

```bash
cp cloud/comum/variaveis.tfvars.example cloud/comum/variaveis.tfvars   # preencha (vale para as duas nuvens)
az login                       # Azure
cloud/nuvem.sh plan            # mostra o que será criado, sem criar nada
cloud/nuvem.sh apply           # cria (GERA CUSTO)
cloud/nuvem.sh output          # IP, comando SSH e destino dos backups

NUVEM=aws cloud/nuvem.sh plan  # a mesma coisa na AWS (login antes: aws configure ou aws sso login)
```

## O que é criado

| | Azure (padrão) | AWS |
| --- | --- | --- |
| Região | `brazilsouth` | `sa-east-1` |
| Máquina (`tamanho`) | pequeno `Standard_D2s_v5`, medio `Standard_D4s_v5`, grande `Standard_D8s_v5` | `m6i.large`, `m6i.xlarge`, `m6i.2xlarge` |
| Sistema | Ubuntu 24.04, disco de 64 GB | Ubuntu 24.04, disco de 64 GB criptografado |
| Dados | Disco gerenciado separado (`disco_dados_gb`), montado em `/srv`; o Docker e os backups ficam nele | Volume EBS gp3 criptografado, igual |
| Rede | VNet, IP público fixo, NSG: 80/443 abertos, 22 só para `admin_cidr` | VPC, Elastic IP, Security Group igual |
| Backups externos | Conta de armazenamento (GRS, versionamento, exclusão reversível de 30 dias) | Bucket S3 (versionamento, criptografia, sem acesso público, versões antigas apagadas em 30 dias); a máquina grava sem chave (IAM) |

A máquina sobe com Docker, Compose, usuário `deploy`, atualizações automáticas de segurança e o repositório em
`/opt/plataforma` (cloud-init em `comum/cloud-init.yaml.tftpl`). O disco de dados tem `prevent_destroy`: o
`destroy` não apaga os dados por engano.

Depois do `apply`: aponte o domínio para o IP, entre com o comando SSH da saída e siga
`docs/operacao/deploy.md` a partir de "Preparar o servidor". Para os backups irem para fora da máquina, preencha no
`.env` o destino mostrado em `backup_destino` e agende `scripts/enviar-backup.sh` (ver o cabeçalho do script).

## Como foi validado

- `terraform fmt` e `terraform validate` nas duas pastas (azurerm 4.14 e aws 5.80): sem erros.
- O cloud-init gerado pelo `templatefile` é um YAML válido.
- `scripts/enviar-backup.sh` testado contra o emulador oficial do Azure Storage (Azurite) e contra um S3 local:
  os 609 arquivos do backup chegaram nos dois.
- **Não** foi rodado `plan` nem `apply` contra uma conta real (exige login e o `apply` gera custo).

## Próximo passo (quando o volume crescer)

Esta é a forma mais simples e barata, e a mesma nas duas nuvens. Quando uma máquina só não bastar:

- Banco gerenciado: Azure SQL Database ou Amazon RDS for SQL Server. Muda só a connection string
  (`ConnectionStrings__SqlServer`) e o backup passa a ser do provedor, com restauração para qualquer minuto.
- Arquivos: na AWS, o próprio S3 (a API já fala S3; muda `Storage__ServiceUrl` e as chaves). Na Azure, o Blob
  Storage não fala S3: precisa de um adaptador de armazenamento para Blob na API (anotado em `docs/pendencias.md`).
- API e workers em várias réplicas: Azure Container Apps ou Amazon ECS, com as mesmas imagens do ghcr.io.

# Publicar em produção (servidor com Docker)

Serve para um servidor VPS qualquer e para a máquina criada em `cloud/` (Azure, padrão, ou AWS). Nada aqui
foi publicado ainda: tudo foi testado localmente (ver "Como foi testado").

## Como fica no servidor

```
internet ──443/80──> Caddy (HTTPS automático) ──> web (nginx: React + /api) ──> API ──> SQL Server, Redis, RabbitMQ,
                                                                                         armazenamento, Qdrant, ClamAV
                                                                     workers (PDF e IA) ─┘
```

- Só o Caddy publica portas (80 e 443). API, banco e o resto ficam nas redes internas do Docker.
- As imagens vêm prontas do GitHub Container Registry (`ghcr.io/sjondev/plataforma-analise-documentos/{api,worker,web}`).
  O servidor não compila nada.
- `deploy/docker-compose.prod.yml` muda o que é diferente do desenvolvimento: imagens do registro, `Production`,
  e-mail por SMTP real, sem Mailpit, sem portas da API e do web, migrações fora da subida da API.

## Preparar o servidor (uma vez)

Requisitos: Ubuntu 22.04 ou 24.04, 4 vCPU e 16 GB de RAM (o mínimo testado é a máquina de desenvolvimento),
disco de 100 GB ou mais, Docker com Compose v2 e um domínio apontando para o IP do servidor.
Na Azure e na AWS, o `cloud/nuvem.sh apply` já entrega a máquina assim (ver `cloud/README.md`).

```bash
sudo mkdir -p /opt/plataforma && sudo chown $USER /opt/plataforma
git clone https://github.com/sjondev/plataforma-analise-documentos.git /opt/plataforma
cd /opt/plataforma
cp .env.example .env
cat deploy/.env.producao.example >> .env
nano .env                      # troque TODAS as senhas; preencha DOMINIO, ACME_EMAIL, SMTP_*, chaves de IA
chmod 600 .env
# Se o pacote de imagens no GitHub estiver privado, faça login com um token só de leitura (read:packages):
echo "$TOKEN" | docker login ghcr.io -u <usuario> --password-stdin
```

## Colocar uma versão no ar

```bash
cd /opt/plataforma && git fetch --tags && git checkout v0.5.0
scripts/deploy.sh v0.5.0
```

O script:

1. baixa as imagens da versão;
2. sobe os serviços de dados;
3. faz backup (se já havia uma versão no ar);
4. roda as migrações **uma vez**, num contêiner separado (`api --migrar`). Se falharem, para aqui e nada muda;
5. troca a versão e espera tudo ficar saudável;
6. testa a página e a API por HTTPS;
7. se o passo 5 ou 6 falhar, volta sozinho para a versão anterior.

Voltar manualmente para a versão anterior: `scripts/deploy.sh --voltar`. Histórico em `.deploy/historico.log`.

### Regra das migrações (para a volta automática ser segura)

A volta automática troca só o código: o banco continua com as migrações novas. Por isso **toda migração precisa
funcionar com o código da versão anterior**:

- pode: criar tabela, criar coluna que aceita nulo ou tem valor padrão, criar índice;
- não pode, na mesma versão: apagar ou renomear coluna ou tabela, ou tornar uma coluna obrigatória.
  Faça em duas versões: a primeira para de usar a coluna; a seguinte apaga.

Se uma migração quebrar essa regra, a volta precisa restaurar o banco: `scripts/restaurar.sh <backup feito no passo 3>`.

## Pipeline (GitHub Actions)

`.github/workflows/deploy.yml` ("Publicar"):

1. Ao criar uma tag `v*` (ou pelo botão "Run workflow"), constrói as três imagens e publica no ghcr.io com a tag.
2. O job "Produção" só roda quando a variável do repositório `DEPLOY_HABILITADO` for `true`. Ele usa o ambiente
   `producao` do GitHub e entra por SSH no servidor para rodar o `scripts/deploy.sh`.

Para ligar:

1. Settings → Environments → New environment `producao` → marque "Required reviewers" (aprovação manual antes de
   cada publicação).
2. No ambiente, crie os segredos: `DEPLOY_HOST` (IP ou domínio), `DEPLOY_USUARIO` (`deploy` na máquina do `cloud/`),
   `DEPLOY_CHAVE_SSH` (chave privada criada só para isso; a pública vai em `~/.ssh/authorized_keys` do servidor) e
   `DEPLOY_KNOWN_HOSTS` (saída de `ssh-keyscan <servidor>`).
3. Settings → Variables → `DEPLOY_HABILITADO` = `true`.

## Como foi testado (2026-12-02, localmente)

Com `DOMINIO=localhost` (o Caddy usa um certificado próprio local), imagens locais e quatro versões:

| Situação | Resultado |
| --- | --- |
| Primeira versão (v1) | No ar em 5 s, HTTPS respondendo. |
| Nova versão (v2) | Backup, migrações e troca: no ar em 44 s. |
| Versão em que a API nunca fica saudável (v3) | Falhou na espera, voltou sozinho para v2 em 23 s. Página e API respondendo. |
| Versão em que a migração falha (v4) | Parou antes de trocar; v2 continuou no ar. |
| `--voltar` | Voltou de v2 para v1. |

O teste encontrou e corrigiu dois problemas que só aparecem atrás do proxy:

- a API respondia 500 no `/api/v1/auth/csrf` porque o nginx repassava `X-Forwarded-Proto: http` mesmo com o acesso
  por HTTPS (o cookie seguro exige HTTPS). Agora o nginx repassa o protocolo que o Caddy recebeu;
- a API não lia o `X-Forwarded-For`: todos os acessos pareciam vir do IP do nginx, e o limite de 10 tentativas de
  login por minuto valia para o site inteiro, não por pessoa. Agora a API confia só nos proxies das redes internas
  do Docker (`Security:TrustedProxies`). Testado: 10 tentativas de um IP bloqueiam esse IP, e outro IP continua entrando.

## Limitações

- Não houve publicação real: o certificado do Let's Encrypt, o SMTP real e o registro ghcr.io não foram testados.
- Uma máquina só: sem alta disponibilidade. A troca de versão derruba a API por alguns segundos (os contêineres
  são recriados). Para trocar sem queda, é preciso mais de uma réplica atrás de um balanceador.
- O primeiro certificado só sai se o domínio já apontar para o servidor e as portas 80 e 443 estiverem abertas.

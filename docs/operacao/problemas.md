# Guia de problemas

Sintomas comuns, como confirmar a causa e o que fazer. Os casos vieram de problemas reais encontrados nos testes.
Comandos a partir da pasta do projeto. Em produção, o `.env` já aponta o `docker compose` para a configuração de
produção (`COMPOSE_FILE`).

## Primeiro passo, sempre

```bash
docker compose ps                         # todos "healthy"? algum reiniciando?
docker compose logs --tail=100 api        # erros da API (JSON em produção)
curl -s http://127.0.0.1:8080/health/ready | head -c 600   # desenvolvimento: estado de cada dependência
```

Com o monitoramento ligado, o Grafana mostra a fila, os erros e o tempo da API, e cada erro tem um código de
rastreio (`traceId`) que abre o caminho inteiro da requisição em Explore → Tempo.

## Subida

| Sintoma | Causa provável | O que fazer |
| --- | --- | --- |
| `dependency failed to start: ... is unhealthy` no `docker compose up` | Um serviço de dados não ficou pronto a tempo (máquina lenta ou sem memória). | `docker compose logs <serviço>`. O ClamAV leva de 1 a 3 minutos na primeira vez (baixa as assinaturas). Rode o `up` de novo. |
| API reinicia com `ConnectionStrings:... não configurada` ou `... precisa ter pelo menos uma origem` | Variável faltando no `.env`. A API recusa subir com configuração incompleta. | Compare o `.env` com o `.env.example` (e com `deploy/.env.producao.example` em produção). |
| `required variable VERSAO is missing` | Produção sem a versão no `.env`. | `scripts/deploy.sh <versão>` grava a versão; ou adicione `VERSAO=...`. |
| SQL Server não sobe | Senha fraca (precisa de maiúscula, minúscula, número e símbolo, 8+ caracteres) ou menos de 2 GB de RAM. | Troque `SQLSERVER_SA_PASSWORD` **antes** da primeira subida (depois disso a senha fica gravada no volume). |
| Tudo lento, testes falhando de forma aleatória | Disco cheio. | `df -h` e `docker system df`. `docker image prune` e `docker builder prune` liberam espaço. A imagem de embeddings ocupa ~21 GB. |

## Acesso e login

| Sintoma | Causa provável | O que fazer |
| --- | --- | --- |
| `502 Bad Gateway` logo depois de reiniciar a API | O nginx guardou o IP antigo da API. | Já corrigido (o nginx resolve o nome a cada 10 s). Se voltar, `docker compose restart web`. |
| `500` em `/api/v1/auth/csrf` em produção | A API achou que o acesso não era HTTPS (o cookie seguro exige HTTPS). | Confirme que o acesso passa pelo Caddy (`https://`) e que o `nginx.conf` repassa o `X-Forwarded-Proto`. |
| "Muitas tentativas" (429) para todo mundo ao mesmo tempo | A API não está vendo o IP real e conta todos como um só. | Confira `Security__TrustedProxies__*` no compose (redes internas do Docker). |
| Não chega e-mail de confirmação | Desenvolvimento: os e-mails ficam no Mailpit (http://127.0.0.1:8025). Produção: SMTP errado. | `docker compose logs api | grep -i smtp`. Teste usuário, senha, porta e TLS do provedor. |
| Login pede confirmação de e-mail | Conta sem e-mail confirmado (regra). | Use o botão de reenviar o link na tela de entrar. Contas não confirmadas são apagadas em 7 dias. |

## Documentos

| Sintoma | Causa provável | O que fazer |
| --- | --- | --- |
| Envio recusado: "verificação de segurança indisponível" | ClamAV fora do ar ou ainda carregando. | `docker compose ps clamav`. Espere ficar `healthy`. |
| Envio demora (10 s ou mais) | PDF grande: o antivírus abre cada página (1.500 páginas ≈ 14 s). | Normal até 3.000 páginas. Arquivos maiores que 100 MB são recusados. |
| Documento parado em "Na fila" ou "Processando" | Worker de PDF parado ou fila presa. | `docker compose ps worker` e `docker compose logs worker`. Mensagens que esgotaram as tentativas vão para a fila `process-document_error` do RabbitMQ. Depois de uma restauração de backup, esses documentos viram "Falha" e o menu do documento oferece "Tentar processar de novo". |
| Página "sem texto" num PDF escaneado | OCR indisponível (a imagem do worker sem Tesseract) ou digitalização ilegível. | O relatório de cobertura do documento mostra o motivo por página. |
| Chat mostra "Preparando a busca deste documento…" por muito tempo | O índice de busca ainda está sendo montado. É o passo mais lento: ~10 min para 1.500 páginas com embeddings na CPU. | Aguarde. Se aparecer "A última tentativa falhou", use "Preparar busca" (ou "Refazer índice de busca" no relatório de cobertura). Para acelerar: mais CPU no serviço `embeddings` ou embeddings por API. |
| Link com `?pagina=N` abre na página 1 | Corrigido na fase 5 (o leitor espera o zoom antes de pular). | Atualize o app (o service worker troca a versão na próxima abertura). |
| Áudio longo recomeça do zero depois de uns 30 min (só em instalação que já rodava o áudio baixável antes da correção de dez/2026) | A fila de áudio foi criada antes de ganhar o limite próprio (`x-consumer-timeout`). O RabbitMQ aceita a declaração nova sem erro, mas mantém o limite antigo de 30 min. | Uma vez só, com as filas vazias e nenhum áudio sendo gerado: `docker compose stop worker worker-ai`, apague as filas `generate-document-audio` e `generate-online-document-audio` no painel do RabbitMQ (Queues → Delete) e `docker compose start worker worker-ai`. Elas são recriadas com o limite certo. |

## Inteligência artificial

| Sintoma | Causa provável | O que fazer |
| --- | --- | --- |
| Aviso de que a IA não está configurada | Sem chave do provedor escolhido. | `ANTHROPIC_API_KEY` (padrão) ou `OPENAI_API_KEY` com `AI_PROVIDER=OpenAI` e `OPENAI_MODEL`. Reinicie API e `worker-ai`. |
| "Você atingiu o limite mensal de uso de IA" | Cota por pessoa (`AI_MONTHLY_BUDGET_USD`). | Aumente a cota ou espere o dia 1º. O painel de custo de IA no Grafana mostra o gasto. |
| Gráficos e tabelas sem análise | IA desligada ou cota esgotada no envio. | No relatório de cobertura do documento, "Analisar gráficos e tabelas de novo" refaz só as páginas que ficaram sem análise. |

## Memória e desempenho

| Sintoma | Causa provável | O que fazer |
| --- | --- | --- |
| API com mais de 1 GB de memória | Sem limite de memória, o coletor de lixo do .NET quase não coleta. | Mantenha o `deploy.resources.limits.memory` da API no compose (1 GB). |
| Alerta "Fila de processamento acumulando" | Muitos envios ao mesmo tempo ou worker lento. | Normal em pico; se durar, aumente CPU do worker ou rode mais de um worker. |
| Alerta "API parou de reportar" | API fora do ar ou sem conexão com o coletor. | `docker compose ps api` e os logs. |

## Backup, restauração e deploy

| Sintoma | Causa provável | O que fazer |
| --- | --- | --- |
| `backup.sh` falha em "Vetores" com erro de escrita | Permissão da pasta de backup. | O script roda os contêineres com o seu usuário; confira o dono de `BACKUP_DIR`. |
| `restaurar.sh` recusa: SHA-256 não confere | Backup corrompido ou incompleto. | Use outro backup. Não restaure um backup que não confere. |
| Deploy volta sozinho para a versão anterior | A nova versão não ficou saudável ou o teste por HTTPS falhou. | `.deploy/historico.log` e `docker compose logs api`. Corrija e publique outra versão. |
| Deploy para em "As migrações falharam" | Erro na migração. Nada mudou no ar. | Veja a saída no `.deploy/historico.log`. |

# Backup e restauração

Para a instalação com Docker Compose (servidor VPS ou máquina local). Na nuvem (Azure ou AWS), o banco e os
arquivos usam o backup gerenciado do provedor; ver `cloud/README.md`.

## O que é guardado

| Parte | Como | Por quê |
| --- | --- | --- |
| Banco SQL Server | `BACKUP DATABASE ... WITH COMPRESSION, CHECKSUM, COPY_ONLY` (consistente com a aplicação no ar) | Contas, documentos, texto das páginas, estudo, conversas, chaves de proteção dos cookies. |
| Arquivos (bucket S3) | `aws s3 sync` do bucket inteiro | PDFs originais e imagens das páginas. |
| Vetores (Qdrant) | Snapshot de cada coleção | Evita recalcular os embeddings (1.500 páginas levam cerca de 10 minutos). |
| `MANIFESTO.txt` e `SHA256SUMS` | Gerados no fim | Data, última migração do banco, versão do código e conferência de integridade. |

Não entram: Redis (cache, refeito sozinho), RabbitMQ (mensagens em trânsito) e o `.env`. **Guarde o `.env` à parte,
num cofre de senhas**: sem ele não dá para subir o ambiente restaurado.

## Fazer backup

```bash
scripts/backup.sh                       # grava em ./backups/AAAA-MM-DD_HHMMSS e apaga os com mais de 14 dias
BACKUP_DIR=/srv/backups BACKUP_KEEP_DAYS=30 scripts/backup.sh
```

Agendamento diário no servidor (cron do usuário que roda o Docker):

```cron
0 3 * * * cd /opt/plataforma && scripts/backup.sh >> /var/log/plataforma-backup.log 2>&1
```

Copie a pasta de backups para fora do servidor (outro provedor ou um bucket com versionamento). Um backup que fica só
no mesmo disco não protege contra perda do servidor.

## Restaurar

```bash
scripts/restaurar.sh backups/2026-12-02_144322
```

O script confere os SHA-256, pede para digitar `RESTAURAR`, para a API, os workers e o web, restaura banco, arquivos e
vetores e sobe tudo de novo. O que estava sendo processado na hora do backup volta como falha, com o motivo na tela:
a pessoa usa "Tentar de novo" (processamento) ou "Refazer índice" (busca do chat). A API aplica as migrações novas ao
subir, então dá para restaurar um backup de uma versão anterior do código.

## Teste de restauração (2026-12-02, ambiente local)

1. Backup com a aplicação no ar: 7 s, 166 MB (587 documentos, 605 arquivos, 21.705 vetores).
2. Simulação de perda total: os volumes do banco, do armazenamento e do Qdrant foram apagados. A aplicação subiu
   vazia (0 documentos, 0 arquivos, coleção de vetores inexistente).
3. Restauração: 30 s.
4. Conferência:
   - documentos, destaques, trechos e contas: os mesmos números de antes (587, 305, 31.373 e 591);
   - arquivos: 605 objetos e 17.224.950 bytes, iguais;
   - vetores: o snapshot restaurado num Qdrant separado tem 21.705 pontos, o mesmo número do momento do backup
     (contagem exata);
   - login de uma conta antiga, abertura do PDF original, texto das páginas e destaques funcionando.

Repita o teste a cada mudança grande e, em produção, pelo menos uma vez por trimestre num servidor separado.

## Limitações

- O backup não é criptografado. Ele tem dados pessoais (LGPD): guarde em local com acesso restrito e criptografe a
  cópia externa (por exemplo, `rclone` com `crypt` ou um bucket com criptografia e versionamento).
- Uma conta excluída continua nos backups até eles expirarem (14 dias por padrão). A política de privacidade precisa
  citar esse prazo.
- Restaurar é tudo ou nada: não existe restauração de um documento ou de uma conta só.
- Entre dois backups, o que for feito se perde numa restauração (até 24 horas com o backup diário). Para perder menos,
  use backup de log do SQL Server ou o banco gerenciado na nuvem, que restaura para qualquer minuto.

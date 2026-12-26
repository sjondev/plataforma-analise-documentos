# ADR-0008 — Privacidade e LGPD

- Status: aceito
- Data: 2026-12-02

## Contexto

A plataforma guarda documentos enviados pelas pessoas (que podem ter dados pessoais de terceiros), o texto extraído,
vetores de busca, conversas com a IA e registros de uso. A LGPD dá ao titular o direito de acesso, portabilidade e
eliminação, e pede que dados não fiquem guardados além do necessário.

## Decisão

- **Exportar meus dados** (`GET /api/v1/account/export`): um ZIP montado num arquivo temporário (apagado ao fechar),
  com JSON legível de tudo o que pertence à conta e os PDFs originais. Inclui um `LEIA-ME.txt` explicando cada arquivo.
  A exportação entra no registro de atividades. A senha (hash), tokens e chaves internas não entram.
- **Excluir conta** (`DELETE /api/v1/account`): pede a senha de novo. Numa única transação apaga comparações,
  conversas, documentos (e em cascata páginas, análises, estudo e destaques), a conta e as sessões, e grava no outbox
  uma mensagem por documento para apagar o arquivo no armazenamento e os vetores no Qdrant. Assim a limpeza externa
  acontece mesmo que o worker esteja parado na hora. Se um documento for apagado enquanto ainda está sendo indexado,
  o worker de indexação detecta e remove os vetores que acabou de gravar.
- **Retenção** (`RetentionService`, na API, a cada 6 horas): registro de atividades 180 dias, sessões encerradas
  30 dias, uso de IA 400 dias (para o limite mensal e o histórico de custo de um ano), contas sem e-mail confirmado
  7 dias. Os prazos ficam em `Privacy:*` e podem mudar sem recompilar.
- **Termos e política** em `/termos` e `/privacidade`, ligados no cadastro e na tela Conta. São textos-modelo.

## Consequências

- O pedido de exclusão é imediato e não tem "período de arrependimento". A pessoa é avisada e convidada a baixar os
  dados antes.
- O backup (F5.07) ainda pode conter dados de uma conta excluída até o backup expirar; a política de privacidade
  precisa citar esse prazo quando o backup de produção for definido.
- Os textos legais precisam de revisão jurídica e dos dados do controlador antes de publicar (ver `docs/pendencias.md`).
- O provedor de IA recebe trechos dos documentos; a política diz isso. Usar um provedor sem retenção de dados é uma
  decisão de contrato, fora do código.

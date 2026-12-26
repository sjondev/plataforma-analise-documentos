# ADR-0011 — Documentos guardados no aparelho (modo offline)

- Status: aceito
- Data: 2026-12-02

## Contexto

Até a fase 6, o app web não guardava nada da API no aparelho: o service worker guarda só os arquivos do próprio app
(ADR-0001, PWA). Sem internet, dava para abrir o app, mas nenhum documento. O app do celular já guardava o que a
pessoa tinha aberto, num cache que apaga os mais antigos quando passa de 500 MB, sem garantia de que um documento
específico continua lá.

A pessoa quer escolher documentos para ler e ouvir sem internet (no avião, no metrô).

## Decisão

- **Escolha explícita, um documento por vez**: "Guardar no aparelho" no menu ⋯ (web) e na tela do documento (app).
  Nada é guardado sem a pessoa pedir.
- **O que é guardado**: o PDF, o texto de todas as páginas (o "Ouvir" lê esse texto) e os dados do documento. Destaques,
  anotações, chat, análises e estudo continuam online.
- **Web**: Cache Storage do navegador (`documentos-offline-v1`), separado do cache do service worker, lido pelo código
  do app. As funções da API tentam a rede primeiro e, só se a conexão falhar, usam a cópia
  (`withOffline`). Erros da API (404, 403…) nunca são trocados pela cópia. O PDF guardado abre direto da cópia.
  Sem internet, o app abre com a última conta que guardou documentos neste aparelho, só para ler e ouvir.
- **App**: o PDF fica na pasta do app e é marcado como fixado (não sai quando o cache passa de 500 MB); o texto das
  páginas vai para o cache local de JSON.
- **Limite**: 500 MB de documentos guardados na web (e a cota do navegador é conferida antes de baixar); no app, os
  fixados contam no mesmo limite de 500 MB, mas nunca são apagados automaticamente.
- **Ao sair da conta ou excluir a conta, tudo é apagado** (web e app). Se outra conta entrar no mesmo navegador,
  os documentos da anterior são apagados.

## Consequências

- Os documentos guardados ficam no aparelho **sem criptografia própria** (só a do sistema, quando o aparelho tem
  bloqueio de tela). A tela de guardar avisa para usar em aparelho pessoal.
- O navegador pode apagar o que foi guardado se faltar espaço; o app pede armazenamento persistente
  (`navigator.storage.persist()`), mas o navegador pode não aceitar, e o Safari do iPhone é o mais restritivo.
- A voz do "Ouvir" sem internet depende das vozes instaladas no aparelho (no iPhone e no Android, as vozes do
  sistema funcionam sem internet; algumas vozes "aprimoradas" do Chrome no computador precisam de conexão).
- Progresso de leitura feito sem internet no app entra na fila e é enviado quando a conexão volta (fase 6); na web, não
  é salvo enquanto estiver sem internet.

# Pendências (fase "o que falta")

Pontos que ficaram para depois das fases 5 e 6, antes da revisão de código. Cada item diz o que falta, por que
ficou para depois e onde está documentado. Atualize esta lista ao resolver um item.

## Validar com IA real

Tudo abaixo funciona com a IA simulada dos testes (`FakeAiChatClient`), mas ainda não rodou com uma chave real
(Anthropic ou OpenAI). Precisa de `ANTHROPIC_API_KEY` no `.env` e gera custo por uso.

- [ ] Modo estudo das análises (`analysis.v2`, modo `Study`).
- [ ] Geração de flashcards (`flashcards.v1`) e de questionários (`quiz.v1`).
- [ ] Comparação de documentos (`compare.v1`), incluindo as referências `[D2 p. 5]`.
- [ ] Rodar o conjunto de avaliação (`eval/`) e registrar a precisão das referências do chat e da análise visual.

## Funcionalidades a melhorar

- [x] **Busca no conteúdo** por relevância: frase exata, palavras (BM25, sem acento) e sentido (embeddings, acha
      sinônimos), juntas por RRF. Limite: com o modelo local a busca por sentido tem margem pequena (ver `rotas.md`).
- [x] **Perguntas de autoavaliação do modo estudo**: o material agora termina com um gabarito comentado (resposta,
      porquê e página), escondido na web e no app até a pessoa pedir. Prompt `analysis@3`; falta validar com IA real.
- [x] **Histórico de estudos**: cada revisão de flashcard agora fica registrada (`FlashcardReviews`). O histórico
      mostra quantas a pessoa lembrou por dia, e há estatística de acerto em `GET /flashcards/stats` (tela Estudar).
      Revisões anteriores à fase 7 não têm nota guardada e ficam fora.
- [x] **PDF exportado**: tabelas em grade (largura por conteúdo, texto quebrado na célula, cabeçalho repetido) e
      fonte de apoio para símbolos. Emoji comuns viram símbolo equivalente; os raros são omitidos (limite do PdfPig).
- [x] **Destaques em página escaneada**: o OCR guarda a posição de cada palavra e o leitor web monta uma camada de
      texto invisível sobre a imagem (teste de ponta a ponta com um ofício digitalizado). Limites: páginas digitalizadas
      processadas antes da fase 7 não têm as posições (só voltando a processar o documento); a precisão depende do
      OCR; o app do celular ainda não tem destaques.
- [x] **Modo offline**: "Guardar no aparelho" na web (Cache Storage) e no app (PDF fixado e texto das páginas), para
      ler e ouvir sem internet; apagado ao sair da conta (ADR-0011). Testado sem internet no navegador (Chromium).
      Falta conferir no Safari do iPhone instalado como app e no emulador Android.
- [x] **Modo sigiloso**: "Modo sigiloso" na biblioteca (web e app) abre um PDF do aparelho sem enviar ao servidor,
      só para ler e ouvir (vozes do aparelho). IA, busca, destaques, estudo, MP3 e exportação não existem nesse modo.
      Termo em popup, com aceite gravado na conta (versão, data, navegador/aparelho) e pedido de novo quando a versão
      muda (ADR-0012). Android bloqueia captura (FLAG_SECURE); iPhone só detecta e avisa; navegador não bloqueia.
      Testado no Chromium (nenhum dado do PDF sai do navegador) e com testes do app. Falta conferir no emulador
      Android (bloqueio de captura) e num iPhone (aviso de captura), que não dá para rodar neste ambiente.
- [x] **Ouvir direto da biblioteca**: botão de play em cada PDF pronto (web e app) lê em voz alta sem abrir o
      documento, de onde a pessoa parou, numa barra presa embaixo da lista (pausar, frase anterior/próxima, velocidade,
      voz, "Abrir" e fechar). Salva a posição como o leitor. Testado de ponta a ponta no Chromium (voz simulada) e com
      teste do app. Limites: na web a leitura para ao sair da biblioteca e com a tela do celular apagada (limite da voz
      do navegador); no app, continuar com o app em segundo plano ou a tela apagada ainda precisa ser conferido no
      emulador. O botão de baixar o áudio do PDF na biblioteca entra junto com o áudio baixável (Fase 8).
- [ ] **Voz paga para o "Ouvir"** (ex.: vozes neurais de um provedor de TTS), como opção para vender a um cliente.
      Hoje usa a voz grátis do aparelho.

## Operação

- [ ] Varredura do OWASP ZAP **com login** (hoje só sem login) e teste de invasão manual antes de clientes com dados sensíveis.
- [ ] 2 alertas moderados em ferramentas de build (`minimatch`/`glob` via ESLint e workbox); atualizar quando houver versão corrigida.
- [ ] Teste de carga do chat com IA real (`carga/chat.js`, gera custo).
- [ ] Falhas raras de teste e2e: tela inicial em branco uma vez (iPhone) e, algumas vezes, a anotação da página não
      aparece depois de recarregar (iPhone, Safari e Chrome). Não se repetiram em execuções seguidas. Investigar com o trace se voltarem no CI.
- [ ] **Termos de uso e política de privacidade** são textos-modelo: precisam de revisão jurídica e do nome, CNPJ e
      contato do controlador (encarregado de dados) antes de publicar.

- [ ] Índice de busca de PDF grande é lento com embeddings locais na CPU (1.500 páginas: ~10 min). Medir OCR de
      PDF grande escaneado com a imagem oficial do worker.
- [x] Imagem de embeddings local menor: 1,5 GB em vez de 21 GB, mesmos vetores e mais rápida
      ([avaliação](avaliacoes/embeddings-imagem-menor.md)). Testes de integração e CI ainda usam a imagem antiga.
      Embeddings por API (pago) não avaliados.
- [ ] Resolver o conflito entre o PR do áudio para baixar (#18) e o da fase 4 (#19) em `ReaderPage` e `docs/api/rotas.md`
      quando um dos dois for aceito.

## Aplicativo (Fase 6)

- [ ] Rodar o app no emulador Android e num aparelho físico (aqui foi validado por testes contra a API local e pelas
      telas no navegador). Conferir o "Ouvir" com a tela bloqueada.
- [ ] iPhone: conta Apple Developer, assinatura e TestFlight (o CI só compila sem assinar).
- [ ] Publicar na Play Store: chave de assinatura própria (fora do repositório) e conta de desenvolvedor.
- [ ] Levar ao app: destaques e anotações, comparação de documentos, pastas, categorias, painel e histórico.
- [ ] Abrir os links de confirmação de e-mail e de nova senha direto no app (App Links / Universal Links).
- [ ] Áudio baixável do "Ouvir" (PR #18) no app, depois que entrar no main.

## Publicação

- [ ] Primeira publicação real: certificado do Let's Encrypt, SMTP real, imagens no ghcr.io e `cloud/nuvem.sh plan/apply`
      numa conta da Azure (padrão) ou AWS. Nada disso foi executado contra serviços reais (só testes locais).
- [ ] Adaptador de armazenamento para o Azure Blob Storage, para usar armazenamento gerenciado na Azure sem o
      SeaweedFS (na AWS, o S3 já funciona).
- [ ] Alta disponibilidade e troca de versão sem queda (mais de uma réplica atrás de um balanceador).

## Depois desta lista

Revisão de código completa (backend, frontend e infraestrutura), com explicação do que foi feito e melhorias.

# Aplicativo (Flutter)

Aplicativo Android e iPhone da plataforma. Usa as mesmas rotas da API do app web; nenhuma regra de negócio
é repetida aqui. Decisões em [ADR-0010](../docs/adr/0010-aplicativo-flutter.md).

## O que tem

| Tela | O que faz | Rotas da API |
| --- | --- | --- |
| Entrar, Criar conta, Esqueci minha senha | Login com tokens do app; cadastro e pedido de nova senha (a troca da senha e a confirmação do e-mail abrem pelo link do e-mail, no navegador). | `POST /auth/app/login`, `/auth/app/refresh`, `/auth/app/logout`, `/auth/register`, `/auth/resend-confirmation`, `/auth/forgot-password`, `GET /auth/me` |
| Biblioteca | Busca, filtros (todos, favoritos, com falha), favoritar, enviar PDF com progresso. Atualiza sozinha enquanto o servidor processa. | `GET /documents`, `POST /documents`, `PUT /documents/{id}/favorite`, SignalR `/api/hubs/documents` |
| Documento | Situação do processamento e da busca, tentar de novo, preparar a busca, excluir. | `GET /documents/{id}`, `POST .../reprocess`, `POST .../index`, `DELETE /documents/{id}` |
| Ler e ouvir | PDF (pdfrx), ir para página, continuar de onde parou e "Ouvir" na voz do aparelho, com a mesma divisão de frases do web. | `GET /documents/{id}/file`, `GET /documents/{id}/pages`, `GET/PUT /documents/{id}/progress` |
| Perguntar | Conversas sobre o documento, resposta em tempo real e referências que abrem a página. | `/conversations`, `POST /conversations/{id}/messages` (Server-Sent Events), `GET /ai/status` |
| Análises | Pedir análise (7 modos), acompanhar e ler; `[p. N]` abre o PDF na página. | `/documents/{id}/analyses` |
| Estudo e Revisar | Flashcards (gerar, criar, revisar com repetição espaçada) e questionários corrigidos no servidor. | `/study/generations`, `/flashcards`, `/flashcards/due`, `/flashcards/{id}/review`, `/quizzes` |
| Conta | Baixar meus dados (ZIP), excluir conta, termos, privacidade, sair. | `GET /account/export`, `DELETE /account` |

## Sessão e segurança

- **Access token** de 15 minutos no cabeçalho `Authorization: Bearer` e **refresh token** guardado no
  armazenamento seguro do aparelho (Keychain no iPhone, Keystore no Android). Nada de token em arquivo comum.
- O app renova o access token antes de vencer (e quando a API responde 401). Só uma renovação roda por vez,
  porque cada refresh token vale uma vez: usar um já trocado encerra a sessão (sinal de que foi copiado).
- Sair, trocar a senha ou excluir a conta derruba o token na hora (a API confere a sessão a cada pedido).
- Ao sair, o app apaga do aparelho os tokens, o cache, os PDFs baixados e as pendências.
- HTTPS sempre. A exceção é `10.0.2.2` e `localhost`, para testar contra o `docker compose` do computador
  (`android/app/src/main/res/xml/network_security_config.xml`).

## Sem internet

- A biblioteca, o documento, as análises, os flashcards para revisar e os questionários ficam guardados no
  aparelho. Sem conexão, a tela mostra a última versão e uma faixa avisando de quando ela é.
- O PDF aberto fica no aparelho (até 500 MB; os abertos há mais tempo saem primeiro), então dá para ler sem
  internet. O texto das páginas usado pelo "Ouvir" também fica guardado.
- Progresso de leitura e revisões de flashcards feitas sem conexão entram numa fila e são enviados quando a
  conexão volta (ou pelo botão "Enviar agora" na tela Conta).

## Rodar no seu computador (emulador Android)

Pré-requisitos: Flutter 3.50.1, Android Studio com um emulador, e o projeto no ar com `docker compose up -d`
(o app fala com o nginx em `http://localhost:3000`, que o emulador enxerga como `http://10.0.2.2:3000`).

```bash
cd mobile
flutter pub get
flutter run                                   # usa http://10.0.2.2:3000
flutter run --dart-define=API_URL=http://192.168.0.10:3000   # aparelho físico na mesma rede (IP do computador)
```

Num aparelho físico, o endereço do computador precisa estar liberado em `network_security_config.xml`
(o padrão só libera `10.0.2.2` e `localhost`).

Também dá para instalar o APK de teste gerado pelo CI: na aba Actions, execução "Aplicativo", artefato
`app-android-teste` → `adb install app-release.apk`. Esse APK usa `http://10.0.2.2:3000`; para outro endereço,
rode o workflow manualmente informando `api_url`.

## Comandos

| Comando | Para quê |
| --- | --- |
| `flutter test` | Testes de unidade e de tela. |
| `API_URL=http://localhost:3000 flutter test test/integracao` | Testes contra a API local de verdade (cadastro, confirmação pelo Mailpit, envio, processamento, leitura, tokens). |
| `dart run swagger_parser` | Regenera o cliente da API (`lib/core/api/generated`) a partir de `docs/api/openapi-v1.json`. O CI falha se estiver desatualizado. |
| `dart analyze --fatal-infos` | Análise estática. |
| `flutter build apk --release` | APK de teste (assinado com a chave de depuração). |

## Estrutura

```
lib/
  app/        tema, rotas (go_router) e o app
  core/       cliente da API gerado, sessão e tokens, cache, PDFs no aparelho, fila de sincronização, SignalR
  features/   uma pasta por funcionalidade: auth, library, document, reader, chat, analyses, study, account
```

Estado com Riverpod. O cliente da API é gerado com `swagger_parser` (Dio, modelos simples, sem `build_runner`).

## Limitações

- **Não publicado em loja.** O APK do CI é para teste. Publicar na Play Store pede uma chave de assinatura e a
  conta de desenvolvedor; no iPhone, conta Apple Developer, assinatura e TestFlight. O CI só confirma que o app
  compila para iOS (sem assinar); não foi aberto num iPhone.
- **Não rodou num aparelho Android nem iPhone neste ambiente** (sem Android SDK aqui). Foi validado com
  testes contra a API local e abrindo as telas no navegador (build web só para teste). Falta rodar no emulador.
- O "Ouvir" usa a voz do aparelho e escolhe a mais natural instalada (qualidade "very high"/"premium" antes da
  padrão); dá para trocar a voz na barra do Ouvir. A qualidade depende das vozes em português instaladas: no Android,
  Ajustes › Idioma › Saída de conversão de texto em voz › Google › Instalar dados de voz; no iPhone, Ajustes ›
  Acessibilidade › Conteúdo Falado › Vozes (baixe uma voz "Aprimorada"). Não há serviço de áudio
  em segundo plano; ouvir com a tela bloqueada não foi testado.
- Destaques e anotações, comparação de documentos, pastas, categorias, painel e histórico ainda só no app web.
- Confirmar e-mail e criar nova senha abrem o link no navegador (o app não captura esses links).
- "Guardar no aparelho" (tela do documento) baixa o PDF e o texto das páginas para ler e ouvir sem internet;
  fica fora da limpeza automática do cache e é apagado ao sair da conta (ADR-0011). Os arquivos não têm
  criptografia própria, só a do sistema. Ainda não testado no emulador.
- Modo sigiloso (ícone de cadeado na biblioteca): PDF aberto só na memória, sem enviar ao servidor (ADR-0012).
  No Android bloqueia captura de tela (`FLAG_SECURE`); no iPhone só detecta e avisa. Ainda não testado no
  emulador nem num iPhone.
- Revisão de flashcard feita sem internet: o servidor calcula a próxima data na hora em que recebe, não na hora
  da revisão.
- A pasta `web/` existe só para os testes de tela no navegador; o app web oficial é o `frontend/`.

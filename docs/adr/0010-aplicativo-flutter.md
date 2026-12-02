# ADR-0010 — Aplicativo Flutter e login por tokens

- Status: aceito
- Data: 2026-12-02

## Contexto

A Fase 6 traz o aplicativo para Android e iPhone. Ele precisa usar as mesmas rotas do app web, sem repetir regras de
negócio, guardar a sessão com segurança no aparelho e funcionar quando a internet cai.

O app web usa cookie `HttpOnly` mais token antiforgery. Num aplicativo nativo o cookie é desajeitado (não há
navegador para guardar e proteger o cookie) e o CSRF não faz sentido (não há site de terceiros abrindo a API no
mesmo navegador).

## Decisão

- **Flutter** (3.50.1), um projeto em `mobile/` com uma pasta por funcionalidade (`lib/features`), estado com
  Riverpod e rotas com go_router.
- **Cliente da API gerado** do `docs/api/openapi-v1.json` com `swagger_parser` (Dio e modelos simples, sem
  `build_runner`). O CI regenera e falha se o código gerado estiver desatualizado.
- **Login do app por tokens**, com rotas próprias (`/auth/app/login`, `/refresh`, `/logout`):
  - access token de 15 minutos, emitido pelo esquema `BearerToken` do ASP.NET Core (protegido pelo Data Protection,
    a mesma chave dos cookies; não há segredo novo para guardar);
  - refresh token aleatório (32 bytes), guardado no banco só como hash SHA-256, na mesma tabela de sessões do web;
  - rotação a cada renovação e detecção de reuso: um refresh token já trocado que aparece de novo encerra a sessão;
  - a API confere a sessão a cada requisição com token, então sair, trocar a senha ou excluir a conta valem na hora.
- **CSRF** continua obrigatório para quem tem cookie. Requisições **sem** cookie de sessão que mandam
  `Authorization: Bearer` ou `X-App-Client` dispensam o token antiforgery: um site de terceiros não consegue mandar
  esses cabeçalhos pelo navegador sem CORS, que a API não libera para eles.
- **Tokens no armazenamento seguro** do aparelho (`flutter_secure_storage`: Keychain e Keystore).
- **Sem internet:** cache das respostas de leitura (SharedPreferences, só JSON, nunca tokens), PDFs abertos guardados
  numa pasta do app (limite de 500 MB) e fila de sincronização para progresso de leitura e revisões de flashcards.
  Ao sair da conta, tudo é apagado do aparelho.
- **Leitor:** pdfrx (PDFium). **Ouvir:** voz do próprio aparelho (`flutter_tts`), com a mesma divisão de frases do
  app web (testada com os mesmos casos), para o progresso do "Ouvir" valer nos dois.
- **Builds:** o CI gera um APK de teste (assinado com a chave de depuração) e compila para iOS sem assinar num runner
  macOS. Publicar em loja fica para quando houver conta de desenvolvedor e aprovação.

## Consequências

- O app usa exatamente as mesmas regras do servidor; mudança na API aparece no CI do app (cliente gerado).
- Um refresh token copiado de um aparelho vale uma vez só e derruba a sessão quando o dono renova.
- Sem conta Apple Developer não há TestFlight; o app ainda não foi aberto num iPhone.
- Algumas telas do web (destaques, comparação, pastas, categorias, painel) ainda não estão no app.

# ADR-0012 — Modo sigiloso

- Status: aceito
- Data: 2026-12-02

## Contexto

Alguns clientes (ex.: advogados) têm documentos que não podem ser enviados a um servidor de terceiros, mas querem
ler e ouvir esses documentos no app. Também querem que fique registrado que a pessoa foi avisada das regras e dos
limites técnicos.

## Decisão

- **O PDF não sai do aparelho.** No modo sigiloso, o arquivo é escolhido no aparelho e aberto na memória: pdf.js na
  web, pdfrx no app. Não existe rota da API para ele; o texto das páginas para o "Ouvir" também é lido no aparelho.
- **Nada é guardado.** Ao fechar o documento (ou a aba), ele sai da memória. No app, a cópia temporária que o
  seletor de arquivos faz é apagada logo depois da leitura (`FilePicker.clearTemporaryFiles`).
- **O que fica de fora, por consequência:** IA (análise, chat, comparação), busca, destaques, estudo, MP3 e
  exportação. Não são botões desativados: a tela do modo sigiloso simplesmente não tem essas funções, porque todas
  precisam do documento no servidor.
- **Voz só do aparelho.** Vozes online (ex.: "Google português do Brasil" no Chrome; vozes com `network_required` no
  Android) mandam o texto para um servidor, então não são usadas. Se o aparelho não tiver voz local em português, o
  "Ouvir" avisa e não lê.
- **Termo com aceite gravado na conta.** Antes do primeiro uso aparece um popup com o termo. O aceite é gravado na
  tabela `TermAcceptances` (usuário, termo, versão, data, User-Agent), um registro por aceite, e entra no histórico de
  atividades e no "Baixar meus dados". O texto fica em `ConfidentialModeTerm`; ao mudá-lo, sobe-se a `Version`, e
  quem aceitou a anterior vê o termo de novo. Se o termo mudar entre mostrar e aceitar, a API responde 409.
- **Sem internet:** web e app guardam a última resposta do termo no aparelho (apagada ao sair da conta). Se ela diz
  que a versão vista já foi aceita, o modo abre sem conexão. Aceitar exige conexão.
- **Tela:**
  - Android: `FLAG_SECURE` enquanto o documento está aberto (captura e gravação saem pretas; some da lista de apps
    recentes). Código em `MainActivity.kt`.
  - iPhone: o iOS não permite bloquear. O app detecta captura (`userDidTakeScreenshotNotification`) e avisa;
    durante gravação ou espelhamento (`UIScreen.isCaptured`) esconde o documento e mostra um aviso. Código em
    `AppDelegate.swift`.
  - Navegador: não há como impedir captura nem gravação. O termo e a tela dizem isso.

## Consequências

- O modo sigiloso não protege contra malware no aparelho nem contra quem tem o aparelho desbloqueado; o termo diz isso.
- Páginas digitalizadas (só imagem) não têm texto no modo sigiloso, porque o OCR roda no servidor: o "Ouvir" pula
  essas páginas.
- Progresso de leitura não é salvo no modo sigiloso (salvar exigiria mandar ao servidor algo sobre o documento).
- Não validado neste ambiente: bloqueio de captura num Android real ou emulador, e o aviso num iPhone.

# ADR-0013 — Áudio baixável do "Ouvir" (melhoria da Fase 8)

- Status: aceito
- Data: 2026-12-02

## Contexto

O "Ouvir" da Fase 2 lê o documento com a voz do próprio aparelho (Web Speech API): funciona sem custo, mas não gera
arquivo. A pessoa quer **baixar o áudio** do documento (ou de um capítulo) para ouvir offline, quantas vezes quiser,
sem depender do navegador nem da voz instalada no celular. O dono do projeto pediu para começar pela opção gratuita
e deixar o caminho aberto para uma voz paga (para vender a um cliente) e para uma voz própria, treinada em outro
projeto, sem misturar os dois códigos.

## Decisão

### Voz gratuita e local: Piper

- Container `tts` (`docker/tts`): servidor HTTP mínimo em Python com o [Piper](https://github.com/OHF-Voice/piper1-gpl)
  (`piper-tts` 1.8.0, ONNX, CPU) e codificação MP3 com `lameenc`.
- Voz padrão **`pt_BR-cadu-medium`** (desde dez/2026, a versão do commit 6992629 do rhasspy/piper-voices; antes era a Faber) (português do Brasil, 22 kHz). Dataset da voz sob licença **CC0** (model card no
  Hugging Face), então pode ser usada comercialmente.
- A voz é **baixada no build** (Hugging Face, tag `v1.0.0`) e conferida por **SHA-256**; em execução o container fica
  só na rede interna `dados`, **sem internet**, com sistema de arquivos somente leitura e usuário sem privilégios.
  O texto dos documentos nunca sai do servidor.
- O `piper-tts` é GPL-3.0. Ele roda isolado no próprio container e é usado só por HTTP, como um programa separado;
  o código da plataforma não o incorpora.
- Desempenho medido: ~9 s de fala em ~0,5 s de CPU (≈ 15× mais rápido que o tempo real). Um livro de 300 páginas
  (~10 h de fala) leva por volta de 40 minutos num núcleo.
- MP3 mono 64 kbps: ~29 MB por hora de fala.

### Fluxo

1. `POST /documents/{id}/audios` (documento inteiro, capítulo ou intervalo de páginas, voz e velocidade).
   A API valida (dono, documento pronto, serviço de voz no ar, voz existe, limites) e enfileira `GenerateDocumentAudio`.
   Pedido igual a um áudio que já existe (mesmas páginas, voz e velocidade) devolve o existente (200) em vez de gerar outro.
2. O **worker de PDF** (sem internet) lê o texto já extraído das páginas (inclusive o do OCR), limpa (junta palavras
   hifenizadas no fim da linha, une linhas, mantém parágrafos) e divide em partes de até `Tts:MaxCharactersPerRequest`
   caracteres, sempre no fim de uma frase.
3. Cada parte vira MP3 no serviço de voz; as partes (mesmo formato) são concatenadas num arquivo temporário e,
   no fim, guardadas no storage em `users/{dono}/documents/{doc}/audio/{audio}.mp3`, junto dos derivados do documento.
4. O andamento vai ao navegador pelo SignalR (`audioProgress`). Páginas sem texto são puladas e contadas (`skippedPages`).
5. `GET .../audios/{audioId}/file` serve o MP3 com `Range` (206) e `Content-Disposition: attachment` com o nome do
   documento e do capítulo (ou `?download=false` para tocar no navegador).

Apagar o áudio remove o arquivo (pelo worker, com novas tentativas). Apagar o documento apaga todos os áudios dele
(mesmo prefixo no storage, e cascata no banco). Se a pessoa apagar um áudio enquanto ele é gerado, o worker para na
próxima parte e descarta o que já tinha feito.

### Leitura natural (mesmo com uma voz simples)

O texto passa por `AudioText` antes de virar fala. A voz (espeak-ng por baixo do Piper) já lê bem números,
milhares, porcentagem, ordinais (1º, 2ª), incisos em romano e siglas (CPF, INSS são soletradas). O resto é tratado aqui:

| Problema no PDF | O que a plataforma faz |
| --- | --- |
| Palavra quebrada no fim da linha ("infor-mação") e linhas do mesmo parágrafo | Junta |
| Título sem ponto colado na frase seguinte | Vira parágrafo próprio, com ponto (pausa e entonação de fim) |
| Cabeçalho e rodapé repetidos em toda página, número de página ("Página 3 de 10") | Removidos |
| Notas de rodapé (pela estrutura da página) e referências numéricas "[12]" | Não são lidas |
| Pontilhado de sumário, marcadores de lista (•) | Removidos; cada item vira um parágrafo |
| Datas "02/12/2026", horas "14h30" | "2 de dezembro de 2026", "14 horas e 30 minutos" |
| Dinheiro "R$ 1.500,00", "US$ 2,50" | "1500 reais", "2 dólares e 50 centavos" |
| Abreviações (Sr., Dra., art., pág., nº, §, etc., Ltda.) | Por extenso, sem a pausa falsa do ponto |
| Intervalos "10-20" | "10 a 20" (não mexe em CEP, telefone, códigos) |
| Links | "endereço gov.br" em vez de letra por letra |
| Travessão | Pausa curta (vírgula) |
| Pausas todas iguais (soa como máquina) | Pausa conforme a pontuação: ~0,3 s (vírgula, frase cortada), ~0,35 s (dois-pontos), ~0,4 s (ponto), ~0,55 s (pergunta, exclamação) e ~0,85 s entre parágrafos, com uma pequena variação (sempre a mesma para o mesmo texto) |
| Fala apressada | Ritmo 15% mais calmo que o padrão da voz (`BASE_LENGTH_SCALE` 1,15; era 1,06 e embolava em trechos densos, pedido do dono em 26/12); em velocidade maior as pausas encurtam menos que a fala |
| Valor lido errado ("R$ 4,7 milhões" virava "quatro reais, 7 milhões") | O texto passava por dois preparadores. Para a voz do servidor (`Local`) o backend só limpa (`AudioText.Tidy`), e o normalizador do serviço de voz escreve por extenso. `Tts:Provider=Http` e a voz paga recebem o texto já por extenso: se apontar `Http` para um serviço que também normaliza (como este container), desligue o normalizador dele com `NORMALIZE_TEXT=0` |
| Volume que muda de frase para frase e de uma parte do documento para outra | A voz não normaliza frase a frase; o texto todo é levado ao mesmo nível de fala (-19 dBFS), com limitador suave (pico -1 dBFS) |
| "R" fraco no fim de sílaba ("porta", "falar") | Até dez/2026 o serviço trocava pelo "r" vibrante e alongava o "m"/"n" do fim de sílaba, para a voz antiga. Com o Cadu novo (commit 6992629 do rhasspy/piper-voices, medido no Neural Voice Studio), essas trocas pioram a voz: o "r" vibrante quase não aparece no treino dele. Agora as regras são uma lista configurável (`PHONEME_RULES`, vazia por padrão; opções `r_coda_forte`, `nasal_sem_n`, `lh_lj`, `r_vibrante`, `nasais_longas`), e a clareza vem de menos variação na voz (`noise_scale` 0,3 e `noise_w` 0,2 no Cadu: 87,7% das palavras difíceis reconhecidas, contra 81,7% no padrão) |
| CPF, RG, CNPJ e CEP lidos como números grandes ("493 milhões...") | Dígito a dígito, por grupos: "4 9 3, 8 2 4, 8 3 8, traço 7 0". Também no "Ouvir" ao vivo |
| Silêncios desiguais e estalos entre frases | Silêncio das pontas de cada frase cortado e rampa de 8 ms, então só fica a pausa escolhida |

Os valores das pausas, do ritmo e do volume são variáveis de ambiente do container `tts` (`docker/tts/server.py`).

O "Ouvir" ao vivo (voz do aparelho) não passa por essa preparação: as vozes do iPhone e do Android já tratam
a maior parte desses casos. Se precisar, a mesma lógica pode ser levada para o frontend.

### Limites

| Configuração | Padrão | Para quê |
| --- | --- | --- |
| `Audio:MaxCharactersPerAudio` | 1.000.000 (~17 h) | Acima disso, gere por capítulos. Cabe no `/tmp` de 1 GB do worker. |
| `Audio:MaxActivePerUser` | 3 | Áudios na fila ou sendo gerados por pessoa. |
| `Audio:MaxAudiosPerDocument` | 30 | Áudios guardados por documento. |
| `Worker:ConcurrentAudioJobs` | 1 | Áudios gerados ao mesmo tempo por worker (CPU). |
| `Worker:AudioJobTimeout` | 6 h | Tempo máximo de um áudio. |
| `Tts:MaxCharactersPerRequest` | 3000 | Tamanho de cada parte enviada ao serviço de voz. |

Falha temporária do serviço de voz é repetida (15 s, 1 min, 5 min); esgotadas as tentativas, o áudio fica `Failed`
com o motivo e um botão "Tentar de novo".

### Voz trocável por configuração

A aplicação depende só de `ITextToSpeech`. Hoje há dois provedores, escolhidos em `TTS_PROVIDER` (`Tts:Provider`):

- **`Local`** (padrão): o container `tts` deste repositório.
- **`Http`**: **qualquer serviço de voz externo** que siga o contrato abaixo, em outro projeto ou servidor (por exemplo,
  uma voz treinada por você). Configure `TTS_HTTP_URL` e, se ele exigir, `TTS_HTTP_API_KEY` (enviada como
  `Authorization: Bearer ...`). Nada no app muda: só o `.env`.

Cada áudio guarda `provider`, `voice` e `isPaid`, então áudios antigos continuam válidos depois de trocar de voz.

#### Contrato do serviço de voz

| Rota | Resposta |
| --- | --- |
| `GET /voices` | `[{ "id": "minha-voz", "name": "Minha voz", "language": "pt-BR", "default": true, "paid": false }]` |
| `POST /synthesize` com `{ "text": "...", "voice": "minha-voz", "speed": 1.0 }` | `200 audio/mpeg` (MP3 mono, mesma taxa em todas as respostas) e cabeçalho `X-Audio-Seconds` com a duração |
| `GET /health` (opcional) | `200` quando pronto |

Regras: aceitar até `Tts:MaxCharactersPerRequest` caracteres por chamada; `speed` entre 0,5 e 2; erro temporário
deve ser 429/5xx (a plataforma repete), pedido inválido 4xx (falha na hora). A referência é `docker/tts/server.py`.

### Vozes grátis

A imagem `tts` traz três vozes do Piper em português do Brasil, todas com dataset CC0: **Faber**, **Cadu** (padrão) e
**Jeff**. A tela mostra o seletor de voz quando há mais de uma. Outras vozes entram no argumento `VOICES` do
`docker/tts/Dockerfile` (nome e SHA-256 dos dois arquivos).

### Voz neural paga (Azure), opcional

Para quem quer uma voz bem mais natural (ex.: para vender a um cliente), a plataforma junta à voz do servidor as vozes
neurais da **Azure Speech** (Francisca, Antônio e Thalita, em `Tts:Azure:Voices`):

- **Desligada sem chave.** Só liga com `AZURE_SPEECH_KEY` e `AZURE_SPEECH_REGION` (variável de ambiente ou
  user-secrets; nunca no repositório). Sem chave, nada muda e não há custo. A chave só vai para a API e o worker de IA.
- **Uma voz, um provedor.** O `TextToSpeechRouter` junta as vozes de todos os provedores; o id decide quem gera (as da
  Azure têm o prefixo `azure:`). A voz padrão é sempre a grátis. A lista de vozes não chama a Azure (não gasta nada).
- **Quem gera:** a voz do servidor fica no worker de PDF (sem internet); a voz online (Azure ou `Http`) vai na mensagem
  `GenerateOnlineDocumentAudio` para o **worker de IA**, que já tem internet. O worker de PDF continua sem internet.
- **Cota e custo:** a Azure cobra por caractere (~US$ 16 por milhão nas vozes neurais). `Audio:PaidCharactersPerUserPerMonth`
  (padrão 300 mil ≈ 5 h de fala ≈ US$ 5 por pessoa por mês; `TTS_PAID_CHARACTERS_PER_MONTH`) é conferida antes de
  enfileirar, pela soma do texto das páginas pedidas. Cada áudio grava `isPaid` e `characterCount` (base para cobrar do
  cliente). Áudio que falhou não conta.
- **Privacidade:** o texto do trecho é enviado à Microsoft. A tela mostra o aviso ao escolher uma voz paga. O modo
  sigiloso não tem MP3 (o documento não chega ao servidor), então nunca passa por voz online.
- **Formato:** MP3 mono 48 kbps (24 kHz), igual em todas as partes, para emendar. SSML com a velocidade (`prosody rate`)
  e pausa de 700 ms entre parágrafos.
- **Testes:** uma Azure de mentira (`FakeAzureSpeech`) confere chave, formato e SSML e gera a fala com o Piper real;
  a Azure real não foi chamada (sem chave neste ambiente).

Outra voz paga (OpenAI, Google) entra do mesmo jeito: uma nova implementação de `ITextToSpeechEngine` com prefixo próprio.

## Consequências

- Áudio baixável sem custo por uso e sem internet; qualidade boa, mas inferior às vozes pagas mais recentes.
- A imagem `tts` tem ~590 MB e usa ~230 MB de RAM com uma voz carregada.
- Gerar áudio usa CPU do servidor; o limite de concorrência evita que atrapalhe o processamento de PDFs.
- O "Ouvir" ao vivo (voz do aparelho, frase a frase, com destaque) continua igual; o áudio baixável é um recurso a mais.

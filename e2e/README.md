# Testes de ponta a ponta

Playwright contra o ambiente completo do Docker Compose, em três navegadores: Chrome (computador), Safari
(computador, motor WebKit) e Safari do iPhone 15 (WebKit com tela, toque e user agent do iPhone).

| Arquivo | O que testa |
| --- | --- |
| `conta.spec.ts` | Cadastro, bloqueio sem confirmar o e-mail, confirmação pelo link do e-mail (Mailpit), entrar e sair. |
| `biblioteca.spec.ts` | Envio de PDF pela interface até ficar pronto (tempo real), busca no conteúdo e categorias com filtro. |
| `leitor.spec.ts` | Destaque de trecho (inclusive em página digitalizada, pela camada de texto do OCR), anotação de página e marcadores, conferindo que continuam depois de recarregar. |
| `estudo.spec.ts` | Flashcard manual, revisão, "continuar de onde parei" e histórico; aviso honesto quando falta a chave de IA. |
| `isolamento.spec.ts` | Outra pessoa não abre o documento nem pela URL nem pela API (404). |
| `pwa.spec.ts` | Manifest, ícones, ícone do iPhone, `viewport-fit=cover` e cabeçalhos de segurança. |

## Como rodar

```bash
# na raiz do repositório: ambiente com limite de login alto (os testes criam muitas contas)
echo "AUTH_ATTEMPTS_PER_MINUTE=1000" >> .env
docker compose up -d --build --wait

cd e2e && npm ci
npx playwright test --project=desktop-chromium        # Chrome, com o Playwright local

# Safari e iPhone (WebKit) pelo container oficial, que já traz os navegadores:
docker run --rm --network host --ipc=host -v "$PWD/..":/work -w /work/e2e \
  mcr.microsoft.com/playwright:v1.63.0-noble sh -c "npm ci && npx playwright test"
```

Variáveis: `E2E_BASE_URL` (padrão `http://127.0.0.1:3000`) e `E2E_MAILPIT_URL` (padrão `http://127.0.0.1:8025`).
Os PDFs usados são os de `eval/documentos`. Cada teste cria a própria conta, então podem rodar em paralelo.

## Limitações

- Funções que dependem de IA (chat, análises, geração de flashcards e questionários, comparação) não entram aqui,
  porque o CI não tem chave de IA. Elas são cobertas pelos testes de integração com a IA simulada e pelo conjunto de
  avaliação (`eval/`) com chave real.
- O WebKit do Playwright é o motor do Safari, mas não é o Safari do iPhone de verdade (ex.: a voz do "Ouvir" e o
  bloqueio de tela não são testáveis aqui). Conferir no aparelho continua necessário antes de publicar.
- Na primeira execução local, um teste no perfil do iPhone viu a tela inicial em branco uma vez. Não se repetiu em
  88 execuções seguidas; o CI guarda trace e captura de tela de qualquer falha para investigar se voltar.
- Numa execução completa posterior (com os testes de privacidade), o teste do leitor que anota a página falhou uma vez
  no perfil do iPhone: a anotação não apareceu na tela dentro de 15 s. Repetido 10 vezes em seguida, passou todas.
  Depois apareceu também no Chrome (3 falhas em 24 execuções logo após recriar o contêiner web), sempre no mesmo
  ponto: depois de recarregar, a anotação da página não está na lista. Em 60 execuções seguidas com registro das
  respostas da API não se repetiu. Fica na lista de pendências para investigar com o trace do CI.

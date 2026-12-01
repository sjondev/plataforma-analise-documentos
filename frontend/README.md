# Frontend — Leitor (app web)

React 18 + TypeScript + Vite, instalável como app (PWA). Pensado primeiro para o Safari do iPhone.

## Requisitos

- Node.js 20 ou mais novo
- A API rodando (veja o README da raiz) — em desenvolvimento, o Vite encaminha `/api` para `http://localhost:8080`

## Rodar

```bash
cd frontend
npm install
npm run dev
```

Abra http://localhost:5173. Para testar no iPhone na mesma rede Wi-Fi, use o endereço "Network" que o Vite mostra.
Se a API estiver em outro endereço: `VITE_API_PROXY=http://outro-host:8080 npm run dev`.
Com o Vite, configure `FRONTEND_URL=http://localhost:5173` no `.env` para os links dos e-mails abrirem aqui.

## Comandos

| Comando                              | O que faz                                                         |
| ------------------------------------ | ----------------------------------------------------------------- |
| `npm run dev`                        | Servidor de desenvolvimento                                       |
| `npm test`                           | Testes (Vitest + Testing Library)                                 |
| `npm run lint` / `npm run typecheck` | ESLint / TypeScript                                               |
| `npm run format`                     | Formata com Prettier                                              |
| `npm run build`                      | Build de produção em `dist/` (com service worker)                 |
| `npm run api:types`                  | Regenera os tipos da API a partir de `docs/api/openapi-v1.json`   |
| `npm run icons`                      | Gera os PNGs de instalação a partir de `public/icons/favicon.svg` |

## Estrutura

| Pasta               | Conteúdo                                                                            |
| ------------------- | ----------------------------------------------------------------------------------- |
| `src/components`    | Componentes reutilizáveis (Button, TextField, Alert, Card, Skeleton, EmptyState...) |
| `src/features/auth` | Sessão, login, cadastro, validação e proteção de rotas                              |
| `src/pages`         | Telas                                                                               |
| `src/layouts`       | Estrutura das telas (conta e área logada)                                           |
| `src/hooks`         | Tema, status de conexão                                                             |
| `src/services/api`  | Cliente HTTP tipado (gerado do OpenAPI), CSRF e erros                               |
| `src/styles`        | Tokens de design e estilos globais                                                  |

## Decisões

- **Sessão por cookie HttpOnly** na mesma origem (`/api` passa pelo Vite ou pelo nginx). O JavaScript nunca vê a credencial.
- **CSRF**: o cliente busca o token em `/api/v1/auth/csrf` e envia em `X-XSRF-TOKEN` em toda requisição que altera dados.
- **Estado do servidor** com TanStack Query; estado de tela com `useState`. Sem biblioteca global de estado por enquanto.
- **Tipos da API gerados** do OpenAPI: se a API mudar, rode `npm run api:types` e o TypeScript aponta o que quebrou.
- **Tema** claro/escuro seguindo o sistema, com opção manual em Conta.
- **PWA**: o service worker guarda só os arquivos do app. Respostas da API e documentos nunca ficam em cache.

## O que funciona offline

| Funciona sem internet                                | Precisa de internet                                    |
| ---------------------------------------------------- | ------------------------------------------------------ |
| Abrir o app instalado e ver o aviso de "sem conexão" | Entrar, criar conta, confirmar e-mail, redefinir senha |
| Trocar o tema                                        | Qualquer dado da conta                                 |

## Problemas comuns

- **Login não "gruda" no iPhone**: acesse sempre pelo mesmo endereço do app (o cookie é da origem). Não misture `localhost` e IP.
- **App instalado não atualiza**: feche e abra de novo; quando houver versão nova aparece o aviso "Atualizar".

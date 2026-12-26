# Segurança

Resumo dos controles, de como verificar e do resultado da última verificação. Detalhes de arquitetura nos ADRs
(`docs/adr`).

## Controles principais

| Área | Como está |
| --- | --- |
| Sessão | Cookie `HttpOnly`, `Secure`, `SameSite=Strict`; sessão revogável no servidor; bloqueio após tentativas erradas. |
| CSRF | Token antiforgery obrigatório em POST/PUT/DELETE (`X-XSRF-TOKEN`). |
| Isolamento entre usuários | Toda consulta filtra pelo dono; recurso de outra pessoa responde 404. Testado na integração (cada rota) e no e2e. |
| Limite de taxa | Geral por usuário/IP, forte em login/cadastro, próprio para IA (`Security:*PerMinute`). |
| Cabeçalhos | CSP, HSTS, `X-Content-Type-Options`, `Referrer-Policy`, `frame-ancestors 'none'`. |
| Upload | Assinatura binária do PDF, limite de tamanho, hash, antivírus (ClamAV) antes de aceitar. |
| PDFs | Processados num worker sem internet, sem chaves de IA, com limite de CPU e memória. |
| IA | Conteúdo do PDF tratado como dado (prompt injection testado com PDF malicioso); chaves só na API e no worker de IA. |
| Segredos | Só em variáveis de ambiente ou user-secrets; `.env` fora do git; busca de segredos no CI (gitleaks). |

## Verificações automáticas (CI)

- **Dependências**: `dotnet list package --vulnerable` (backend) e `npm audit --omit=dev --audit-level=high` (frontend).
- **Segredos**: gitleaks em todo PR. `.gitleaks.toml` libera só as senhas fictícias dos testes (`senha-forte-...-123`).
- **OWASP ZAP**: varredura do app (baseline) e da API pelo OpenAPI, no job de ponta a ponta, com o ambiente completo.
  O job falha com alerta de risco alto; os relatórios ficam como artefato (`e2e-relatorio`).

Para rodar o ZAP localmente (com o `docker compose` no ar):

```bash
mkdir -p /tmp/zap && chmod 777 /tmp/zap && cp docs/api/openapi-v1.json /tmp/zap/
docker run --rm --network host -v /tmp/zap:/zap/wrk zaproxy/zap-stable zap-baseline.py -t http://127.0.0.1:3000 -r baseline.html
docker run --rm --network host -v /tmp/zap:/zap/wrk zaproxy/zap-stable zap-api-scan.py -t /zap/wrk/openapi-v1.json -f openapi -O http://127.0.0.1:3000 -r api.html
```

## Resultado da última verificação (2026-12-02, ambiente local)

| Verificação | Resultado |
| --- | --- |
| ZAP baseline (app) | 0 falhas, 60 regras ok, 2 avisos (abaixo). |
| ZAP API (73 rotas do OpenAPI, varredura ativa) | 0 falhas, 114 regras ok, 1 aviso (abaixo). |
| Pacotes .NET vulneráveis | Nenhum. |
| npm (produção) | 0 vulnerabilidades. |
| npm (ferramentas de desenvolvimento) | 2 moderadas em `minimatch`/`glob`, usadas só pelo ESLint e pelo gerador do service worker no build. Não vão para o navegador. O Vitest foi atualizado para a 5.x para corrigir uma crítica no `tinypool`. |
| Segredos (gitleaks, histórico inteiro) | Nenhum, depois de liberar as senhas fictícias dos testes. |

Avisos aceitos, com motivo:

- **CSP `style-src 'unsafe-inline'`**: o React aplica estilos inline (ex.: posição dos destaques no PDF) e o pdf.js
  também. Scripts inline continuam bloqueados (`script-src` herda `'self'`), que é o vetor real de XSS.
- **"Modern Web Application"**: informativo (o app é uma SPA).
- **Unexpected Content-Type**: URLs inventadas pelo ZAP fora de `/api` recebem o `index.html` da SPA, que é o esperado.

## Limitações

- A varredura do ZAP é **sem login**: rotas protegidas respondem 401 e não são atacadas por dentro. O isolamento entre
  usuários e a validação dessas rotas são cobertos pelos testes de integração. Uma varredura autenticada fica na
  lista de pendências.
- A API tem limite de taxa, então parte das requisições da varredura ativa recebe 429; isso reduz a cobertura do ZAP.
- Não houve teste de invasão manual (pentest). Recomendado antes de vender para clientes com dados sensíveis.

import {
  expect,
  test as base,
  type APIRequestContext,
  type Page,
} from "@playwright/test";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const mailpit = process.env.E2E_MAILPIT_URL ?? "http://127.0.0.1:8025";
export const password = "senha-forte-e2e-123";
export const docsDir = fileURLToPath(
  new URL("../../eval/documentos/", import.meta.url),
);

export function uniqueEmail(prefix: string) {
  return `${prefix}-${Date.now()}-${Math.floor(Math.random() * 1e6)}@exemplo.com`;
}

async function csrf(request: APIRequestContext) {
  const res = await request.get("/api/v1/auth/csrf");
  expect(res.ok()).toBeTruthy();
  return ((await res.json()) as { token: string }).token;
}

/** Lê o link de confirmação no Mailpit (espera o e-mail chegar). */
export async function confirmationLink(email: string): Promise<URL> {
  for (let i = 0; i < 40; i++) {
    const search = await fetch(
      `${mailpit}/api/v1/search?query=${encodeURIComponent(`to:${email}`)}`,
    );
    const found = (await search.json()) as { messages: { ID: string }[] };
    if (found.messages?.length) {
      const msg = (await (
        await fetch(`${mailpit}/api/v1/message/${found.messages[0].ID}`)
      ).json()) as { Text: string };
      const match = /https?:\/\/[^\s"<]+confirmar-email[^\s"<]+/.exec(msg.Text);
      if (match) return new URL(match[0].replace(/&amp;/g, "&"));
    }
    await new Promise((r) => setTimeout(r, 500));
  }
  throw new Error(`E-mail de confirmação não chegou para ${email}`);
}

/** Cria a conta pela API, confirma pelo link do e-mail e entra. Os cookies ficam no contexto da página. */
export async function signUpAndLogin(page: Page, name = "Ana") {
  const request = page.request;
  const email = uniqueEmail("e2e");
  let token = await csrf(request);
  const reg = await request.post("/api/v1/auth/register", {
    headers: { "X-XSRF-TOKEN": token },
    data: { email, password, displayName: name },
  });
  expect(reg.status(), await reg.text()).toBeLessThan(300);
  const link = await confirmationLink(email);
  token = await csrf(request);
  const confirm = await request.post("/api/v1/auth/confirm-email", {
    headers: { "X-XSRF-TOKEN": token },
    data: Object.fromEntries(link.searchParams),
  });
  expect(confirm.status(), await confirm.text()).toBeLessThan(300);
  token = await csrf(request);
  const login = await request.post("/api/v1/auth/login", {
    headers: { "X-XSRF-TOKEN": token },
    data: { email, password, rememberMe: false },
  });
  expect(login.status(), await login.text()).toBeLessThan(300);
  return { email, name };
}

export interface Doc {
  id: string;
  title: string;
}

/** Envia um PDF da pasta eval/documentos e espera o processamento terminar. */
export async function uploadPdf(page: Page, fileName: string): Promise<Doc> {
  const request = page.request;
  const token = await csrf(request);
  const res = await request.post("/api/v1/documents?allowDuplicate=true", {
    headers: { "X-XSRF-TOKEN": token },
    multipart: {
      file: {
        name: fileName,
        mimeType: "application/pdf",
        buffer: readFileSync(docsDir + fileName),
      },
    },
  });
  expect(res.status(), await res.text()).toBe(201);
  const doc = (await res.json()) as Doc;
  await expect
    .poll(
      async () =>
        (
          (await (await request.get(`/api/v1/documents/${doc.id}`)).json()) as {
            status: string;
          }
        ).status,
      {
        timeout: 60_000,
        intervals: [500, 1000],
      },
    )
    .toBe("Ready");
  return doc;
}

/** Seleciona o texto de um elemento da camada de texto do PDF, como o usuário faria (funciona no toque também). */
export async function selectText(page: Page, pageNumber: number, text: string) {
  const span = page
    .locator(`[data-page="${pageNumber}"] span`)
    .filter({ hasText: text })
    .first();
  await expect(span).toBeVisible();
  await span.evaluate((el) => {
    const range = document.createRange();
    range.selectNodeContents(el);
    const sel = window.getSelection()!;
    sel.removeAllRanges();
    sel.addRange(range);
    document.dispatchEvent(new Event("selectionchange"));
  });
}

export const isMobile = (page: Page) =>
  (page.viewportSize()?.width ?? 1440) < 700;

export const test = base;
export { expect };

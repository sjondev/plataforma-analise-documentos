import { readFileSync } from "node:fs";
import { expect, signUpAndLogin, test } from "./helpers";

// Medição opcional com um PDF grande (gerado por carga/pdf-grande/gerar.py). Fica fora do CI:
// PDF_GRANDE=/caminho/relatorio-grande.pdf npx playwright test pdf-grande --project=desktop-chromium
const file = process.env.PDF_GRANDE;

test.skip(!file, "defina PDF_GRANDE para rodar");

test("PDF com mais de 1000 páginas abre direto numa página do fim", async ({
  page,
}) => {
  test.setTimeout(300_000);
  await signUpAndLogin(page);
  const token = (
    (await (await page.request.get("/api/v1/auth/csrf")).json()) as {
      token: string;
    }
  ).token;
  const res = await page.request.post("/api/v1/documents", {
    headers: { "X-XSRF-TOKEN": token },
    multipart: {
      file: {
        name: "relatorio-grande.pdf",
        mimeType: "application/pdf",
        buffer: readFileSync(file!),
      },
    },
    timeout: 120_000,
  });
  expect(res.status()).toBe(201);
  const doc = (await res.json()) as { id: string };
  await expect
    .poll(
      async () =>
        (
          (await (
            await page.request.get(`/api/v1/documents/${doc.id}`)
          ).json()) as {
            status: string;
          }
        ).status,
      { timeout: 240_000, intervals: [2000] },
    )
    .toBe("Ready");

  const target = 1400;
  const started = Date.now();
  await page.goto(`/documentos/${doc.id}?pagina=${target}`);
  await expect(page.locator(`[data-page="${target}"] canvas`)).toBeVisible({
    timeout: 30_000,
  });
  const openMs = Date.now() - started;

  // Rola 30 páginas para a frente, como quem lê.
  const scrollStarted = Date.now();
  for (let i = 1; i <= 30; i++) {
    await page.locator(`[data-page="${target + i}"]`).scrollIntoViewIfNeeded();
  }
  await expect(page.locator(`[data-page="${target + 30}"] canvas`)).toBeVisible(
    {
      timeout: 30_000,
    },
  );
  const scrollMs = Date.now() - scrollStarted;

  const stats = await page.evaluate(() => ({
    canvases: document.querySelectorAll("canvas").length,
    heapMb: Math.round(
      ((performance as unknown as { memory?: { usedJSHeapSize: number } })
        .memory?.usedJSHeapSize ?? 0) / 1048576,
    ),
    fileRequests: performance
      .getEntriesByType("resource")
      .filter((e) => e.name.includes("/file")).length,
    pdfBytes: performance
      .getEntriesByType("resource")
      .filter((e) => e.name.includes("/file"))
      .reduce(
        (sum, e) => sum + (e as PerformanceResourceTiming).transferSize,
        0,
      ),
  }));
  console.log(
    JSON.stringify({
      openMs,
      scrollMs,
      ...stats,
      pdfKb: Math.round(stats.pdfBytes / 1024),
    }),
  );
});

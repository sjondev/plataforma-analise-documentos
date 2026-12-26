import { expect, signUpAndLogin, test } from "./helpers";
import { fileURLToPath } from "node:url";

const pdf = fileURLToPath(
  new URL(
    "../../eval/documentos/relatorio-de-vendas-2024.pdf",
    import.meta.url,
  ),
);

test("modo sigiloso pede o termo, grava o aceite e abre o PDF sem enviar ao servidor", async ({
  page,
}) => {
  await signUpAndLogin(page);

  // Nada do arquivo pode ir para a API: anota toda requisição que não seja GET.
  const sent: string[] = [];
  let largestBody = 0;
  page.on("request", (r) => {
    if (r.method() === "GET") return;
    sent.push(`${r.method()} ${new URL(r.url()).pathname}`);
    largestBody = Math.max(largestBody, r.postDataBuffer()?.length ?? 0);
  });

  await page.goto("/biblioteca");
  await page.getByRole("button", { name: "Modo sigiloso" }).click();
  const dialog = page.getByRole("dialog", { name: "Termo do modo sigiloso" });
  await expect(dialog).toBeVisible();
  await expect(dialog.getByText(/não é enviado ao servidor/)).toBeVisible();
  await dialog.getByRole("button", { name: "Li e aceito" }).click();
  await expect(dialog).toBeHidden();
  await expect(
    page.getByText(/Você aceitou o termo \(versão 1\)/),
  ).toBeVisible();

  // O aceite ficou na conta: ao voltar, não pergunta de novo.
  await page.reload();
  await expect(
    page.getByRole("button", { name: "Escolher PDF do aparelho" }),
  ).toBeVisible();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  const term = await page.request.get(
    "/api/v1/account/terms/confidential-mode",
  );
  expect((await term.json()).needsAcceptance).toBe(false);

  await page.getByLabel("Escolher PDF do aparelho").setInputFiles(pdf);
  await expect(page.getByText("Sigiloso", { exact: true })).toBeVisible();
  await expect(page.locator('[data-page="1"] canvas')).toBeVisible({
    timeout: 20_000,
  });
  await expect(
    page
      .locator('[data-page="1"] span')
      .filter({ hasText: "Relatório de Vendas 2024" })
      .first(),
  ).toBeAttached();
  await expect(page.getByText(/de \d+$/)).toBeVisible();

  // Só o aceite do termo foi enviado; o PDF não.
  // (a conexão de tempo real da biblioteca também faz POST, sem conteúdo de documento.)
  expect(
    sent.filter((s) => s.startsWith("POST /api/v1/account/terms")),
  ).toHaveLength(1);
  expect(
    sent.filter(
      (s) =>
        !s.startsWith("POST /api/v1/account/terms") &&
        !s.startsWith("POST /api/hubs/"),
    ),
  ).toEqual([]);
  expect(largestBody).toBeLessThan(1024);

  // Fechar descarta o documento.
  await page.getByRole("button", { name: "Fechar o documento" }).click();
  await expect(
    page.getByRole("button", { name: "Escolher PDF do aparelho" }),
  ).toBeVisible();
});

import { docsDir, expect, signUpAndLogin, test, uploadPdf } from "./helpers";

test("enviar PDF pela interface e acompanhar até ficar pronto", async ({
  page,
}) => {
  await signUpAndLogin(page);
  await page.goto("/biblioteca");
  await page
    .locator('input[type="file"]')
    .first()
    .setInputFiles(docsDir + "politica-de-ferias.pdf");
  const row = page.locator("article").filter({ hasText: "politica-de-ferias" });
  await expect(row).toBeVisible();
  // O processamento termina sem recarregar a página (SignalR): a linha passa a mostrar o número de páginas.
  await expect(row).toContainText("4 páginas", { timeout: 60_000 });
});

test("buscar dentro do conteúdo e abrir a página encontrada", async ({
  page,
}) => {
  await signUpAndLogin(page);
  const doc = await uploadPdf(page, "relatorio-de-vendas-2024.pdf");
  await page.goto("/biblioteca?q=Nordeste");
  const hits = page.getByRole("region", {
    name: "Trechos encontrados no texto",
  });
  await expect(hits).toContainText("Nordeste");
  await hits.getByRole("link").first().click();
  await expect(page).toHaveURL(new RegExp(`/documentos/${doc.id}`));
  await expect(page.locator('[data-page="1"]')).toBeVisible();
});

test("criar categoria, aplicar a um documento e filtrar a biblioteca", async ({
  page,
}) => {
  await signUpAndLogin(page);
  await uploadPdf(page, "relatorio-de-vendas-2024.pdf");
  await uploadPdf(page, "politica-de-ferias.pdf");
  await page.goto("/biblioteca");
  await expect(page.locator("article")).toHaveCount(2);

  await page.getByRole("button", { name: "Nova categoria" }).click();
  await page.getByLabel("Nova categoria").fill("Vendas");
  await page.getByRole("button", { name: "Criar categoria" }).click();
  await page.keyboard.press("Escape");

  await page
    .getByRole("button", { name: /Ações para relatorio-de-vendas-2024/ })
    .first()
    .click();
  await page.getByRole("menuitem", { name: "Categoria" }).click();
  await page
    .getByRole("combobox", { name: "Categoria" })
    .selectOption({ label: "Vendas" });
  await page.getByRole("button", { name: "Salvar" }).click();

  await page
    .getByRole("button", { name: /^Vendas/ })
    .first()
    .click();
  await expect(page.locator("article")).toHaveCount(1);
  await expect(page.locator("article")).toContainText(
    "relatorio-de-vendas-2024",
  );
});

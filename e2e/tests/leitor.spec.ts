import {
  expect,
  isMobile,
  selectText,
  signUpAndLogin,
  test,
  uploadPdf,
} from "./helpers";

test("destacar um trecho e anotar a página, e continuar lá depois de recarregar", async ({
  page,
}) => {
  await signUpAndLogin(page);
  const doc = await uploadPdf(page, "relatorio-de-vendas-2024.pdf");
  await page.goto(`/documentos/${doc.id}`);

  await selectText(page, 1, "Relatório de Vendas 2024");
  await page.getByRole("button", { name: "Destacar em amarelo" }).click();
  const overlay = page.locator('[data-page="1"] [aria-hidden="true"] span');
  await expect(overlay.first()).toBeVisible();

  await page
    .getByRole("button", { name: "Destaques e anotações" })
    .first()
    .click();
  await expect(page.getByText("Relatório de Vendas 2024").last()).toBeVisible();
  await page.getByRole("button", { name: /Anotar a página/ }).click();
  await page
    .getByRole("textbox", { name: "Anotação" })
    .fill("Conferir o crescimento do Nordeste");
  await page.getByRole("button", { name: "Salvar" }).click();
  await expect(
    page.getByText("Conferir o crescimento do Nordeste"),
  ).toBeVisible();

  await page.reload();
  await expect(overlay.first()).toBeVisible();
  await page.goto(`/documentos/${doc.id}?painel=notas`);
  await expect(
    page.getByText("Conferir o crescimento do Nordeste"),
  ).toBeVisible();
});

test("marcador salvo continua lá depois de recarregar", async ({ page }) => {
  await signUpAndLogin(page);
  const doc = await uploadPdf(page, "politica-de-ferias.pdf");
  await page.goto(`/documentos/${doc.id}`);
  await expect(page.locator('[data-page="1"]')).toBeVisible();
  if (isMobile(page))
    await expect(page.getByRole("tab", { name: "PDF" })).toBeVisible();
  await page.getByRole("button", { name: "Marcadores" }).first().click();
  await page.getByLabel("Nome do marcador (opcional)").fill("Regras de férias");
  await page.getByRole("button", { name: "Marcar", exact: true }).click();
  await expect(page.getByText("Regras de férias")).toBeVisible();
  await page.reload();
  await page.getByRole("button", { name: "Marcadores" }).first().click();
  await expect(page.getByText("Regras de férias")).toBeVisible();
});

test("link com ?pagina=N abre direto naquela página", async ({ page }) => {
  await signUpAndLogin(page);
  const doc = await uploadPdf(page, "politica-de-ferias.pdf");
  await page.goto(`/documentos/${doc.id}?pagina=3`);
  await expect(page.getByLabel(/^Página 3 de 4/)).toBeVisible();
  await expect(page.locator('[data-page="3"] canvas')).toBeInViewport();
});

test("página digitalizada: o texto do OCR pode ser selecionado e destacado", async ({
  page,
}) => {
  await signUpAndLogin(page);
  const doc = await uploadPdf(page, "oficio-digitalizado.pdf");
  await page.goto(`/documentos/${doc.id}`);

  // A camada de texto vem das posições do OCR (a página é só imagem).
  await expect(
    page.locator('[data-page="1"] [data-source="ocr"]'),
  ).toBeAttached({ timeout: 30_000 });
  await selectText(page, 1, "fornecimento");
  await page.getByRole("button", { name: "Destacar em amarelo" }).click();
  const overlay = page.locator('[data-page="1"] [aria-hidden="true"] span');
  await expect(overlay.first()).toBeVisible();

  await page.reload();
  await expect(overlay.first()).toBeVisible();
  await page.goto(`/documentos/${doc.id}?painel=notas`);
  await expect(page.getByText("fornecimento").last()).toBeVisible();
});

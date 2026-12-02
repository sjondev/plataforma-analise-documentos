import { expect, signUpAndLogin, test, uploadPdf } from "./helpers";

test("documento guardado no aparelho abre sem internet e some ao sair da conta", async ({
  page,
  context,
}) => {
  await signUpAndLogin(page);
  const doc = await uploadPdf(page, "relatorio-de-vendas-2024.pdf");
  await page.goto(`/documentos/${doc.id}`);
  // O service worker precisa estar no controle para o app abrir sem internet.
  await page.evaluate(async () => {
    await navigator.serviceWorker.ready;
  });
  await page.reload();
  await expect
    .poll(() => page.evaluate(() => !!navigator.serviceWorker.controller))
    .toBe(true);

  await page.getByRole("button", { name: /Ações para/ }).click();
  await page.getByRole("menuitem", { name: "Guardar no aparelho" }).click();
  await expect(page.getByText(/está guardado neste aparelho/)).toBeVisible({
    timeout: 30_000,
  });
  await page.getByRole("button", { name: "Fechar" }).last().click();

  await context.setOffline(true);
  await page.goto(`/documentos/${doc.id}`);
  await expect(page.getByText(/Você está sem internet/)).toBeVisible();
  await expect(page.locator('[data-page="1"] canvas')).toBeVisible({
    timeout: 20_000,
  });
  await expect(
    page
      .locator('[data-page="1"] span')
      .filter({ hasText: "Relatório de Vendas 2024" })
      .first(),
  ).toBeAttached();

  // A lista do que está guardado aparece mesmo sem conexão.
  await page.goto("/conta");
  await expect(
    page.getByRole("link", { name: /relatorio-de-vendas-2024/ }),
  ).toBeVisible();

  await context.setOffline(false);
  await page.reload();
  await page.getByRole("button", { name: "Sair da conta" }).click();
  await expect(page).toHaveURL(/\/entrar/);
  await expect
    .poll(() =>
      page.evaluate(async () =>
        (await caches.keys()).includes("documentos-offline-v1"),
      ),
    )
    .toBe(false);
});

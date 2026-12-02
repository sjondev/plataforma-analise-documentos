import { expect, signUpAndLogin, test, uploadPdf } from "./helpers";

test("documento guardado no aparelho abre sem internet e some ao sair da conta", async ({
  page,
  context,
  browserName,
}) => {
  // Sem internet, o Chromium abre o endereço pelo service worker. No WebKit do Playwright, qualquer navegação com
  // setOffline falha antes de chegar ao service worker ("WebKit encountered an internal error"), então ali a troca de
  // tela é feita dentro do app já aberto, como quando a conexão cai com o app em uso.
  const open = async (path: string) => {
    if (browserName === "chromium") {
      await page.goto(path);
      return;
    }
    await page.evaluate((to) => {
      history.pushState({}, "", to);
      dispatchEvent(new PopStateEvent("popstate"));
    }, path);
  };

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

  await page.goto("/biblioteca");
  await context.setOffline(true);
  await open(`/documentos/${doc.id}`);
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
  await open("/conta");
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

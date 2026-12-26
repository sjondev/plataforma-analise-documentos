import { expect, signUpAndLogin, test, uploadPdf } from "./helpers";

test("criar flashcard, revisar e ver no início e no histórico", async ({
  page,
}) => {
  await signUpAndLogin(page, "Carla");
  const doc = await uploadPdf(page, "relatorio-de-vendas-2024.pdf");
  await page.goto(`/documentos/${doc.id}?assistente=1&aba=estudo`);

  await page.getByRole("button", { name: "Novo" }).click();
  await page.getByLabel("Pergunta").fill("De onde veio o crescimento de 2024?");
  await page.getByLabel("Resposta").fill("Principalmente do Nordeste.");
  await page.getByLabel("Página (opcional)").fill("1");
  await page.getByRole("button", { name: "Salvar" }).click();

  await page.getByRole("button", { name: "Revisar", exact: true }).click();
  await expect(
    page.getByText("De onde veio o crescimento de 2024?").first(),
  ).toBeVisible();
  await page.getByRole("button", { name: "Mostrar resposta" }).click();
  await expect(
    page.getByText("Principalmente do Nordeste.").first(),
  ).toBeVisible();
  await page.getByRole("button", { name: "Bom" }).click();
  await expect(page.getByText("Revisão concluída")).toBeVisible();

  await page.goto("/");
  await expect(page.getByText("Continuar de onde parei")).toBeVisible();
  await expect(page.getByText("1 flashcard revisado").first()).toBeVisible();

  await page.goto("/estudar");
  await expect(
    page.getByText("Nenhum flashcard para revisar agora"),
  ).toBeVisible();
  await expect(page.getByText("1 flashcard revisado").first()).toBeVisible();
});

test("sem chave de IA, a geração explica o que falta e não finge funcionar", async ({
  page,
}) => {
  await signUpAndLogin(page);
  const status = (await (
    await page.request.get("/api/v1/ai/status")
  ).json()) as { configured: boolean };
  test.skip(status.configured, "Este ambiente tem chave de IA configurada.");
  const doc = await uploadPdf(page, "politica-de-ferias.pdf");
  await page.goto(`/documentos/${doc.id}?assistente=1&aba=estudo`);
  await expect(page.getByText(/Falta a chave/).first()).toBeVisible();
  await expect(
    page.getByRole("button", { name: "Gerar flashcards" }),
  ).toBeDisabled();
});

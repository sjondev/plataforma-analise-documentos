import { expect, password, signUpAndLogin, test, uploadPdf } from "./helpers";

test("baixar meus dados gera um ZIP com a conta e os documentos", async ({
  page,
}) => {
  await signUpAndLogin(page, "Carla");
  await uploadPdf(page, "politica-de-ferias.pdf");
  await page.goto("/conta");
  const download = page.waitForEvent("download");
  await page.getByRole("button", { name: "Baixar meus dados" }).click();
  const file = await download;
  expect(file.suggestedFilename()).toMatch(/\.zip$/);
});

test("excluir conta pede a senha, apaga tudo e encerra a sessão", async ({
  page,
}) => {
  const { email } = await signUpAndLogin(page, "Davi");
  await uploadPdf(page, "politica-de-ferias.pdf");
  await page.goto("/conta");
  await page.getByRole("button", { name: "Excluir conta" }).click();
  const dialog = page.getByRole("dialog", { name: "Excluir conta" });

  // Senha errada não apaga nada.
  await dialog
    .getByLabel("Digite sua senha para confirmar")
    .fill("senha-errada");
  await dialog.getByRole("button", { name: "Excluir definitivamente" }).click();
  await expect(dialog.getByText("Senha incorreta.")).toBeVisible();

  await dialog.getByLabel("Digite sua senha para confirmar").fill(password);
  await dialog.getByRole("button", { name: "Excluir definitivamente" }).click();
  await expect(page).toHaveURL(/\/entrar/);
  await expect(
    page.getByText("Sua conta e todos os seus dados foram excluídos."),
  ).toBeVisible();

  // A conta não existe mais: o login falha.
  await page.getByLabel("E-mail").fill(email);
  await page.getByLabel("Senha", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Entrar", exact: true }).click();
  await expect(page).toHaveURL(/\/entrar/);
  await expect(page.getByRole("alert")).toBeVisible();
});

test("termos e política de privacidade abrem a partir do cadastro", async ({
  page,
}) => {
  await page.goto("/criar-conta");
  await page.getByRole("link", { name: "política de privacidade" }).click();
  await expect(
    page.getByRole("heading", { name: "Política de privacidade" }),
  ).toBeVisible();
  await expect(
    page.getByText("Registro de atividades: 180 dias."),
  ).toBeVisible();
  await page.getByRole("link", { name: "Termos de uso" }).click();
  await expect(
    page.getByRole("heading", { name: "Termos de uso" }),
  ).toBeVisible();
});

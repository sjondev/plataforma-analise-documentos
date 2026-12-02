import {
  confirmationLink,
  expect,
  password,
  test,
  uniqueEmail,
} from "./helpers";

test("cadastro, confirmação de e-mail, entrar e sair pela interface", async ({
  page,
}) => {
  const email = uniqueEmail("conta");
  await page.goto("/criar-conta");
  await page.getByLabel("Nome").fill("Bruno");
  await page.getByLabel("E-mail").fill(email);
  await page.getByLabel("Senha", { exact: true }).fill(password);
  await page.getByRole("button", { name: /criar conta/i }).click();
  await expect(page.getByText("Confira seu e-mail")).toBeVisible();

  // Sem confirmar, não entra.
  await page.goto("/entrar");
  await page.getByLabel("E-mail").fill(email);
  await page.getByLabel("Senha", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Entrar", exact: true }).click();
  await expect(page.getByText(/Confirme seu e-mail/)).toBeVisible();
  await expect(page).toHaveURL(/\/entrar/);

  const link = await confirmationLink(email);
  await page.goto(link.pathname + link.search);
  await expect(page.getByText("E-mail confirmado")).toBeVisible();

  await page.goto("/entrar");
  await page.getByLabel("E-mail").fill(email);
  await page.getByLabel("Senha", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Entrar", exact: true }).click();
  await expect(page.getByRole("heading", { name: /Olá, Bruno/ })).toBeVisible();

  await page.goto("/conta");
  await page.getByRole("button", { name: "Sair da conta" }).click();
  await expect(page).toHaveURL(/\/entrar/);
  // A sessão acabou de verdade: voltar para o início pede login de novo.
  await page.goto("/");
  await expect(page).toHaveURL(/\/entrar/);
});

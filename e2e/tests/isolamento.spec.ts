import { expect, signUpAndLogin, test, uploadPdf } from "./helpers";

test("uma pessoa não abre o documento de outra (nem pela URL)", async ({
  browser,
  page,
}) => {
  await signUpAndLogin(page, "Dona");
  const doc = await uploadPdf(page, "contrato-com-instrucoes-maliciosas.pdf");

  const other = await browser.newContext();
  const intruder = await other.newPage();
  await signUpAndLogin(intruder, "Outra");
  await intruder.goto(`/documentos/${doc.id}`);
  await expect(intruder.getByText("Documento não encontrado")).toBeVisible();
  for (const path of [
    `/api/v1/documents/${doc.id}`,
    `/api/v1/documents/${doc.id}/file`,
    `/api/v1/documents/${doc.id}/highlights`,
  ]) {
    expect((await intruder.request.get(path)).status(), path).toBe(404);
  }
  await intruder.goto("/biblioteca");
  await expect(intruder.locator("article")).toHaveCount(0);
  await other.close();
});

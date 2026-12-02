import { expect, test } from "./helpers";

test("app instalável: manifest, ícones e ícone da tela inicial do iPhone", async ({
  page,
  request,
}) => {
  await page.goto("/entrar");
  const manifestHref = await page
    .locator('link[rel="manifest"]')
    .getAttribute("href");
  expect(manifestHref).toBeTruthy();
  const manifest = (await (await request.get(manifestHref!)).json()) as {
    name: string;
    display: string;
    icons: { src: string }[];
  };
  expect(manifest.display).toBe("standalone");
  expect(manifest.icons.length).toBeGreaterThan(0);
  for (const icon of manifest.icons)
    expect((await request.get(icon.src)).ok(), icon.src).toBeTruthy();
  const apple = await page
    .locator('link[rel="apple-touch-icon"]')
    .getAttribute("href");
  expect((await request.get(apple!)).ok()).toBeTruthy();
  await expect(page.locator('meta[name="viewport"]')).toHaveAttribute(
    "content",
    /viewport-fit=cover/,
  );
});

test("cabeçalhos de segurança no app e na API", async ({ request }) => {
  const web = await request.get("/entrar");
  expect(web.headers()["content-security-policy"]).toBeTruthy();
  expect(web.headers()["x-content-type-options"]).toBe("nosniff");
  const api = await request.get("/api/v1/auth/me");
  expect(api.status()).toBe(401);
});

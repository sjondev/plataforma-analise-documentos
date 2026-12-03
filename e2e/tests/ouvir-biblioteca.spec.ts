import { expect, signUpAndLogin, test, uploadPdf } from "./helpers";

/**
 * Troca a voz do navegador por uma falsa, que só anota o que leria e termina cada frase em 150 ms (o PDF do teste tem
 * 13 frases: dá tempo de pausar antes do fim).
 */
async function fakeSpeech(page: import("@playwright/test").Page) {
  await page.addInitScript(() => {
    const spoken: string[] = [];
    (window as unknown as { spoken: string[] }).spoken = spoken;
    let timer: ReturnType<typeof setTimeout> | undefined;
    // Troca os métodos no protótipo: a propriedade window.speechSynthesis não pode ser redefinida no Chromium.
    // Navegadores de teste sem voz nenhuma (WebKit no Linux) ganham um speechSynthesis vazio.
    const w = window as unknown as Record<string, unknown>;
    if (typeof w.SpeechSynthesisUtterance === "undefined")
      w.SpeechSynthesisUtterance = class {
        lang = "";
        rate = 1;
        voice: unknown = null;
        onend: ((e: Event) => void) | null = null;
        onerror: ((e: Event) => void) | null = null;
        constructor(public text: string) {}
      };
    if (typeof w.SpeechSynthesis === "undefined") {
      w.SpeechSynthesis = class {
        addEventListener() {}
        removeEventListener() {}
      };
      w.speechSynthesis = new (w.SpeechSynthesis as new () => object)();
    }
    const proto = (w.SpeechSynthesis as { prototype: object })
      .prototype as unknown as Record<string, unknown>;
    // Sem vozes na lista: o leitor usa a voz padrão (um objeto falso não pode ir em utterance.voice).
    proto.getVoices = () => [];
    proto.cancel = () => clearTimeout(timer);
    proto.speak = (u: SpeechSynthesisUtterance) => {
      if (!u.text) return;
      spoken.push(u.text);
      timer = setTimeout(
        () => u.onend?.(new Event("end") as SpeechSynthesisEvent),
        150,
      );
    };
  });
}

test("ouvir um PDF direto da biblioteca, sem abrir, e continuar de onde parou", async ({
  page,
}) => {
  await fakeSpeech(page);
  await signUpAndLogin(page);
  const doc = await uploadPdf(page, "politica-de-ferias.pdf");
  await page.goto("/biblioteca");

  await page.getByRole("button", { name: `Ouvir ${doc.title}` }).click();
  const dock = page.getByRole("complementary", {
    name: `Ouvindo ${doc.title}`,
  });
  await expect(dock).toBeVisible();
  await expect(page).toHaveURL(/\/biblioteca/);
  await expect
    .poll(() =>
      page.evaluate(
        () => (window as unknown as { spoken: string[] }).spoken.length,
      ),
    )
    .toBeGreaterThan(3);
  const first = await page.evaluate(
    () => (window as unknown as { spoken: string[] }).spoken[0],
  );
  expect(first).toMatch(/f[ée]rias/i);

  await dock.getByRole("button", { name: "Pausar" }).click();
  await expect(
    dock.getByRole("button", { name: "Ouvir", exact: true }),
  ).toBeVisible();

  // A posição foi salva no progresso: abrir de novo continua dali, não do começo. A pausa pode cair na primeira
  // frase de uma página (frase 0 da página 3, por exemplo), então "depois do começo" é página > 1 ou frase > 0.
  await expect
    .poll(async () => {
      const p = (await (
        await page.request.get(`/api/v1/documents/${doc.id}/progress`)
      ).json()) as {
        currentPage: number;
        listeningSentence: number | null;
      };
      return p.currentPage > 1 || (p.listeningSentence ?? 0) > 0;
    })
    .toBe(true);
  await dock.getByRole("button", { name: "Fechar o ouvir" }).click();
  await expect(dock).toBeHidden();

  await page.reload();
  await page.getByRole("button", { name: `Ouvir ${doc.title}` }).click();
  await expect
    .poll(() =>
      page.evaluate(
        () => (window as unknown as { spoken: string[] }).spoken[0] ?? "",
      ),
    )
    .not.toBe("");
  expect(
    await page.evaluate(
      () => (window as unknown as { spoken: string[] }).spoken[0],
    ),
  ).not.toBe(first);

  // "Voltar ao início" recomeça da primeira frase do documento. A leitura continua enquanto o clique acontece (uma
  // frase seguinte pode entrar na lista antes), então basta a primeira frase aparecer depois do clique.
  await page.evaluate(
    () => ((window as unknown as { spoken: string[] }).spoken.length = 0),
  );
  await page.getByRole("button", { name: "Voltar ao início" }).click();
  await expect
    .poll(() =>
      page.evaluate(
        (text) =>
          (window as unknown as { spoken: string[] }).spoken.includes(text),
        first,
      ),
    )
    .toBe(true);
});

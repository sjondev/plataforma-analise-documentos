import type { PDFDocumentProxy } from 'pdfjs-dist';

interface TextItemLike {
  str?: string;
  hasEOL?: boolean;
}

/** Junta os pedaços de texto do pdf.js numa página de texto, com quebra de linha onde o PDF tem. */
export function joinTextItems(items: readonly TextItemLike[]): string {
  let text = '';
  for (const item of items) {
    if (typeof item.str !== 'string') continue;
    text += item.str;
    if (item.hasEOL) text += '\n';
  }
  return text.replace(/[ \t]+\n/g, '\n').trim();
}

/**
 * Texto das páginas lido no próprio aparelho, com o pdf.js (modo sigiloso: nada vai para o servidor).
 * Páginas digitalizadas (só imagem) não têm texto: o "Ouvir" pula essas páginas.
 */
export function localPageText(pdf: PDFDocumentProxy) {
  return async (from: number, to: number) => {
    const pages: { number: number; text: string | null }[] = [];
    for (let number = from; number <= Math.min(to, pdf.numPages); number++) {
      const page = await pdf.getPage(number);
      const content = await page.getTextContent();
      pages.push({ number, text: joinTextItems(content.items as TextItemLike[]) || null });
    }
    return pages;
  };
}

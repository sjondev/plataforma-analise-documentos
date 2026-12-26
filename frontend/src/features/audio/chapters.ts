import type { PDFDocumentProxy } from 'pdfjs-dist';

export interface Chapter {
  title: string;
  pageStart: number;
  pageEnd: number;
}

interface OutlineItem {
  title: string;
  dest: string | unknown[] | null;
}

/**
 * Capítulos a partir do sumário (marcadores) do PDF: só o primeiro nível, cada um indo da sua página até a página
 * antes do próximo. PDF sem sumário devolve lista vazia (a pessoa escolhe por intervalo de páginas).
 */
export async function chaptersOf(pdf: PDFDocumentProxy): Promise<Chapter[]> {
  let outline: OutlineItem[] | null;
  try {
    outline = (await pdf.getOutline()) as OutlineItem[] | null;
  } catch {
    return [];
  }
  if (!outline?.length) return [];

  const starts: { title: string; page: number }[] = [];
  for (const item of outline) {
    const page = await pageOf(pdf, item.dest);
    if (page !== null && item.title.trim()) starts.push({ title: item.title.trim(), page });
  }
  return buildChapters(starts, pdf.numPages);
}

/** Ordena, tira repetidos e calcula onde cada capítulo termina. */
export function buildChapters(starts: { title: string; page: number }[], pageCount: number): Chapter[] {
  const sorted = [...starts].filter((s) => s.page >= 1 && s.page <= pageCount).sort((a, b) => a.page - b.page);
  const unique = sorted.filter((s, i) => i === 0 || s.page !== sorted[i - 1]!.page);
  return unique.map((s, i) => ({
    title: s.title,
    pageStart: s.page,
    pageEnd: i + 1 < unique.length ? Math.max(s.page, unique[i + 1]!.page - 1) : pageCount,
  }));
}

async function pageOf(pdf: PDFDocumentProxy, dest: OutlineItem['dest']): Promise<number | null> {
  try {
    const explicit = typeof dest === 'string' ? await pdf.getDestination(dest) : dest;
    if (!Array.isArray(explicit) || explicit.length === 0) return null;
    const ref = explicit[0];
    const index = typeof ref === 'number' ? ref : await pdf.getPageIndex(ref as Parameters<PDFDocumentProxy['getPageIndex']>[0]);
    return index + 1;
  } catch {
    return null;
  }
}

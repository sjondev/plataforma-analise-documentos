import type { HighlightRect } from '../study/api';

export interface TextSelection {
  page: number;
  rects: HighlightRect[];
  quote: string;
}

const MAX_RECTS = 100;

/**
 * Converte a seleção do navegador em um trecho de UMA página, com retângulos relativos à página (0 a 1).
 * Seleções que atravessam páginas ou ficam fora do PDF são ignoradas (null).
 */
export function selectionOnPage(selection: Selection | null, container: HTMLElement): TextSelection | null {
  if (!selection || selection.isCollapsed || selection.rangeCount === 0) return null;
  const range = selection.getRangeAt(0);
  const startPage = pageOf(range.startContainer, container);
  const endPage = pageOf(range.endContainer, container);
  if (!startPage || startPage !== endPage) return null;
  const quote = selection.toString().replace(/\s+/g, ' ').trim();
  if (!quote) return null;
  const bounds = startPage.getBoundingClientRect();
  if (bounds.width === 0 || bounds.height === 0) return null;
  const raw = Array.from(range.getClientRects())
    .filter((r) => r.width > 1 && r.height > 1)
    .map((r) =>
      clampRect({
        x: (r.left - bounds.left) / bounds.width,
        y: (r.top - bounds.top) / bounds.height,
        w: r.width / bounds.width,
        h: r.height / bounds.height,
      }),
    )
    .filter((r): r is HighlightRect => r !== null);
  const rects = mergeLines(raw).slice(0, MAX_RECTS);
  if (rects.length === 0) return null;
  return { page: Number(startPage.dataset.page), rects, quote: quote.slice(0, 2000) };
}

function pageOf(node: Node, container: HTMLElement): HTMLElement | null {
  const element = node instanceof HTMLElement ? node : node.parentElement;
  const page = element?.closest<HTMLElement>('[data-page]') ?? null;
  return page && container.contains(page) ? page : null;
}

const round = (n: number) => Math.round(n * 100000) / 100000;

function clampRect(r: HighlightRect): HighlightRect | null {
  const x = Math.max(0, Math.min(1, r.x));
  const y = Math.max(0, Math.min(1, r.y));
  const w = Math.min(1 - x, r.w - (x - r.x));
  const h = Math.min(1 - y, r.h - (y - r.y));
  if (w <= 0 || h <= 0) return null;
  return { x: round(x), y: round(y), w: round(w), h: round(h) };
}

/** Junta os pedaços da mesma linha (o pdf.js cria um elemento por trecho de texto). */
export function mergeLines(rects: HighlightRect[]): HighlightRect[] {
  const sorted = [...rects].sort((a, b) => a.y - b.y || a.x - b.x);
  const lines: HighlightRect[] = [];
  for (const r of sorted) {
    const last = lines[lines.length - 1];
    const sameLine = last && Math.abs(last.y + last.h / 2 - (r.y + r.h / 2)) < Math.min(last.h, r.h) / 2;
    if (last && sameLine && r.x <= last.x + last.w + 0.02) {
      const right = Math.max(last.x + last.w, r.x + r.w);
      const top = Math.min(last.y, r.y);
      const bottom = Math.max(last.y + last.h, r.y + r.h);
      last.x = Math.min(last.x, r.x);
      last.w = round(right - last.x);
      last.y = top;
      last.h = round(bottom - top);
    } else {
      lines.push({ ...r });
    }
  }
  return lines;
}

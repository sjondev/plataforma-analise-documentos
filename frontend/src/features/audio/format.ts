/** "1 h 05 min", "12 min", "45 s". */
export function formatDuration(seconds: number) {
  const total = Math.max(0, Math.round(seconds));
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  if (h > 0) return `${h} h ${String(m).padStart(2, '0')} min`;
  if (m > 0) return `${m} min`;
  return `${total} s`;
}

/** Descrição curta do que o áudio cobre. */
export function audioLabel(a: { title?: string | null; pageStart: number; pageEnd: number }, pageCount: number) {
  if (a.title) return a.title;
  if (a.pageStart === 1 && a.pageEnd >= pageCount) return 'Documento inteiro';
  return a.pageStart === a.pageEnd ? `Página ${a.pageStart}` : `Páginas ${a.pageStart} a ${a.pageEnd}`;
}

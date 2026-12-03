import type { HighlightColor } from './api';

/** Cores dos destaques: translúcidas para o texto do PDF continuar legível por baixo. */
export const HIGHLIGHT_COLORS: { id: HighlightColor; label: string; fill: string; solid: string }[] = [
  { id: 'yellow', label: 'Amarelo', fill: 'rgb(255 214 0 / 0.38)', solid: '#f5c400' },
  { id: 'green', label: 'Verde', fill: 'rgb(60 200 110 / 0.32)', solid: '#2fae62' },
  { id: 'blue', label: 'Azul', fill: 'rgb(70 140 255 / 0.30)', solid: '#3d7ef5' },
  { id: 'pink', label: 'Rosa', fill: 'rgb(255 90 170 / 0.30)', solid: '#e8509b' },
];

export const highlightFill = (color: string) => HIGHLIGHT_COLORS.find((c) => c.id === color)?.fill ?? HIGHLIGHT_COLORS[0].fill;
export const highlightSolid = (color: string) => HIGHLIGHT_COLORS.find((c) => c.id === color)?.solid ?? HIGHLIGHT_COLORS[0].solid;

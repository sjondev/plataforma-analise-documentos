import type { CategoryColor } from './api';

/** Cores das categorias (contraste ok nos temas claro e escuro: só o ponto é colorido). */
export const CATEGORY_COLORS: { id: CategoryColor; label: string; value: string }[] = [
  { id: 'gray', label: 'Cinza', value: '#8a909c' },
  { id: 'blue', label: 'Azul', value: '#3d7ef5' },
  { id: 'green', label: 'Verde', value: '#2fae62' },
  { id: 'yellow', label: 'Amarelo', value: '#e0b000' },
  { id: 'orange', label: 'Laranja', value: '#f08a24' },
  { id: 'red', label: 'Vermelho', value: '#e5484d' },
  { id: 'purple', label: 'Roxo', value: '#8e5cf0' },
  { id: 'pink', label: 'Rosa', value: '#e8509b' },
];

export const categoryColor = (color: string) => CATEGORY_COLORS.find((c) => c.id === color)?.value ?? '#8a909c';

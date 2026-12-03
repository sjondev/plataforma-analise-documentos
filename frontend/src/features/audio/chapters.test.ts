import { describe, expect, it } from 'vitest';
import { buildChapters } from './chapters';

describe('buildChapters', () => {
  it('cada capítulo vai até a página antes do próximo; o último vai até o fim', () => {
    expect(
      buildChapters(
        [
          { title: 'Introdução', page: 1 },
          { title: 'Métodos', page: 5 },
          { title: 'Resultados', page: 12 },
        ],
        20,
      ),
    ).toEqual([
      { title: 'Introdução', pageStart: 1, pageEnd: 4 },
      { title: 'Métodos', pageStart: 5, pageEnd: 11 },
      { title: 'Resultados', pageStart: 12, pageEnd: 20 },
    ]);
  });

  it('ordena, ignora páginas fora do documento e capítulos repetidos na mesma página', () => {
    expect(
      buildChapters(
        [
          { title: 'B', page: 8 },
          { title: 'A', page: 2 },
          { title: 'A2', page: 2 },
          { title: 'Fora', page: 99 },
        ],
        10,
      ),
    ).toEqual([
      { title: 'A', pageStart: 2, pageEnd: 7 },
      { title: 'B', pageStart: 8, pageEnd: 10 },
    ]);
  });
});

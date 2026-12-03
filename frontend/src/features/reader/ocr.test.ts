import { describe, expect, it } from 'vitest';
import { renderOcrLayer } from './ocrLayer';

describe('camada de texto do OCR', () => {
  it('põe cada palavra na posição reconhecida, com espaço entre palavras e quebra entre linhas', () => {
    const element = document.createElement('div');
    renderOcrLayer(element, [
      {
        y: 0.1,
        h: 0.02,
        words: [
          { text: 'Contrato', x: 0.1, w: 0.2 },
          { text: 'social', x: 0.32, w: 0.1 },
        ],
      },
      { y: 0.2, h: 0.02, words: [{ text: 'Fim', x: 0.1, w: 0.05 }] },
    ]);

    const spans = Array.from(element.querySelectorAll('span'));
    expect(spans.map((s) => s.textContent)).toEqual(['Contrato ', 'social', 'Fim']);
    expect(spans[1].style.left).toBe('32%');
    expect(spans[2].style.top).toBe('20%');
    expect(element.querySelectorAll('br')).toHaveLength(2);
    expect(element.textContent).toBe('Contrato socialFim');
    expect(element.dataset.source).toBe('ocr');
  });
});

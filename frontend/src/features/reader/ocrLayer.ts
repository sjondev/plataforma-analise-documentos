import type { OcrLine } from '../documents/api';

/**
 * Monta a camada de texto a partir do OCR: uma palavra por elemento, na posição reconhecida (em % da página, acompanha
 * o zoom) e esticada até o começo da próxima palavra, para a seleção cobrir a palavra e o espaço como no pdf.js.
 */
export function renderOcrLayer(element: HTMLElement, lines: OcrLine[]) {
  const height = element.clientHeight;
  const width = element.clientWidth;
  element.replaceChildren();
  element.dataset.source = 'ocr';
  for (const line of lines) {
    line.words.forEach((word, i) => {
      const next = line.words[i + 1];
      const span = document.createElement('span');
      span.textContent = next ? `${word.text} ` : word.text;
      span.style.left = `${word.x * 100}%`;
      span.style.top = `${line.y * 100}%`;
      span.style.fontSize = `${Math.max(1, line.h * height * 0.85)}px`;
      span.style.fontFamily = 'sans-serif';
      element.append(span);
      const target = ((next ? next.x - word.x : word.w) || word.w) * width;
      const natural = span.getBoundingClientRect().width;
      if (natural > 0 && target > 0) span.style.transform = `scaleX(${target / natural})`;
    });
    element.append(document.createElement('br'));
  }
}

import { forwardRef, useEffect, useImperativeHandle, useLayoutEffect, useRef, useState, type CSSProperties } from 'react';
import type { PDFDocumentProxy, RenderTask } from 'pdfjs-dist';
import type { OcrLine } from '../documents/api';
import type { Highlight, HighlightRect } from '../study/api';
import { highlightFill } from '../study/colors';
import { renderOcrLayer } from './ocrLayer';
import { loadPdfJs, MAX_CANVAS_PIXELS } from './pdf';
import { selectionOnPage, type TextSelection } from './selection';
import styles from './PdfViewer.module.css';

export interface PdfViewerHandle {
  goToPage: (page: number, behavior?: ScrollBehavior) => void;
}

interface Size {
  width: number;
  height: number;
}

/**
 * Mostra as páginas em rolagem contínua. Só desenha as páginas perto da tela (e libera as distantes),
 * o que mantém a memória baixa no iPhone mesmo com PDFs grandes.
 */
interface PdfViewerProps {
  pdf: PDFDocumentProxy;
  scale: number;
  onPageChange: (page: number) => void;
  /** Destaques salvos, desenhados por cima do texto. */
  highlights?: Highlight[];
  /** Trecho selecionado no texto do PDF (null quando a seleção some). */
  onSelection?: (selection: TextSelection | null) => void;
  /** Palavras do OCR de uma página digitalizada (sem texto próprio), para montar a camada de texto. */
  loadOcrLayout?: (page: number) => Promise<OcrLine[]>;
}

export const PdfViewer = forwardRef<PdfViewerHandle, PdfViewerProps>(function PdfViewer(
  { pdf, scale, onPageChange, highlights, onSelection, loadOcrLayout },
  ref,
) {
  const [baseSize, setBaseSize] = useState<Size | null>(null);
  const [sizes, setSizes] = useState<Record<number, Size>>({});
  const [near, setNear] = useState<Set<number>>(() => new Set([1, 2]));
  const container = useRef<HTMLDivElement>(null);
  const pageRefs = useRef(new Map<number, HTMLDivElement>());
  const visibility = useRef(new Map<number, number>());
  const onPageChangeRef = useRef(onPageChange);
  onPageChangeRef.current = onPageChange;

  useEffect(() => {
    let alive = true;
    void pdf.getPage(1).then((page) => {
      const viewport = page.getViewport({ scale: 1 });
      if (alive) setBaseSize({ width: viewport.width, height: viewport.height });
    });
    return () => {
      alive = false;
    };
  }, [pdf]);

  // Um pedido de "ir para a página" que chega antes das páginas existirem (o tamanho da página 1 ainda está
  // carregando) fica guardado e é feito assim que elas aparecem. Sem isso, abrir ?pagina=N parava na página 1.
  const pendingPage = useRef<number | null>(null);
  useImperativeHandle(ref, () => ({
    goToPage(page, behavior = 'auto') {
      const element = pageRefs.current.get(page);
      if (element) element.scrollIntoView({ behavior, block: 'start' });
      else pendingPage.current = page;
    },
  }));
  useLayoutEffect(() => {
    if (!baseSize || pendingPage.current === null) return;
    pageRefs.current.get(pendingPage.current)?.scrollIntoView({ block: 'start' });
    pendingPage.current = null;
  }, [baseSize]);

  // Quais páginas estão perto da tela (desenhar) e qual ocupa mais a tela (página atual).
  useEffect(() => {
    if (!baseSize) return;
    const nearObserver = new IntersectionObserver(
      (entries) =>
        setNear((current) => {
          const next = new Set(current);
          for (const entry of entries) {
            const page = Number((entry.target as HTMLElement).dataset.page);
            if (entry.isIntersecting) next.add(page);
            else next.delete(page);
          }
          return next;
        }),
      { rootMargin: '150% 0px' },
    );
    const currentObserver = new IntersectionObserver(
      (entries) => {
        for (const entry of entries) visibility.current.set(Number((entry.target as HTMLElement).dataset.page), entry.intersectionRatio);
        let best = 1;
        let bestRatio = -1;
        for (const [page, ratio] of visibility.current) {
          if (ratio > bestRatio || (ratio === bestRatio && page < best)) {
            best = page;
            bestRatio = ratio;
          }
        }
        if (bestRatio > 0) onPageChangeRef.current(best);
      },
      { threshold: [0, 0.25, 0.5, 0.75, 1] },
    );
    for (const element of pageRefs.current.values()) {
      nearObserver.observe(element);
      currentObserver.observe(element);
    }
    return () => {
      nearObserver.disconnect();
      currentObserver.disconnect();
    };
  }, [baseSize, pdf.numPages]);

  // Seleção de texto (mouse, teclado ou toque): avisa o leitor para oferecer "Destacar".
  const onSelectionRef = useRef(onSelection);
  onSelectionRef.current = onSelection;
  useEffect(() => {
    let timer: ReturnType<typeof setTimeout> | undefined;
    const check = () => {
      clearTimeout(timer);
      timer = setTimeout(() => {
        if (!onSelectionRef.current || !container.current) return;
        onSelectionRef.current(selectionOnPage(window.getSelection(), container.current));
      }, 250);
    };
    document.addEventListener('selectionchange', check);
    return () => {
      clearTimeout(timer);
      document.removeEventListener('selectionchange', check);
    };
  }, []);

  if (!baseSize) return <div className={styles.viewer} ref={container} aria-busy="true" />;

  const byPage = new Map<number, Highlight[]>();
  for (const h of highlights ?? []) {
    if (h.rects.length === 0) continue;
    byPage.set(h.page, [...(byPage.get(h.page) ?? []), h]);
  }

  return (
    <div className={styles.viewer} ref={container}>
      {Array.from({ length: pdf.numPages }, (_, i) => i + 1).map((number) => {
        const size = sizes[number] ?? baseSize;
        return (
          <div
            key={number}
            data-page={number}
            ref={(element) => {
              if (element) pageRefs.current.set(number, element);
              else pageRefs.current.delete(number);
            }}
            className={styles.page}
            style={{ width: size.width * scale, height: size.height * scale, '--scale-factor': scale } as CSSProperties}
            aria-label={`Página ${number}`}
            role="region"
          >
            {near.has(number) ? (
              <>
                <PageCanvas
                  pdf={pdf}
                  number={number}
                  scale={scale}
                  onSize={(s) => setSizes((current) => (current[number] ? current : { ...current, [number]: s }))}
                />
                <HighlightLayer highlights={byPage.get(number)} />
                <PageTextLayer pdf={pdf} number={number} scale={scale} loadOcrLayout={loadOcrLayout} />
              </>
            ) : (
              <span className={styles.placeholder}>{number}</span>
            )}
          </div>
        );
      })}
    </div>
  );
});

/** Destaques da página, em coordenadas relativas (acompanham qualquer zoom). */
function HighlightLayer({ highlights }: { highlights?: Highlight[] }) {
  if (!highlights?.length) return null;
  return (
    <div className={styles.highlights} aria-hidden="true">
      {highlights.flatMap((h) =>
        h.rects.map((r: HighlightRect, i: number) => (
          <span
            key={`${h.id}-${i}`}
            title={h.note ?? undefined}
            style={{
              left: `${r.x * 100}%`,
              top: `${r.y * 100}%`,
              width: `${r.w * 100}%`,
              height: `${r.h * 100}%`,
              background: highlightFill(h.color),
            }}
          />
        )),
      )}
    </div>
  );
}

/**
 * Camada de texto do pdf.js (invisível, por cima do desenho): permite selecionar e copiar o texto
 * e é por ela que os destaques são criados. Página digitalizada (sem texto no PDF) usa as posições
 * das palavras do OCR para montar uma camada igual.
 */
function PageTextLayer({
  pdf,
  number,
  scale,
  loadOcrLayout,
}: {
  pdf: PDFDocumentProxy;
  number: number;
  scale: number;
  loadOcrLayout?: (page: number) => Promise<OcrLine[]>;
}) {
  const layer = useRef<HTMLDivElement>(null);
  const loadRef = useRef(loadOcrLayout);
  loadRef.current = loadOcrLayout;
  useEffect(() => {
    let alive = true;
    let task: { cancel: () => void } | null = null;
    const element = layer.current;
    void (async () => {
      try {
        const [pdfjs, page] = await Promise.all([loadPdfJs(), pdf.getPage(number)]);
        if (!alive || !element) return;
        element.replaceChildren();
        const textLayer = new pdfjs.TextLayer({
          textContentSource: page.streamTextContent(),
          container: element,
          viewport: page.getViewport({ scale }),
        });
        task = textLayer;
        await textLayer.render();
        if (!alive || (element.textContent ?? '').trim() !== '' || !loadRef.current) return;
        const lines = await loadRef.current(number);
        if (alive && lines.length > 0) renderOcrLayer(element, lines);
      } catch {
        // Sem camada de texto a página continua legível; só não dá para selecionar.
      }
    })();
    return () => {
      alive = false;
      task?.cancel();
    };
  }, [pdf, number, scale]);
  return <div ref={layer} className={styles.textLayer} />;
}

/** Desenha uma página num canvas, na resolução da tela (até 2x). Cancela o desenho se sair da tela ou mudar o zoom. */
export function PageCanvas({
  pdf,
  number,
  scale,
  onSize,
  className,
}: {
  pdf: PDFDocumentProxy;
  number: number;
  scale: number;
  onSize?: (size: Size) => void;
  className?: string;
}) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const [failed, setFailed] = useState(false);
  const onSizeRef = useRef(onSize);
  onSizeRef.current = onSize;

  useEffect(() => {
    let task: RenderTask | null = null;
    let alive = true;
    const element = canvas.current;
    void (async () => {
      try {
        const page = await pdf.getPage(number);
        if (!alive || !element) return;
        const natural = page.getViewport({ scale: 1 });
        onSizeRef.current?.({ width: natural.width, height: natural.height });
        const viewport = page.getViewport({ scale });
        let ratio = Math.min(window.devicePixelRatio || 1, 2);
        while (viewport.width * viewport.height * ratio * ratio > MAX_CANVAS_PIXELS && ratio > 0.5) ratio -= 0.25;
        element.width = Math.floor(viewport.width * ratio);
        element.height = Math.floor(viewport.height * ratio);
        element.style.width = `${viewport.width}px`;
        element.style.height = `${viewport.height}px`;
        const context = element.getContext('2d');
        if (!context) return;
        task = page.render({ canvasContext: context, viewport, transform: ratio === 1 ? undefined : [ratio, 0, 0, ratio, 0, 0] });
        await task.promise;
      } catch (error) {
        if (alive && !(error instanceof Error && error.name === 'RenderingCancelledException')) setFailed(true);
      }
    })();
    return () => {
      alive = false;
      task?.cancel();
      // Libera a memória do canvas na hora (o Safari demora a liberar sozinho).
      if (element) {
        element.width = 0;
        element.height = 0;
      }
    };
  }, [pdf, number, scale]);

  if (failed) return <span className={styles.placeholder}>Não foi possível mostrar a página {number}</span>;
  return <canvas ref={canvas} className={className ?? styles.canvas} />;
}

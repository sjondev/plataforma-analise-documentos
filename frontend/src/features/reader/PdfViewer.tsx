import { forwardRef, useEffect, useImperativeHandle, useRef, useState } from 'react';
import type { PDFDocumentProxy, RenderTask } from 'pdfjs-dist';
import { MAX_CANVAS_PIXELS } from './pdf';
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
export const PdfViewer = forwardRef<PdfViewerHandle, { pdf: PDFDocumentProxy; scale: number; onPageChange: (page: number) => void }>(
  function PdfViewer({ pdf, scale, onPageChange }, ref) {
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

    useImperativeHandle(ref, () => ({
      goToPage(page, behavior = 'auto') {
        pageRefs.current.get(page)?.scrollIntoView({ behavior, block: 'start' });
      },
    }));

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

    if (!baseSize) return <div className={styles.viewer} ref={container} aria-busy="true" />;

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
              style={{ width: size.width * scale, height: size.height * scale }}
              aria-label={`Página ${number}`}
              role="img"
            >
              {near.has(number) ? (
                <PageCanvas
                  pdf={pdf}
                  number={number}
                  scale={scale}
                  onSize={(s) => setSizes((current) => (current[number] ? current : { ...current, [number]: s }))}
                />
              ) : (
                <span className={styles.placeholder}>{number}</span>
              )}
            </div>
          );
        })}
      </div>
    );
  },
);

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

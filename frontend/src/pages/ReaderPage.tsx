import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import type { PDFDocumentProxy } from 'pdfjs-dist';
import { Alert } from '../components/Alert';
import { Button } from '../components/Button';
import { EmptyState } from '../components/EmptyState';
import { Icon, type IconName } from '../components/Icon';
import { ProgressBar } from '../components/ProgressBar';
import { Spinner } from '../components/Spinner';
import { AssistantPanel, type AssistantTab } from '../features/ai/AssistantPanel';
import { AudioDialog } from '../features/audio/AudioDialog';
import { DocumentActions } from '../features/documents/DocumentActions';
import { documentFileUrl, getOcrLayout, getProgress, saveProgress } from '../features/documents/api';
import { statusInfo } from '../features/documents/format';
import { documentKeys, useDocument } from '../features/documents/hooks';
import { ListenBar } from '../features/reader/ListenBar';
import { openPdf, openPdfData } from '../features/reader/pdf';
import { offlinePdf } from '../features/offline/offlineStore';
import { PdfViewer, type PdfViewerHandle } from '../features/reader/PdfViewer';
import { BookmarksPanel, SearchPanel, ThumbnailsPanel } from '../features/reader/ReaderPanels';
import type { TextSelection } from '../features/reader/selection';
import { useListening } from '../features/reader/useListening';
import { HighlightsPanel } from '../features/study/HighlightsPanel';
import { useHighlights } from '../features/study/hooks';
import { SelectionBar } from '../features/study/SelectionBar';
import { useMediaQuery } from '../hooks/useMediaQuery';
import { ApiError, errorMessage } from '../services/api/errors';
import styles from './ReaderPage.module.css';

type Panel = 'thumbs' | 'search' | 'bookmarks' | 'notes' | null;
const ZOOMS = [0.5, 0.75, 1, 1.25, 1.5, 2, 3];
const TAB_PARAM: Record<string, AssistantTab> = { chat: 'chat', analises: 'analyses', estudo: 'study', cobertura: 'coverage' };
const PANEL_TITLES: Record<NonNullable<Panel>, string> = {
  thumbs: 'Páginas',
  search: 'Buscar no texto',
  bookmarks: 'Marcadores',
  notes: 'Destaques e anotações',
};

export function ReaderPage() {
  const { id = '' } = useParams();
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const doc = useDocument(id);
  const progress = useQuery({ queryKey: documentKeys.progress(id), queryFn: () => getProgress(id), staleTime: Infinity });

  const [pdf, setPdf] = useState<PDFDocumentProxy | null>(null);
  const [pdfError, setPdfError] = useState<string | null>(null);
  const [pageWidth, setPageWidth] = useState<number | null>(null);
  const [containerWidth, setContainerWidth] = useState(0);
  const [zoom, setZoom] = useState(1);
  const [page, setPage] = useState(1);
  const [panel, setPanel] = useState<Panel>(params.get('painel') === 'notas' ? 'notes' : null);
  const [listenOpen, setListenOpen] = useState(false);
  const [audioOpen, setAudioOpen] = useState(false);
  const [focus, setFocus] = useState(false);
  // Assistente (chat, análises, cobertura): ao lado do PDF no computador, em aba no celular.
  const [assistant, setAssistant] = useState(params.get('assistente') === '1');
  const [pageInput, setPageInput] = useState('');
  const [selection, setSelection] = useState<TextSelection | null>(null);
  const highlights = useHighlights(id);
  const mobile = useMediaQuery('(max-width: 899px)');

  const viewer = useRef<PdfViewerHandle>(null);
  const scroller = useRef<HTMLDivElement>(null);
  const root = useRef<HTMLDivElement>(null);
  const restored = useRef(false);
  // Página pedida ao abrir (?pagina=N ou onde parou). Até a tela chegar nela, a página "atual" vinda da rolagem é
  // ignorada; senão um ajuste de zoom no meio do caminho levava de volta para a página 1.
  const jumpTarget = useRef<number | null>(null);
  const jumpTimer = useRef<ReturnType<typeof setTimeout>>();
  useEffect(() => () => clearTimeout(jumpTimer.current), []);
  const onViewerPageChange = useCallback((p: number) => {
    if (jumpTarget.current !== null && p !== jumpTarget.current) return;
    jumpTarget.current = null;
    setPage(p);
  }, []);
  const sentenceRef = useRef<number | null>(null);
  const savedPage = useRef<number | null>(null);

  // Abre o PDF uma vez por documento.
  useEffect(() => {
    let alive = true;
    let opened: PDFDocumentProxy | null = null;
    setPdf(null);
    setPdfError(null);
    // Guardado no aparelho: abre a cópia local (funciona sem internet e não baixa de novo).
    offlinePdf(id)
      .catch(() => null)
      .then((saved) => (saved ? openPdfData(saved) : openPdf(documentFileUrl(id))))
      .then(async (loaded) => {
        opened = loaded;
        const first = await loaded.getPage(1);
        if (!alive) return;
        setPageWidth(first.getViewport({ scale: 1 }).width);
        setPdf(loaded);
      })
      .catch((error: unknown) => {
        if (!alive) return;
        const name = error instanceof Error ? error.name : '';
        setPdfError(
          name === 'PasswordException'
            ? 'Este PDF é protegido por senha.'
            : name === 'InvalidPDFException'
              ? 'O arquivo parece corrompido e não pôde ser aberto.'
              : 'Não foi possível abrir o PDF. Verifique a conexão e tente de novo.',
        );
      });
    return () => {
      alive = false;
      void opened?.destroy();
    };
  }, [id]);

  // Largura disponível para "ajustar à largura".
  useEffect(() => {
    const element = scroller.current;
    if (!element) return;
    const observer = new ResizeObserver(([entry]) => setContainerWidth(entry!.contentRect.width));
    observer.observe(element);
    return () => observer.disconnect();
  }, [pdf]);

  const fitScale = pageWidth && containerWidth ? Math.min(containerWidth - 16, 920) / pageWidth : 1;
  const scale = Math.max(0.25, fitScale * zoom);
  const pageCount = pdf?.numPages ?? doc.data?.pageCount ?? 0;

  // Volta para onde a pessoa parou.
  useEffect(() => {
    // Espera o zoom final (largura da página): mudar o zoom depois faria a tela voltar para a página 1.
    if (!pdf || !progress.data || !containerWidth || !pageWidth || restored.current) return;
    restored.current = true;
    sentenceRef.current = progress.data.listeningSentence ?? null;
    savedPage.current = progress.data.currentPage;
    // Links com ?pagina=N (ex.: referência de outra tela) têm prioridade sobre onde a pessoa parou.
    const requested = Number(params.get('pagina'));
    const target = Math.min(requested >= 1 ? requested : progress.data.currentPage, pdf.numPages);
    setPage(target);
    jumpTarget.current = target;
    jumpTimer.current = setTimeout(() => (jumpTarget.current = null), 2000);
    requestAnimationFrame(() => viewer.current?.goToPage(target));
    // eslint-disable-next-line react-hooks/exhaustive-deps -- só na primeira abertura
  }, [pdf, progress.data, containerWidth, pageWidth]);

  // Ao mudar o zoom, mantém a página atual na tela.
  const pageRef = useRef(page);
  pageRef.current = page;
  useEffect(() => {
    if (restored.current) requestAnimationFrame(() => viewer.current?.goToPage(jumpTarget.current ?? pageRef.current));
  }, [scale]);

  // Salva a posição (página e frase do "Ouvir") sem chamar a API a cada rolagem.
  useEffect(() => {
    if (!restored.current) return;
    const sentence = savedPage.current === page ? sentenceRef.current : null;
    const timer = setTimeout(() => void saveProgress(id, page, sentence).catch(() => undefined), 1500);
    return () => clearTimeout(timer);
  }, [id, page]);

  const onListenPosition = useCallback(
    (p: { page: number; sentence: number }) => {
      sentenceRef.current = p.sentence;
      savedPage.current = p.page;
      if (p.page !== pageRef.current) viewer.current?.goToPage(p.page, 'smooth');
      void saveProgress(id, p.page, p.sentence).catch(() => undefined);
    },
    [id],
  );
  const listening = useListening(id, pageCount, onListenPosition);

  const goTo = (target: number) => {
    const clamped = Math.min(Math.max(1, target), pageCount || 1);
    viewer.current?.goToPage(clamped);
    if (mobile) setPanel(null);
  };

  /** Abre uma página citada pelo assistente. No celular, volta para a aba do PDF. */
  const openCitedPage = useCallback(
    (target: number) => {
      viewer.current?.goToPage(Math.min(Math.max(1, target), pageCount || 1));
      if (mobile) setAssistant(false);
      setParams(
        (current) => {
          const next = new URLSearchParams(current);
          next.set('pagina', String(target));
          return next;
        },
        { replace: true },
      );
    },
    [mobile, pageCount, setParams],
  );

  const togglePanel = (next: Panel) => setPanel((current) => (current === next ? null : next));

  const startListening = () => {
    setListenOpen(true);
    // Continua de onde parou se ainda está na mesma página; senão começa no início da página na tela.
    if (listening.status !== 'idle' && listening.position.page === page) listening.play();
    else listening.play({ page, sentence: savedPage.current === page ? (sentenceRef.current ?? 0) : 0 });
  };

  const canFullscreen = typeof document !== 'undefined' && Boolean(document.fullscreenEnabled);
  const toggleFullscreen = () => {
    if (document.fullscreenElement) void document.exitFullscreen();
    else void root.current?.requestFullscreen?.();
  };

  const ready = doc.data?.status === 'Ready';
  const info = doc.data ? statusInfo(doc.data) : null;

  // Painéis e "Ouvir": na barra de cima no computador; numa barra embaixo (alcance do polegar) no celular.
  const secondary = (
    <>
      <div className={styles.group}>
        <ToolButton icon="grid" label="Miniaturas" pressed={panel === 'thumbs'} onClick={() => togglePanel('thumbs')} disabled={!pdf} />
        <ToolButton
          icon="search"
          label="Buscar no texto"
          pressed={panel === 'search'}
          onClick={() => togglePanel('search')}
          disabled={!ready}
        />
        <ToolButton icon="bookmark" label="Marcadores" pressed={panel === 'bookmarks'} onClick={() => togglePanel('bookmarks')} />
        <ToolButton icon="highlight" label="Destaques e anotações" pressed={panel === 'notes'} onClick={() => togglePanel('notes')} />
        <ToolButton icon="download" label="Baixar áudio" pressed={audioOpen} onClick={() => setAudioOpen(true)} disabled={!ready} />
        {!mobile && <ToolButton icon="sparkle" label="Assistente" pressed={assistant} onClick={() => setAssistant((a) => !a)} />}
        {canFullscreen ? (
          <ToolButton icon="expand" label="Tela cheia" onClick={toggleFullscreen} />
        ) : (
          <ToolButton icon="expand" label={focus ? 'Sair do modo foco' : 'Modo foco'} pressed={focus} onClick={() => setFocus((f) => !f)} />
        )}
      </div>

      <Button
        className={styles.listen}
        icon={<Icon name="headphones" size={18} />}
        onClick={startListening}
        disabled={!ready || !listening.supported}
        title={
          !listening.supported
            ? 'Seu navegador não tem leitura em voz alta'
            : !ready
              ? 'Disponível quando o texto terminar de ser extraído'
              : undefined
        }
      >
        Ouvir
      </Button>
    </>
  );

  if (doc.isError) {
    const notFound = doc.error instanceof ApiError && doc.error.status === 404;
    return (
      <div className={styles.center}>
        <EmptyState
          icon={<Icon name={notFound ? 'doc' : 'alert'} size={26} />}
          title={notFound ? 'Documento não encontrado' : 'Não foi possível abrir'}
          action={
            <Button variant="secondary" onClick={() => navigate('/biblioteca')}>
              Voltar para a biblioteca
            </Button>
          }
        >
          {notFound ? 'Ele pode ter sido excluído.' : errorMessage(doc.error)}
        </EmptyState>
      </div>
    );
  }

  return (
    <div ref={root} className={`${styles.reader} ${focus ? styles.focus : ''} ${listenOpen ? styles.listening : ''}`}>
      <header className={styles.top}>
        <div className={styles.titleRow}>
          <Link to="/biblioteca" className={styles.back} aria-label="Voltar para a biblioteca">
            <Icon name="arrowLeft" />
          </Link>
          <h1 className={styles.title}>{doc.data?.title ?? ' '}</h1>
          {focus && <ToolButton icon="x" label="Sair do modo foco" onClick={() => setFocus(false)} />}
          {doc.data && <DocumentActions doc={doc.data} afterDelete={() => navigate('/biblioteca', { replace: true })} />}
        </div>

        <div className={styles.tools} role="toolbar" aria-label="Ferramentas do leitor">
          <div className={styles.group}>
            <ToolButton icon="chevronLeft" label="Página anterior" onClick={() => goTo(page - 1)} disabled={page <= 1} />
            <form
              className={styles.pageBox}
              onSubmit={(e) => {
                e.preventDefault();
                const n = Number(pageInput);
                if (n) goTo(n);
                setPageInput('');
                (document.activeElement as HTMLElement | null)?.blur();
              }}
            >
              <label>
                <span className="sr-only">Página atual</span>
                <input
                  inputMode="numeric"
                  value={pageInput}
                  placeholder={String(page)}
                  onChange={(e) => setPageInput(e.target.value.replace(/\D/g, ''))}
                  aria-label={`Página ${page} de ${pageCount}. Digite um número para ir`}
                />
              </label>
              <span>/ {pageCount || '–'}</span>
            </form>
            <ToolButton icon="chevronRight" label="Próxima página" onClick={() => goTo(page + 1)} disabled={page >= pageCount} />
          </div>

          <div className={styles.group}>
            <ToolButton
              icon="minus"
              label="Diminuir zoom"
              onClick={() => setZoom((z) => ZOOMS[Math.max(0, ZOOMS.indexOf(z) - 1)] ?? z)}
              disabled={zoom <= ZOOMS[0]!}
            />
            <button type="button" className={styles.zoomLabel} onClick={() => setZoom(1)} title="Ajustar à largura">
              {Math.round(zoom * 100)}%
            </button>
            <ToolButton
              icon="plus"
              label="Aumentar zoom"
              onClick={() => setZoom((z) => ZOOMS[Math.min(ZOOMS.length - 1, ZOOMS.indexOf(z) + 1)] ?? z)}
              disabled={zoom >= ZOOMS[ZOOMS.length - 1]!}
            />
          </div>

          {!mobile && secondary}
        </div>

        {mobile && !focus && (
          <div className={styles.viewTabs} role="tablist" aria-label="Visualização">
            <button type="button" role="tab" aria-selected={!assistant} onClick={() => setAssistant(false)}>
              PDF
            </button>
            <button type="button" role="tab" aria-selected={assistant} onClick={() => setAssistant(true)}>
              Assistente
            </button>
          </div>
        )}

        {doc.data && !ready && info && (
          <div className={styles.banner}>
            {doc.data.status === 'Failed' ? (
              <Alert tone="danger" title="Não foi possível extrair o texto">
                {doc.data.failureReason} Você ainda pode tentar ler o PDF abaixo.
              </Alert>
            ) : (
              <div className={styles.processing}>
                <span>{info.label} O &quot;Ouvir&quot; e a busca ficam disponíveis ao terminar.</span>
                <ProgressBar
                  value={doc.data.status === 'Processing' && doc.data.pageCount ? doc.data.progressPercent : undefined}
                  label={info.label}
                />
              </div>
            )}
          </div>
        )}
        {ready && doc.data!.pagesWithoutText > 0 && listenOpen && (
          <p className={styles.hint}>
            {doc.data!.pagesWithoutText === 1
              ? '1 página sem texto reconhecível será pulada.'
              : `${doc.data!.pagesWithoutText} páginas sem texto reconhecível serão puladas.`}{' '}
            Veja o motivo de cada uma em Assistente › Cobertura.
          </p>
        )}
      </header>

      <div className={styles.body}>
        {panel && (
          <aside className={styles.panel} aria-label={PANEL_TITLES[panel]}>
            <div className={styles.panelHeader}>
              <h2>{PANEL_TITLES[panel]}</h2>
              <ToolButton icon="x" label="Fechar painel" onClick={() => setPanel(null)} />
            </div>
            <div className={styles.panelContent}>
              {panel === 'thumbs' && pdf && <ThumbnailsPanel pdf={pdf} current={page} onSelect={goTo} />}
              {panel === 'search' && <SearchPanel documentId={id} pageCount={pageCount} onSelect={goTo} />}
              {panel === 'bookmarks' && <BookmarksPanel documentId={id} current={page} onSelect={goTo} />}
              {panel === 'notes' && <HighlightsPanel documentId={id} current={page} onSelect={goTo} />}
            </div>
          </aside>
        )}

        <div className={styles.scroller} ref={scroller}>
          {pdfError ? (
            <div className={styles.center}>
              <Alert tone="danger" title="Não foi possível mostrar o PDF">
                {pdfError}
              </Alert>
            </div>
          ) : pdf ? (
            <PdfViewer
              ref={viewer}
              pdf={pdf}
              scale={scale}
              onPageChange={onViewerPageChange}
              highlights={highlights.data}
              onSelection={setSelection}
              loadOcrLayout={(page) => getOcrLayout(id, page)}
            />
          ) : (
            <div className={styles.center} role="status">
              <Spinner size={28} />
              <span>Abrindo o PDF…</span>
            </div>
          )}
        </div>

        {assistant && doc.data && (
          <aside className={mobile ? styles.assistantMobile : styles.assistant} aria-label="Assistente do documento">
            <AssistantPanel doc={doc.data} onOpenPage={openCitedPage} initialTab={TAB_PARAM[params.get('aba') ?? ''] ?? 'chat'} />
          </aside>
        )}
      </div>

      {mobile && !listenOpen && !focus && !assistant && (
        <nav className={styles.bottom} aria-label="Ferramentas do leitor">
          {secondary}
        </nav>
      )}

      {selection && !listenOpen && <SelectionBar documentId={id} selection={selection} onDone={() => setSelection(null)} />}

      {listenOpen && (
        <ListenBar
          listening={listening}
          onDownload={() => setAudioOpen(true)}
          onClose={() => {
            listening.stop();
            setListenOpen(false);
          }}
        />
      )}

      {audioOpen && doc.data && (
        <AudioDialog documentId={id} pageCount={pageCount} currentPage={page} pdf={pdf} onClose={() => setAudioOpen(false)} />
      )}
    </div>
  );
}

function ToolButton({
  icon,
  label,
  onClick,
  disabled,
  pressed,
}: {
  icon: IconName;
  label: string;
  onClick: () => void;
  disabled?: boolean;
  pressed?: boolean;
}) {
  return (
    <button
      type="button"
      className={styles.tool}
      onClick={onClick}
      disabled={disabled}
      aria-label={label}
      title={label}
      aria-pressed={pressed}
    >
      <Icon name={icon} size={20} />
    </button>
  );
}

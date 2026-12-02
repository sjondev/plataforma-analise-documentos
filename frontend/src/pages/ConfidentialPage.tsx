import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import type { PDFDocumentProxy } from 'pdfjs-dist';
import { Alert } from '../components/Alert';
import { Button } from '../components/Button';
import { Icon } from '../components/Icon';
import { Spinner } from '../components/Spinner';
import { errorMessage } from '../services/api/errors';
import { useSession } from '../features/auth/useSession';
import { getConfidentialTerm, type ConfidentialTerm } from '../features/confidential/api';
import { ConfidentialTermDialog } from '../features/confidential/ConfidentialTermDialog';
import { localPageText } from '../features/confidential/localText';
import { ListenBar } from '../features/reader/ListenBar';
import { openPdfData } from '../features/reader/pdf';
import { PdfViewer, type PdfViewerHandle } from '../features/reader/PdfViewer';
import { useListening } from '../features/reader/useListening';
import reader from './ReaderPage.module.css';
import styles from './ConfidentialPage.module.css';

/**
 * Modo sigiloso: abre um PDF direto do aparelho, sem enviar ao servidor. Dá para ler e ouvir (só com vozes do
 * aparelho). IA, busca, destaques, MP3 e exportação não existem aqui, porque dependem do documento no servidor.
 * Ao sair desta tela, o documento é descartado da memória; nada fica guardado.
 */
export function ConfidentialPage() {
  const { user } = useSession();
  const navigate = useNavigate();
  const [term, setTerm] = useState<ConfidentialTerm | null>(null);
  const [termError, setTermError] = useState<string | null>(null);
  const [file, setFile] = useState<{ name: string; pdf: PDFDocumentProxy } | null>(null);
  const [opening, setOpening] = useState(false);
  const [openError, setOpenError] = useState<string | null>(null);
  const input = useRef<HTMLInputElement>(null);

  const loadTerm = useCallback(() => {
    if (!user) return;
    setTermError(null);
    getConfidentialTerm(user.id)
      .then(setTerm)
      .catch((e: unknown) => setTermError(errorMessage(e)));
  }, [user]);
  useEffect(loadTerm, [loadTerm]);

  // Libera o PDF da memória ao trocar de arquivo ou sair da tela.
  useEffect(() => () => void file?.pdf.destroy(), [file]);

  const open = async (picked: File | undefined) => {
    if (!picked) return;
    setOpenError(null);
    setOpening(true);
    try {
      const pdf = await openPdfData(await picked.arrayBuffer());
      setFile({ name: picked.name.replace(/\.pdf$/i, ''), pdf });
    } catch (error) {
      const name = error instanceof Error ? error.name : '';
      setOpenError(
        name === 'PasswordException' ? 'Este PDF é protegido por senha.' : 'O arquivo não pôde ser aberto. Confira se é um PDF válido.',
      );
    } finally {
      setOpening(false);
      if (input.current) input.current.value = '';
    }
  };

  if (file) return <ConfidentialReader name={file.name} pdf={file.pdf} onClose={() => setFile(null)} />;

  const accepted = term && !term.needsAcceptance;
  return (
    <main className={styles.intro}>
      <Link to="/biblioteca">← Voltar para a biblioteca</Link>
      <h1>
        <Icon name="lock" /> Modo sigiloso
      </h1>
      <p>Para ler e ouvir um PDF que não pode sair deste aparelho.</p>
      <ul>
        <li>O arquivo não é enviado ao servidor e não fica guardado na sua conta nem neste navegador.</li>
        <li>Sem IA, busca, destaques, estudo, MP3 e exportação: tudo isso precisa do documento no servidor.</li>
        <li>O &quot;Ouvir&quot; usa só as vozes instaladas no aparelho.</li>
        <li>No navegador, não dá para impedir captura ou gravação da tela.</li>
      </ul>

      {termError && (
        <Alert tone="danger" title="Não foi possível carregar o termo">
          {termError}{' '}
          <Button variant="secondary" onClick={loadTerm}>
            Tentar de novo
          </Button>
        </Alert>
      )}
      {!term && !termError && <Spinner size={22} />}
      {accepted && (
        <>
          <p>
            <small>
              Você aceitou o termo (versão {term.acceptedVersion}) em{' '}
              {term.acceptedAt ? new Date(term.acceptedAt).toLocaleDateString('pt-BR') : ''}.
            </small>
          </p>
          {openError && <Alert tone="danger">{openError}</Alert>}
          <input
            ref={input}
            type="file"
            accept="application/pdf,.pdf"
            hidden
            aria-label="Escolher PDF do aparelho"
            onChange={(e) => void open(e.target.files?.[0])}
          />
          <Button icon={<Icon name="doc" size={18} />} onClick={() => input.current?.click()} loading={opening}>
            Escolher PDF do aparelho
          </Button>
        </>
      )}
      {term?.needsAcceptance && user && (
        <ConfidentialTermDialog
          userId={user.id}
          term={term}
          onAccepted={setTerm}
          onCancel={() => navigate('/biblioteca')}
          onChanged={loadTerm}
        />
      )}
    </main>
  );
}

function ConfidentialReader({ name, pdf, onClose }: { name: string; pdf: PDFDocumentProxy; onClose: () => void }) {
  const [page, setPage] = useState(1);
  const [listenOpen, setListenOpen] = useState(false);
  const [width, setWidth] = useState(0);
  const [pageWidth, setPageWidth] = useState(0);
  const viewer = useRef<PdfViewerHandle>(null);
  const scroller = useRef<HTMLDivElement>(null);
  const [loadPages] = useState(() => localPageText(pdf));

  useEffect(() => {
    void pdf.getPage(1).then((p) => setPageWidth(p.getViewport({ scale: 1 }).width));
  }, [pdf]);
  useEffect(() => {
    const element = scroller.current;
    if (!element) return;
    const observer = new ResizeObserver(([entry]) => setWidth(entry!.contentRect.width));
    observer.observe(element);
    return () => observer.disconnect();
  }, []);

  const onPosition = useCallback((p: { page: number }) => viewer.current?.goToPage(p.page, 'smooth'), []);
  const listening = useListening(`sigiloso:${name}`, pdf.numPages, onPosition, { loadPages, localVoicesOnly: true });
  const scale = pageWidth && width ? Math.min(width - 16, 920) / pageWidth : 1;
  const goTo = (target: number) => viewer.current?.goToPage(Math.min(Math.max(1, target), pdf.numPages));

  return (
    <div className={reader.reader}>
      <header className={reader.top}>
        <div className={reader.titleRow}>
          <button type="button" className={reader.back} onClick={onClose} aria-label="Fechar o documento">
            <Icon name="arrowLeft" />
          </button>
          <h1 className={reader.title}>{name}</h1>
          <span className={styles.badge} title="Este documento não sai do aparelho">
            <Icon name="lock" size={14} /> Sigiloso
          </span>
        </div>
        <div className={reader.tools} role="toolbar" aria-label="Ferramentas do leitor">
          <div className={reader.group}>
            <button type="button" className={reader.tool} onClick={() => goTo(page - 1)} disabled={page <= 1} aria-label="Página anterior">
              <Icon name="chevronLeft" size={20} />
            </button>
            <span className={styles.pageInfo}>
              {page} de {pdf.numPages}
            </span>
            <button
              type="button"
              className={reader.tool}
              onClick={() => goTo(page + 1)}
              disabled={page >= pdf.numPages}
              aria-label="Próxima página"
            >
              <Icon name="chevronRight" size={20} />
            </button>
          </div>
          <Button
            className={reader.listen}
            icon={<Icon name="headphones" size={18} />}
            disabled={!listening.supported}
            title={listening.supported ? undefined : 'Seu navegador não tem leitura em voz alta'}
            onClick={() => {
              setListenOpen(true);
              listening.play(listening.status !== 'idle' && listening.position.page === page ? undefined : { page, sentence: 0 });
            }}
          >
            Ouvir
          </Button>
        </div>
      </header>
      <div className={reader.body}>
        <div className={reader.scroller} ref={scroller}>
          <PdfViewer ref={viewer} pdf={pdf} scale={scale} onPageChange={setPage} />
        </div>
      </div>
      {listenOpen && (
        <ListenBar
          listening={listening}
          onClose={() => {
            listening.stop();
            setListenOpen(false);
          }}
        />
      )}
    </div>
  );
}

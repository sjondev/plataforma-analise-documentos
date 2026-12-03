import { useEffect, useId, useState, type FormEvent } from 'react';
import type { PDFDocumentProxy } from 'pdfjs-dist';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Dialog } from '../../components/Dialog';
import { Icon } from '../../components/Icon';
import { ProgressBar } from '../../components/ProgressBar';
import { Spinner } from '../../components/Spinner';
import { errorMessage } from '../../services/api/errors';
import { formatBytes } from '../documents/format';
import { RATES } from '../reader/useListening';
import { audioFileUrl, createAudio, deleteAudio, retryAudio, type Audio } from './api';
import { chaptersOf, type Chapter } from './chapters';
import { audioLabel, formatDuration } from './format';
import { audioKeys, useAudioStatus, useDocumentAudios } from './hooks';
import formStyles from '../documents/forms.module.css';
import styles from './AudioDialog.module.css';

type Scope = 'all' | 'chapter' | 'pages';

/**
 * "Baixar áudio": gera no servidor um MP3 do documento inteiro, de um capítulo ou de um intervalo de páginas,
 * para ouvir offline quantas vezes quiser. Lista os áudios já gerados, com o andamento dos que estão sendo feitos.
 */
export function AudioDialog({
  documentId,
  pageCount,
  currentPage,
  pdf,
  onClose,
}: {
  documentId: string;
  pageCount: number;
  currentPage: number;
  pdf: PDFDocumentProxy | null;
  onClose: () => void;
}) {
  const client = useQueryClient();
  const status = useAudioStatus();
  const audios = useDocumentAudios(documentId);
  const [chapters, setChapters] = useState<Chapter[] | null>(null);
  const [scope, setScope] = useState<Scope>('all');
  const [chapterIndex, setChapterIndex] = useState(0);
  const [from, setFrom] = useState(currentPage);
  const [to, setTo] = useState(Math.min(pageCount, currentPage + 9));
  const [speed, setSpeed] = useState(1);
  const [voice, setVoice] = useState<string>('');
  const ids = { from: useId(), to: useId(), chapter: useId(), speed: useId(), voice: useId() };

  useEffect(() => {
    let cancelled = false;
    if (pdf) void chaptersOf(pdf).then((c) => !cancelled && setChapters(c));
    else setChapters([]);
    return () => {
      cancelled = true;
    };
  }, [pdf]);

  const create = useMutation({
    mutationFn: () => {
      const chapter = chapters?.[chapterIndex];
      const range =
        scope === 'chapter' && chapter
          ? { pageStart: chapter.pageStart, pageEnd: chapter.pageEnd, title: chapter.title }
          : scope === 'pages'
            ? { pageStart: Math.min(from, to), pageEnd: Math.max(from, to) }
            : {};
      return createAudio(documentId, { ...range, speed, voice: voice || null });
    },
    onSuccess: () => void client.invalidateQueries({ queryKey: audioKeys.list(documentId) }),
  });

  const submit = (e: FormEvent) => {
    e.preventDefault();
    create.mutate();
  };

  const available = status.data?.available;
  const voices = status.data?.voices ?? [];
  const freeVoices = voices.filter((v) => !v.isPaid);
  const paidVoices = voices.filter((v) => v.isPaid);
  const defaultVoice = voices.find((v) => v.isDefault);
  const chosenVoice = voices.find((v) => v.id === voice);
  const quota = status.data?.paidQuota;
  const hasChapters = (chapters?.length ?? 0) > 0;

  return (
    <Dialog open onClose={onClose} title="Baixar áudio">
      <div className={styles.content}>
        <p className={styles.intro}>
          O servidor transforma o texto em um arquivo MP3. Baixe e ouça quando quiser, mesmo sem internet, quantas vezes precisar.
        </p>

        {status.isLoading && <Spinner />}
        {status.data && !available && (
          <Alert tone="warning" title="Áudio indisponível agora">
            {status.data.reason ?? 'O serviço de voz está fora do ar.'}
          </Alert>
        )}

        {available && (
          <form className={formStyles.form} onSubmit={submit}>
            <fieldset className={styles.scope}>
              <legend className={formStyles.label}>O que transformar em áudio</legend>
              <label className={styles.option}>
                <input type="radio" name="scope" checked={scope === 'all'} onChange={() => setScope('all')} />
                Documento inteiro ({pageCount} {pageCount === 1 ? 'página' : 'páginas'})
              </label>
              {hasChapters && (
                <label className={styles.option}>
                  <input type="radio" name="scope" checked={scope === 'chapter'} onChange={() => setScope('chapter')} />
                  Um capítulo
                </label>
              )}
              <label className={styles.option}>
                <input type="radio" name="scope" checked={scope === 'pages'} onChange={() => setScope('pages')} />
                Algumas páginas
              </label>
            </fieldset>

            {scope === 'chapter' && hasChapters && (
              <>
                <label className={formStyles.label} htmlFor={ids.chapter}>
                  Capítulo
                </label>
                <select
                  id={ids.chapter}
                  className={formStyles.select}
                  value={chapterIndex}
                  onChange={(e) => setChapterIndex(Number(e.target.value))}
                >
                  {chapters!.map((c, i) => (
                    <option key={`${c.pageStart}-${c.title}`} value={i}>
                      {c.title} (p. {c.pageStart}
                      {c.pageEnd > c.pageStart ? `–${c.pageEnd}` : ''})
                    </option>
                  ))}
                </select>
              </>
            )}

            {scope === 'pages' && (
              <div className={styles.pages}>
                <label htmlFor={ids.from}>Da página</label>
                <input
                  id={ids.from}
                  className={formStyles.select}
                  type="number"
                  inputMode="numeric"
                  min={1}
                  max={pageCount}
                  value={from}
                  onChange={(e) => setFrom(clamp(Number(e.target.value), pageCount))}
                />
                <label htmlFor={ids.to}>até a</label>
                <input
                  id={ids.to}
                  className={formStyles.select}
                  type="number"
                  inputMode="numeric"
                  min={1}
                  max={pageCount}
                  value={to}
                  onChange={(e) => setTo(clamp(Number(e.target.value), pageCount))}
                />
              </div>
            )}

            <div className={styles.row}>
              <div className={styles.field}>
                <label className={formStyles.label} htmlFor={ids.speed}>
                  Velocidade
                </label>
                <select id={ids.speed} className={formStyles.select} value={speed} onChange={(e) => setSpeed(Number(e.target.value))}>
                  {RATES.map((r) => (
                    <option key={r} value={r}>
                      {String(r).replace('.', ',')}x
                    </option>
                  ))}
                </select>
              </div>
              {voices.length > 1 && (
                <div className={styles.field}>
                  <label className={formStyles.label} htmlFor={ids.voice}>
                    Voz
                  </label>
                  <select id={ids.voice} className={formStyles.select} value={voice} onChange={(e) => setVoice(e.target.value)}>
                    <option value="">Padrão{defaultVoice ? ` (${shortName(defaultVoice.name)})` : ''}</option>
                    {paidVoices.length > 0 ? (
                      <>
                        <optgroup label="Grátis (no servidor)">
                          {freeVoices.map((v) => (
                            <option key={v.id} value={v.id}>
                              {v.name}
                            </option>
                          ))}
                        </optgroup>
                        <optgroup label="Pagas (online, mais naturais)">
                          {paidVoices.map((v) => (
                            <option key={v.id} value={v.id}>
                              {v.name} (paga)
                            </option>
                          ))}
                        </optgroup>
                      </>
                    ) : (
                      freeVoices.map((v) => (
                        <option key={v.id} value={v.id}>
                          {v.name}
                        </option>
                      ))
                    )}
                  </select>
                </div>
              )}
            </div>

            {chosenVoice?.isPaid && (
              <Alert tone="warning" title="Voz paga e online">
                O texto deste trecho é enviado à Microsoft (Azure) para gerar o áudio. As vozes grátis não enviam nada para fora do
                servidor.
                {quota && (
                  <>
                    {' '}
                    Uso no mês: {quota.usedCharacters.toLocaleString('pt-BR')} de {quota.limitCharacters.toLocaleString('pt-BR')}{' '}
                    caracteres.
                  </>
                )}
              </Alert>
            )}
            {create.error && <Alert tone="danger">{errorMessage(create.error)}</Alert>}
            <div className={formStyles.actions}>
              <Button type="submit" loading={create.isPending} icon={<Icon name="headphones" size={18} />}>
                Gerar áudio
              </Button>
            </div>
          </form>
        )}

        <section aria-label="Áudios gerados" className={styles.list}>
          {audios.isLoading && <Spinner />}
          {audios.error && <Alert tone="danger">{errorMessage(audios.error)}</Alert>}
          {audios.data && audios.data.length === 0 && <p className={styles.empty}>Nenhum áudio gerado ainda.</p>}
          {audios.data?.map((a) => <AudioRow key={a.id} audio={a} documentId={documentId} pageCount={pageCount} />)}
        </section>
      </div>
    </Dialog>
  );
}

function AudioRow({ audio, documentId, pageCount }: { audio: Audio; documentId: string; pageCount: number }) {
  const client = useQueryClient();
  const [playing, setPlaying] = useState(false);
  const refresh = () => void client.invalidateQueries({ queryKey: audioKeys.list(documentId) });
  const retry = useMutation({ mutationFn: () => retryAudio(documentId, audio.id), onSuccess: refresh });
  const remove = useMutation({ mutationFn: () => deleteAudio(documentId, audio.id), onSuccess: refresh });
  const label = audioLabel(audio, pageCount);
  const speed = audio.speed !== 1 ? ` · ${String(audio.speed).replace('.', ',')}x` : '';

  return (
    <article className={styles.item}>
      <div className={styles.itemHead}>
        <div className={styles.itemText}>
          <p className={styles.itemTitle}>{label}</p>
          <p className={styles.itemMeta}>
            {audio.status === 'Ready' && (
              <>
                {formatDuration(audio.durationSeconds)} · {formatBytes(audio.sizeBytes)}
                {speed}
                {audio.isPaid && ' · voz paga'}
                {audio.skippedPages > 0 &&
                  ` · ${audio.skippedPages} ${audio.skippedPages === 1 ? 'página sem texto ficou' : 'páginas sem texto ficaram'} de fora`}
              </>
            )}
            {audio.status === 'Queued' && 'Na fila…'}
            {audio.status === 'Generating' && `Gerando… ${audio.progressPercent}%`}
            {audio.status === 'Failed' && 'Não foi gerado'}
          </p>
        </div>
        <div className={styles.itemActions}>
          {audio.status === 'Ready' && (
            <>
              <button
                type="button"
                className={styles.iconButton}
                onClick={() => setPlaying((p) => !p)}
                aria-label={playing ? `Fechar o player de ${label}` : `Ouvir ${label} aqui`}
                aria-pressed={playing}
              >
                <Icon name={playing ? 'x' : 'play'} size={18} />
              </button>
              <a className={styles.download} href={audioFileUrl(documentId, audio.id)} download aria-label={`Baixar ${label} (MP3)`}>
                <Icon name="download" size={18} />
                <span>Baixar</span>
              </a>
            </>
          )}
          {audio.status === 'Failed' && (
            <Button variant="secondary" loading={retry.isPending} onClick={() => retry.mutate()}>
              Tentar de novo
            </Button>
          )}
          <button
            type="button"
            className={styles.iconButton}
            onClick={() => remove.mutate()}
            disabled={remove.isPending}
            aria-label={audio.status === 'Generating' || audio.status === 'Queued' ? `Cancelar ${label}` : `Apagar ${label}`}
          >
            <Icon name="trash" size={18} />
          </button>
        </div>
      </div>
      {audio.status === 'Failed' && <p className={styles.failure}>{audio.failureReason ?? 'Não foi possível gerar o áudio.'}</p>}
      {(audio.status === 'Queued' || audio.status === 'Generating') && (
        <ProgressBar value={audio.status === 'Generating' ? audio.progressPercent : undefined} label={`Gerando ${label}`} />
      )}
      {playing && audio.status === 'Ready' && (
        <audio className={styles.player} controls autoPlay preload="metadata" src={audioFileUrl(documentId, audio.id, false)} />
      )}
      {(retry.error ?? remove.error) && <Alert tone="danger">{errorMessage(retry.error ?? remove.error)}</Alert>}
    </article>
  );
}

/** "Faber (masculina, português do Brasil)" → "Faber". */
function shortName(name: string) {
  return name.split(' (')[0];
}

function clamp(value: number, max: number) {
  return Number.isFinite(value) ? Math.min(Math.max(1, Math.round(value)), max) : 1;
}

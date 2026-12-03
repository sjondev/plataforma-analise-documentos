import { Link } from 'react-router-dom';
import { Icon } from '../../components/Icon';
import { ProgressBar } from '../../components/ProgressBar';
import type { DocumentItem } from './api';
import { DocumentActions } from './DocumentActions';
import { LibraryAudioButton } from '../audio/LibraryAudioButton';
import { canQuickListen, useQuickListen } from '../reader/quickListenContext';
import { CategoryDot } from './CategoryDialogs';
import { useCategories } from './hooks';
import { formatBytes, formatWhen, isWorking, pagesLabel, statusInfo } from './format';
import styles from './DocumentRow.module.css';

/** Linha da biblioteca: título, detalhes, situação em tempo real e ações. */
export function DocumentRow({ doc }: { doc: DocumentItem }) {
  const status = statusInfo(doc);
  const categories = useCategories();
  const category = doc.categoryId ? categories.data?.find((c) => c.id === doc.categoryId) : undefined;
  const working = isWorking(doc);
  const quick = useQuickListen();
  const listening = quick?.current?.id === doc.id;
  const meta = [pagesLabel(doc.pageCount), formatBytes(doc.sizeBytes), formatWhen(doc.lastOpenedAt ?? doc.createdAt)].filter(Boolean);

  return (
    <article className={styles.row}>
      <Link to={`/documentos/${doc.id}`} className={styles.link}>
        <span className={`${styles.thumb} ${styles[status.tone]}`} aria-hidden="true">
          <Icon name={doc.status === 'Failed' ? 'alert' : 'doc'} size={22} />
        </span>
        <span className={styles.text}>
          <span className={styles.title}>
            {doc.title}
            {doc.isFavorite && (
              <span className={styles.star} title="Favorito">
                <Icon name="star" size={14} filled />
                <span className="sr-only">Favorito</span>
              </span>
            )}
          </span>
          <span className={styles.meta}>
            {meta.join(' · ')}
            {doc.status !== 'Ready' && <span className={`${styles.badge} ${styles[status.tone]}`}>{status.label}</span>}
            {doc.status === 'Ready' && doc.pagesWithoutText > 0 && (
              <span
                className={`${styles.badge} ${styles.neutral}`}
                title="Páginas em que nem o texto do PDF nem o OCR encontraram texto. Veja o motivo em Assistente › Cobertura."
              >
                {doc.pagesWithoutText === 1 ? '1 página sem texto' : `${doc.pagesWithoutText} páginas sem texto`}
              </span>
            )}
          </span>
          {(doc.tags.length > 0 || category) && (
            <span className={styles.tags}>
              {category && (
                <span className={styles.tag}>
                  <CategoryDot color={category.color} /> {category.name}
                </span>
              )}
              {doc.tags.map((tag) => (
                <span key={tag} className={styles.tag}>
                  {tag}
                </span>
              ))}
            </span>
          )}
          {working && (
            <ProgressBar value={doc.status === 'Processing' && doc.pageCount ? doc.progressPercent : undefined} label={status.label} />
          )}
          {doc.status === 'Failed' && doc.failureReason && <span className={styles.failure}>{doc.failureReason}</span>}
        </span>
      </Link>
      {quick && canQuickListen(doc) && (
        <button
          type="button"
          className={`${styles.play} ${listening ? styles.playing : ''}`}
          onClick={() => quick.start(doc)}
          aria-label={listening ? `Ouvindo ${doc.title}. Recomeçar de onde parou` : `Ouvir ${doc.title}`}
          title={listening ? 'Ouvindo agora' : 'Ouvir sem abrir'}
        >
          <Icon name={listening ? 'headphones' : 'play'} size={20} filled={!listening} />
        </button>
      )}
      {doc.status === 'Ready' && <LibraryAudioButton documentId={doc.id} title={doc.title} />}
      <DocumentActions doc={doc} />
    </article>
  );
}

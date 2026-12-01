import { Link } from 'react-router-dom';
import { Icon } from '../../components/Icon';
import { ProgressBar } from '../../components/ProgressBar';
import type { DocumentItem } from './api';
import { DocumentActions } from './DocumentActions';
import { formatBytes, formatWhen, isWorking, pagesLabel, statusInfo } from './format';
import styles from './DocumentRow.module.css';

/** Linha da biblioteca: título, detalhes, situação em tempo real e ações. */
export function DocumentRow({ doc }: { doc: DocumentItem }) {
  const status = statusInfo(doc);
  const working = isWorking(doc);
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
              <span className={`${styles.badge} ${styles.neutral}`} title="Páginas que parecem imagem: o OCR chega numa próxima versão">
                {doc.pagesWithoutText === 1 ? '1 página sem texto' : `${doc.pagesWithoutText} páginas sem texto`}
              </span>
            )}
          </span>
          {doc.tags.length > 0 && (
            <span className={styles.tags}>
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
      <DocumentActions doc={doc} />
    </article>
  );
}

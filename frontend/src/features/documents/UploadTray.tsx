import { Link } from 'react-router-dom';
import { Button } from '../../components/Button';
import { Icon } from '../../components/Icon';
import { ProgressBar } from '../../components/ProgressBar';
import { formatBytes } from './format';
import { uploads, useUploads, type UploadItem } from './upload';
import styles from './UploadTray.module.css';

/** Lista de envios em andamento e recentes, com cancelar, tentar de novo e aviso de duplicado. */
export function UploadTray() {
  const items = useUploads();
  if (items.length === 0) return null;
  const finished = items.some((i) => i.state.kind !== 'uploading' && i.state.kind !== 'scanning');

  return (
    <section className={styles.tray} aria-label="Envios">
      <header className={styles.header}>
        <h2>Envios</h2>
        {finished && (
          <button type="button" className={styles.clear} onClick={() => uploads.clearFinished()}>
            Limpar concluídos
          </button>
        )}
      </header>
      <ul className={styles.list}>
        {items.map((item) => (
          <UploadRow key={item.id} item={item} />
        ))}
      </ul>
    </section>
  );
}

function UploadRow({ item }: { item: UploadItem }) {
  const { state } = item;
  return (
    <li className={styles.item} aria-live="polite">
      <div className={styles.line}>
        <span className={styles.name}>{item.file.name}</span>
        <span className={styles.size}>{formatBytes(item.file.size)}</span>
      </div>

      {state.kind === 'uploading' && (
        <>
          <ProgressBar value={state.percent} label={`Enviando ${item.file.name}`} />
          <div className={styles.line}>
            <span className={styles.status}>Enviando… {state.percent}%</span>
            <Button variant="ghost" onClick={() => uploads.cancel(item.id)}>
              Cancelar
            </Button>
          </div>
        </>
      )}

      {state.kind === 'scanning' && (
        <>
          <ProgressBar label={`Verificando ${item.file.name}`} />
          <span className={styles.status}>Verificando a segurança do arquivo…</span>
        </>
      )}

      {state.kind === 'done' && (
        <div className={styles.line}>
          <span className={`${styles.status} ${styles.ok}`}>
            <Icon name="check" size={16} /> Enviado. O texto está sendo extraído.
          </span>
          <Link to={`/documentos/${state.document.id}`} className={styles.action}>
            Abrir
          </Link>
        </div>
      )}

      {state.kind === 'duplicate' && (
        <div className={styles.block}>
          <span className={styles.status}>{state.message}</span>
          <div className={styles.buttons}>
            <Link to={`/documentos/${state.existingId}`} className={styles.action}>
              Abrir o que já existe
            </Link>
            <Button variant="secondary" onClick={() => uploads.retry(item.id, true)}>
              Enviar mesmo assim
            </Button>
            <Button variant="ghost" onClick={() => uploads.dismiss(item.id)}>
              Dispensar
            </Button>
          </div>
        </div>
      )}

      {state.kind === 'error' && (
        <div className={styles.block}>
          <span className={`${styles.status} ${styles.error}`}>{state.message}</span>
          <div className={styles.buttons}>
            {item.file.size > 0 && !state.message.startsWith('Escolha') && (
              <Button variant="secondary" onClick={() => uploads.retry(item.id, false)}>
                Tentar de novo
              </Button>
            )}
            <Button variant="ghost" onClick={() => uploads.dismiss(item.id)}>
              Dispensar
            </Button>
          </div>
        </div>
      )}

      {state.kind === 'canceled' && (
        <div className={styles.line}>
          <span className={styles.status}>Envio cancelado.</span>
          <Button variant="ghost" onClick={() => uploads.dismiss(item.id)}>
            Dispensar
          </Button>
        </div>
      )}
    </li>
  );
}

import { Link } from 'react-router-dom';
import { Button } from '../../components/Button';
import { Icon } from '../../components/Icon';
import { useOfflineDocs, useRemoveOffline } from './hooks';
import { MAX_OFFLINE_BYTES } from './offlineStore';
import styles from './OfflineDocuments.module.css';

const mb = (bytes: number) => `${(bytes / (1024 * 1024)).toLocaleString('pt-BR', { maximumFractionDigits: 1 })} MB`;

/** Lista dos documentos guardados no aparelho: abrir (funciona sem internet) e remover. */
export function OfflineDocuments({ compact = false }: { compact?: boolean }) {
  const docs = useOfflineDocs();
  const remove = useRemoveOffline();
  const list = docs.data ?? [];
  if (compact && list.length === 0) return null;
  const used = list.reduce((sum, d) => sum + d.bytes, 0);
  return (
    <section className={styles.box} aria-labelledby="no-aparelho">
      <h2 id="no-aparelho" className={styles.heading}>
        Guardados no aparelho
      </h2>
      {list.length === 0 ? (
        <p className={styles.muted}>
          Nenhum documento guardado. No menu ⋯ de um documento, toque em "Guardar no aparelho" para ler e ouvir sem internet.
        </p>
      ) : (
        <>
          <ul className={styles.list}>
            {list.map((d) => (
              <li key={d.id} className={styles.item}>
                <Link to={`/documentos/${d.id}`} className={styles.link}>
                  <Icon name="doc" size={18} />
                  <span>{d.title}</span>
                </Link>
                <span className={styles.muted}>{mb(d.bytes)}</span>
                {!compact && (
                  <Button variant="ghost" onClick={() => remove.mutate(d.id)} aria-label={`Remover ${d.title} do aparelho`}>
                    Remover
                  </Button>
                )}
              </li>
            ))}
          </ul>
          <p className={styles.muted}>
            {mb(used)} de {mb(MAX_OFFLINE_BYTES)} usados. Sem internet dá para ler e ouvir; destaques, anotações, chat e análises precisam
            de conexão.
          </p>
        </>
      )}
    </section>
  );
}

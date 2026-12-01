import { Link } from 'react-router-dom';
import { useSession } from '../features/auth/useSession';
import { Alert } from '../components/Alert';
import { Card } from '../components/Card';
import { EmptyState } from '../components/EmptyState';
import { Icon, type IconName } from '../components/Icon';
import { Skeleton } from '../components/Skeleton';
import { DocumentRow } from '../features/documents/DocumentRow';
import { UploadButton } from '../features/documents/UploadButton';
import { UploadTray } from '../features/documents/UploadTray';
import { formatWhen, pagesLabel } from '../features/documents/format';
import { useDocumentList, useRecentDocuments } from '../features/documents/hooks';
import { errorMessage } from '../services/api/errors';
import styles from './HomePage.module.css';

const roadmap: { icon: IconName; title: string; text: string }[] = [
  {
    icon: 'sparkle',
    title: 'Resumos e chat com IA',
    text: 'Pergunte sobre o PDF e receba respostas com a página de onde veio cada informação.',
  },
  { icon: 'search', title: 'Leitura de páginas escaneadas', text: 'Reconhecimento de texto (OCR) para PDFs que são só imagem.' },
];

function greeting(date = new Date()) {
  const hour = date.getHours();
  if (hour < 12) return 'Bom dia';
  if (hour < 18) return 'Boa tarde';
  return 'Boa noite';
}

export function HomePage() {
  const { user } = useSession();
  const firstName = user?.displayName.trim().split(/\s+/)[0] ?? '';
  const recent = useRecentDocuments();
  const latest = useDocumentList({ Sort: 'Created' });
  const latestItems = latest.data?.pages[0]?.items.slice(0, 5) ?? [];
  const total = latest.data?.pages[0]?.totalCount ?? 0;

  return (
    <div className={styles.page}>
      <header className={styles.header}>
        <div>
          <p className={styles.eyebrow}>{greeting()}</p>
          <h1>Olá, {firstName}</h1>
        </div>
        {total > 0 && <UploadButton />}
      </header>

      <UploadTray />

      {recent.data && recent.data.length > 0 && (
        <section aria-labelledby="continuar" className={styles.section}>
          <h2 id="continuar" className={styles.sectionTitle}>
            Continuar lendo
          </h2>
          <ul className={styles.continue}>
            {recent.data.map((doc) => (
              <li key={doc.id}>
                <Link to={`/documentos/${doc.id}`} className={styles.continueCard}>
                  <span className={styles.continueIcon} aria-hidden="true">
                    <Icon name="doc" />
                  </span>
                  <span className={styles.continueText}>
                    <strong>{doc.title}</strong>
                    <span>
                      {[pagesLabel(doc.pageCount), doc.lastOpenedAt && `aberto ${formatWhen(doc.lastOpenedAt)}`]
                        .filter(Boolean)
                        .join(' · ')}
                    </span>
                  </span>
                </Link>
              </li>
            ))}
          </ul>
        </section>
      )}

      {latest.isPending && (
        <Card>
          <div className={styles.skeleton} role="status" aria-label="Carregando">
            <Skeleton width="40%" height={18} />
            <Skeleton height={52} />
            <Skeleton height={52} />
          </div>
        </Card>
      )}

      {latest.isError && <Alert tone="danger">{errorMessage(latest.error)}</Alert>}

      {latest.isSuccess && total === 0 && (
        <Card>
          <EmptyState icon={<Icon name="doc" size={26} />} title="Sua biblioteca está vazia" action={<UploadButton />}>
            Envie um PDF para ler no celular, ouvir em voz alta e continuar de onde parou.
          </EmptyState>
        </Card>
      )}

      {latestItems.length > 0 && (
        <section aria-labelledby="recentes" className={styles.section}>
          <div className={styles.sectionHeader}>
            <h2 id="recentes" className={styles.sectionTitle}>
              Enviados recentemente
            </h2>
            <Link to="/biblioteca" className={styles.more}>
              Ver todos ({total})
            </Link>
          </div>
          <Card className={styles.listCard}>
            {latestItems.map((doc) => (
              <DocumentRow key={doc.id} doc={doc} />
            ))}
          </Card>
        </section>
      )}

      <section aria-labelledby="em-breve" className={styles.section}>
        <h2 id="em-breve" className={styles.sectionTitle}>
          Em breve
        </h2>
        <ul className={styles.grid}>
          {roadmap.map((item) => (
            <li key={item.title} className={styles.item}>
              <span className={styles.itemIcon}>
                <Icon name={item.icon} />
              </span>
              <div>
                <h3>{item.title}</h3>
                <p>{item.text}</p>
              </div>
            </li>
          ))}
        </ul>
      </section>
    </div>
  );
}

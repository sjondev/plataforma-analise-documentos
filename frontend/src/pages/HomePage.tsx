import { Link } from 'react-router-dom';
import { useSession } from '../features/auth/useSession';
import { Alert } from '../components/Alert';
import { OfflineDocuments } from '../features/offline/OfflineDocuments';
import { Card } from '../components/Card';
import { EmptyState } from '../components/EmptyState';
import { Icon } from '../components/Icon';
import { ProgressBar } from '../components/ProgressBar';
import { Skeleton } from '../components/Skeleton';
import { DocumentRow } from '../features/documents/DocumentRow';
import { UploadButton } from '../features/documents/UploadButton';
import { UploadTray } from '../features/documents/UploadTray';
import { formatBytes, formatWhen, pagesLabel } from '../features/documents/format';
import { ActivityList } from '../features/study/ActivityList';
import { activityLink } from '../features/study/activity';
import { useDashboard } from '../features/study/hooks';
import { useDocumentList, useRecentDocuments } from '../features/documents/hooks';
import { errorMessage } from '../services/api/errors';
import styles from './HomePage.module.css';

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
  const dashboard = useDashboard();
  const resume = dashboard.data?.recentActivity.find((item) => activityLink(item));
  const resumeLink = resume ? activityLink(resume) : null;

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

      {resume && resumeLink && (
        <Link to={resumeLink} className={styles.resume}>
          <span className={styles.continueIcon} aria-hidden="true">
            <Icon name="play" />
          </span>
          <span className={styles.continueText}>
            <span>Continuar de onde parei</span>
            <strong>{resume.description}</strong>
            {resume.documentTitle && <span>{resume.documentTitle}</span>}
          </span>
        </Link>
      )}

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

      <Dashboard />
    </div>
  );
}

const STATUS_LABELS: Record<string, string> = {
  Uploaded: 'Recebidos',
  Queued: 'Na fila',
  Processing: 'Processando',
  Ready: 'Prontos',
  Failed: 'Com falha',
};

/** Painel com números reais da conta (nada estimado). */
function Dashboard() {
  const dashboard = useDashboard();
  if (dashboard.isPending) return null;
  if (dashboard.isError)
    return (
      <>
        <Alert tone="danger">{errorMessage(dashboard.error)}</Alert>
        <OfflineDocuments compact />
      </>
    );
  const d = dashboard.data;
  if (d.totalDocuments === 0) return null;
  const study = d.study;
  return (
    <>
      <section aria-labelledby="painel" className={styles.section}>
        <h2 id="painel" className={styles.sectionTitle}>
          Resumo
        </h2>
        <ul className={styles.stats}>
          <li className={styles.stat}>
            <strong>{d.totalDocuments}</strong>
            <span>documentos</span>
            <small>{d.byStatus.map((s) => `${s.count} ${(STATUS_LABELS[s.status] ?? s.status).toLowerCase()}`).join(' · ')}</small>
          </li>
          <li className={styles.stat}>
            <strong>{d.favorites}</strong>
            <span>favoritos</span>
          </li>
          <li className={styles.stat}>
            <strong>{formatBytes(d.storageBytes)}</strong>
            <span>armazenamento usado</span>
            <small>{d.totalPages} páginas</small>
          </li>
          <li className={styles.stat}>
            <Link to="/estudar" className={styles.statLink}>
              <strong>{study.flashcardsDue}</strong>
              <span>flashcards para revisar</span>
              <small>
                {study.flashcards} no total · {study.flashcardsReviewedLast7Days} revisados em 7 dias
              </small>
            </Link>
          </li>
          <li className={styles.stat}>
            <strong>{study.quizAttemptsLast30Days}</strong>
            <span>questionários respondidos (30 dias)</span>
            {study.averageQuizPercentLast30Days != null && <small>média de {study.averageQuizPercentLast30Days}% de acertos</small>}
          </li>
          <li className={styles.stat}>
            <strong>{study.highlights}</strong>
            <span>destaques e anotações</span>
          </li>
          {d.ai.configured && (
            <li className={styles.stat}>
              <strong>US$ {d.ai.spentThisMonthUsd.toFixed(2)}</strong>
              <span>de IA usados no mês</span>
              <small>
                limite US$ {d.ai.monthlyLimitUsd.toFixed(2)} · {d.ai.analysesDone} análises · {d.ai.comparisons} comparações
              </small>
            </li>
          )}
        </ul>
      </section>

      {d.reading.length > 0 && (
        <section aria-labelledby="progresso" className={styles.section}>
          <h2 id="progresso" className={styles.sectionTitle}>
            Progresso de leitura
          </h2>
          <Card className={styles.listCard}>
            <ul className={styles.readingList}>
              {d.reading.map((r) => (
                <li key={r.documentId}>
                  <Link to={`/documentos/${r.documentId}?pagina=${r.currentPage}`} className={styles.reading}>
                    <span className={styles.readingTitle}>
                      <strong>{r.title}</strong>
                      <span>
                        Página {r.currentPage} de {r.pageCount} · {r.percent}% lido
                      </span>
                    </span>
                    <ProgressBar value={r.percent} label={`${r.percent}% de ${r.title} lido`} />
                  </Link>
                </li>
              ))}
            </ul>
          </Card>
        </section>
      )}

      {d.recentActivity.length > 0 && (
        <section aria-labelledby="atividade" className={styles.section}>
          <div className={styles.sectionHeader}>
            <h2 id="atividade" className={styles.sectionTitle}>
              Atividade recente
            </h2>
            <Link to="/estudar" className={styles.more}>
              Ver histórico
            </Link>
          </div>
          <Card className={styles.listCard}>
            <ActivityList items={d.recentActivity} />
          </Card>
        </section>
      )}
    </>
  );
}

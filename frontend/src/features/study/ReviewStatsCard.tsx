import { Alert } from '../../components/Alert';
import { Card } from '../../components/Card';
import { Spinner } from '../../components/Spinner';
import { errorMessage } from '../../services/api/errors';
import { useReviewStats } from './hooks';
import styles from './ReviewStatsCard.module.css';

const DAYS = 30;

/** Desempenho nas revisões dos últimos 30 dias, calculado na API a partir do registro de cada revisão. */
export function ReviewStatsCard() {
  const stats = useReviewStats(DAYS);
  if (stats.isPending) return <Spinner label="Carregando desempenho" />;
  if (stats.isError) return <Alert tone="danger">{errorMessage(stats.error)}</Alert>;

  const s = stats.data;
  if (s.totalReviews === 0) {
    return (
      <Card>
        <p className={styles.empty}>Nenhuma revisão nos últimos {DAYS} dias. O desempenho aparece aqui depois da primeira.</p>
      </Card>
    );
  }

  const tiles = [
    { label: 'Revisões', value: s.totalReviews.toLocaleString('pt-BR') },
    { label: 'Lembrou', value: `${s.rememberedPercent ?? 0}%`, hint: `${s.remembered} de ${s.totalReviews}` },
    { label: 'Cartões diferentes', value: s.cardsReviewed.toLocaleString('pt-BR') },
    { label: 'Dias seguidos', value: s.streakDays.toLocaleString('pt-BR') },
  ];
  return (
    <Card>
      <dl className={styles.tiles}>
        {tiles.map((t) => (
          <div key={t.label} className={styles.tile}>
            <dt>{t.label}</dt>
            <dd>
              <span className={styles.value}>{t.value}</span>
              {t.hint && <span className={styles.hint}>{t.hint}</span>}
            </dd>
          </div>
        ))}
      </dl>
      <p className={styles.grades}>
        Notas: {s.byGrade.Easy ?? 0} fácil, {s.byGrade.Good ?? 0} bom, {s.byGrade.Hard ?? 0} difícil e {s.byGrade.Again ?? 0} errei.
      </p>
    </Card>
  );
}

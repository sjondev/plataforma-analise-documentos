import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Spinner } from '../../components/Spinner';
import { errorMessage } from '../../services/api/errors';
import { documentKeys } from '../documents/hooks';
import type { DocumentItem } from '../documents/api';
import * as ai from './api';
import type { PageCoverage, VisualElement } from './api';
import { aiKeys, useAiStatus } from './hooks';
import styles from './Assistant.module.css';

const KIND: Record<string, string> = {
  Chart: 'Gráfico',
  Table: 'Tabela',
  Diagram: 'Diagrama',
  Flowchart: 'Fluxograma',
  Image: 'Imagem',
  Formula: 'Fórmula',
  Annotation: 'Anotação',
  Other: 'Outro',
};

const VISUAL: Record<string, string> = {
  NotNeeded: 'Sem elementos visuais',
  Pending: 'Aguardando análise visual',
  Done: 'Elementos visuais analisados',
  Failed: 'Análise visual falhou',
  Unavailable: 'Análise visual indisponível',
};

/** Relatório de cobertura: o que foi lido em cada página, por qual meio, e o que ficou de fora (nada some em silêncio). */
export function CoverageView({ doc, onOpenPage }: { doc: DocumentItem; onOpenPage: (page: number) => void }) {
  const client = useQueryClient();
  const [showAll, setShowAll] = useState(false);
  const aiStatus = useAiStatus();
  const aiReady = aiStatus.data?.configured === true;
  const coverage = useQuery({ queryKey: aiKeys.coverage(doc.id), queryFn: () => ai.getCoverage(doc.id), enabled: doc.status === 'Ready' });
  const elements = useQuery({ queryKey: aiKeys.elements(doc.id), queryFn: () => ai.getElements(doc.id), enabled: doc.status === 'Ready' });

  const refresh = () => {
    void client.invalidateQueries({ queryKey: documentKeys.detail(doc.id) });
    void client.invalidateQueries({ queryKey: aiKeys.coverage(doc.id) });
  };
  const reanalyze = useMutation({ mutationFn: () => ai.reanalyzeVisuals(doc.id), onSuccess: refresh });
  const reindex = useMutation({ mutationFn: () => ai.reindex(doc.id), onSuccess: refresh });

  if (doc.status !== 'Ready') {
    return (
      <div className={styles.section}>
        <Alert tone="info">O relatório aparece quando o processamento do documento terminar.</Alert>
      </div>
    );
  }
  if (coverage.isLoading) {
    return (
      <div className={styles.section} role="status">
        <Spinner size={20} />
      </div>
    );
  }
  if (coverage.isError || !coverage.data) {
    return (
      <div className={styles.section}>
        <Alert tone="danger">{errorMessage(coverage.error)}</Alert>
      </div>
    );
  }

  const c = coverage.data;
  const byPage = new Map<number, VisualElement[]>();
  for (const e of elements.data ?? []) byPage.set(e.page, [...(byPage.get(e.page) ?? []), e]);
  const notable = c.pages.filter((p) => p.textLimitation || p.visualLimitation || p.textSource === 'Ocr' || byPage.has(p.number));
  const pages = showAll ? c.pages : notable;
  const visualRunning = c.visualStatus === 'Running';

  return (
    <div className={styles.section}>
      <div className={styles.stats}>
        <Stat value={c.pageCount} label="páginas" />
        <Stat value={c.pagesWithText - c.pagesFromOcr} label="com texto selecionável" />
        <Stat value={c.pagesFromOcr} label="lidas por OCR" />
        <Stat value={c.pagesWithoutText} label="sem texto reconhecível" />
        <Stat value={c.elementCount} label="gráficos, tabelas e figuras" />
        <Stat value={c.chunkCount} label="trechos na busca" />
      </div>

      {c.pagesFailed > 0 && (
        <Alert tone="danger">
          {c.pagesFailed === 1 ? '1 página não pôde ser lida.' : `${c.pagesFailed} páginas não puderam ser lidas.`}
        </Alert>
      )}
      {visualRunning && (
        <div className={styles.row} role="status">
          <Spinner size={16} />
          <span className={styles.muted}>
            Analisando gráficos e tabelas ({c.pagesVisualDone} de {c.pagesWithVisuals} páginas)…
          </span>
        </div>
      )}
      {c.visualStatusReason && !visualRunning && <Alert tone="warning">{c.visualStatusReason}</Alert>}
      {c.pagesVisualMissing > 0 && !visualRunning && aiStatus.data && !aiReady && (
        <p className={styles.small}>Quando a IA for configurada, volte aqui para analisar os gráficos e tabelas que faltam.</p>
      )}
      {c.indexStatus === 'Failed' && (
        <Alert tone="warning">A busca deste documento não foi preparada. O chat não funciona até refazer o índice.</Alert>
      )}

      <div className={styles.row}>
        {c.pagesVisualMissing > 0 && !visualRunning && aiReady && (
          <Button variant="secondary" loading={reanalyze.isPending} onClick={() => reanalyze.mutate()}>
            Analisar gráficos e tabelas de novo
          </Button>
        )}
        <Button variant="ghost" loading={reindex.isPending} disabled={c.indexStatus === 'Indexing'} onClick={() => reindex.mutate()}>
          {c.indexStatus === 'Indexing' ? 'Preparando a busca…' : 'Refazer índice de busca'}
        </Button>
      </div>
      {(reanalyze.isError || reindex.isError) && <Alert tone="danger">{errorMessage(reanalyze.error ?? reindex.error)}</Alert>}

      <div className={styles.row}>
        <h3 className={styles.small}>{showAll ? 'Todas as páginas' : 'Páginas com OCR, elementos visuais ou limitações'}</h3>
        <Button variant="ghost" onClick={() => setShowAll((s) => !s)}>
          {showAll ? 'Mostrar só as relevantes' : 'Mostrar todas'}
        </Button>
      </div>
      {pages.length === 0 && <p className={styles.muted}>Todas as páginas têm texto selecionável e nenhum elemento visual relevante.</p>}
      <ul className={styles.pages}>
        {pages.map((p) => (
          <PageRow key={p.number} page={p} elements={byPage.get(p.number) ?? []} onOpenPage={onOpenPage} />
        ))}
      </ul>
    </div>
  );
}

function Stat({ value, label }: { value: number; label: string }) {
  return (
    <div className={styles.stat}>
      <strong>{value.toLocaleString('pt-BR')}</strong>
      <span>{label}</span>
    </div>
  );
}

function PageRow({ page, elements, onOpenPage }: { page: PageCoverage; elements: VisualElement[]; onOpenPage: (page: number) => void }) {
  return (
    <li className={styles.pageItem}>
      <div className={styles.row}>
        <button type="button" className={styles.pageRef} onClick={() => onOpenPage(page.number)}>
          p. {page.number}
        </button>
        <span className={styles.small}>
          {page.textSource === 'Ocr'
            ? `Texto por OCR (${Math.round(page.ocrConfidence ?? 0)}% de confiança)`
            : page.textSource === 'TextLayer'
              ? `${page.wordCount} palavras`
              : 'Sem texto'}
          {' · '}
          {VISUAL[page.visualStatus] ?? page.visualStatus}
        </span>
      </div>
      {page.textLimitation && <p className={styles.small}>{page.textLimitation}</p>}
      {page.visualLimitation && <p className={styles.small}>{page.visualLimitation}</p>}
      {elements.map((e) => (
        <ElementCard key={e.id} element={e} />
      ))}
    </li>
  );
}

function ElementCard({ element: e }: { element: VisualElement }) {
  return (
    <div className={styles.element}>
      <strong>
        {KIND[e.kind] ?? e.kind}
        {e.title ? `: ${e.title}` : ''}
      </strong>
      <p>{e.explanation}</p>
      {e.continuesFromPreviousPage && <p className={styles.small}>Continua da página anterior.</p>}
      {e.hasApproximateValues && <p className={styles.small}>Valores aproximados, lidos visualmente do gráfico.</p>}
      {e.facts.length > 0 && (
        <div>
          <span className={styles.small}>O que o elemento mostra</span>
          <ul>
            {e.facts.map((f, i) => (
              <li key={i}>{f}</li>
            ))}
          </ul>
        </div>
      )}
      {e.interpretation.length > 0 && (
        <div>
          <span className={styles.small}>Interpretação da IA</span>
          <ul>
            {e.interpretation.map((f, i) => (
              <li key={i}>{f}</li>
            ))}
          </ul>
        </div>
      )}
      {e.table && e.table.rows.length > 0 && (
        <div className={styles.tableWrap}>
          <table>
            {e.table.headers.length > 0 && (
              <thead>
                <tr>
                  {e.table.headers.map((h, i) => (
                    <th key={i}>{h}</th>
                  ))}
                </tr>
              </thead>
            )}
            <tbody>
              {e.table.rows.map((row, i) => (
                <tr key={i}>
                  {row.map((cell, j) => (
                    <td key={j}>{cell === '' ? <span className={styles.empty}>vazio</span> : cell}</td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {e.chart && e.chart.series.length > 0 && (
        <div className={styles.tableWrap}>
          <table>
            <caption className={styles.small}>
              {e.chart.chartType}
              {e.chart.yAxis?.unit ? ` (${e.chart.yAxis.unit})` : ''}
            </caption>
            <tbody>
              {e.chart.series.map((s, i) => (
                <tr key={i}>
                  <th>{s.name}</th>
                  {s.points.map((p, j) => (
                    <td key={j}>
                      {p.label}: {p.value}
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {e.formula && <code>{e.formula.latex}</code>}
      <p className={styles.small}>
        {e.model} · {e.promptVersion}
      </p>
    </div>
  );
}

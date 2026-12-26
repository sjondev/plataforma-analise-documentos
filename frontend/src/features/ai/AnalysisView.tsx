import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Icon } from '../../components/Icon';
import { ProgressBar } from '../../components/ProgressBar';
import { errorMessage } from '../../services/api/errors';
import type { DocumentItem } from '../documents/api';
import * as ai from './api';
import type { Analysis, AnalysisMode } from './api';
import { aiKeys, useAiStatus, type AnalysisProgress } from './hooks';
import { RichText } from './RichText';
import { splitAnswerKey } from './answerKey';
import { ExportButtons } from '../study/ExportButtons';
import { exportUrls } from '../study/api';
import styles from './Assistant.module.css';

const MODES: { mode: AnalysisMode; label: string; description: string }[] = [
  { mode: 'Quick', label: 'Rápido', description: 'Os pontos principais em poucos tópicos' },
  { mode: 'Detailed', label: 'Detalhado', description: 'Capítulo por capítulo, sem pular partes' },
  { mode: 'Executive', label: 'Executivo', description: 'Decisões, riscos, números e próximos passos' },
  { mode: 'Technical', label: 'Técnico', description: 'Métodos, dados, fórmulas e limitações' },
  { mode: 'Critical', label: 'Crítico', description: 'Pontos fortes, lacunas e contradições' },
  { mode: 'Custom', label: 'Personalizado', description: 'Você diz o que quer analisar' },
  { mode: 'Study', label: 'Estudo', description: 'Explicações, exemplos, glossário e revisão' },
];

const label = (mode: AnalysisMode) => MODES.find((m) => m.mode === mode)?.label ?? mode;

/** Modos de análise do documento inteiro, com histórico. Páginas citadas no resultado abrem o PDF. */
export function AnalysisView({ doc, onOpenPage }: { doc: DocumentItem; onOpenPage: (page: number) => void }) {
  const client = useQueryClient();
  const status = useAiStatus();
  const [mode, setMode] = useState<AnalysisMode>('Quick');
  const [instruction, setInstruction] = useState('');
  const [openId, setOpenId] = useState<string | null>(null);

  const analyses = useQuery({
    queryKey: aiKeys.analyses(doc.id),
    queryFn: () => ai.listAnalyses(doc.id),
    // Atualiza enquanto houver análise em andamento (o tempo real acelera, mas não é obrigatório).
    refetchInterval: (query) => (query.state.data?.some((a) => a.status === 'Queued' || a.status === 'Running') ? 4000 : false),
  });

  const run = useMutation({
    mutationFn: () => ai.requestAnalysis(doc.id, mode, mode === 'Custom' || mode === 'Study' ? instruction.trim() || null : null),
    onSuccess: (analysis) => {
      setOpenId(analysis.id);
      void client.invalidateQueries({ queryKey: aiKeys.analyses(doc.id) });
      void client.invalidateQueries({ queryKey: aiKeys.status });
    },
  });

  const remove = useMutation({
    mutationFn: (id: string) => ai.deleteAnalysis(doc.id, id),
    onSuccess: (_r, id) => {
      if (openId === id) setOpenId(null);
      void client.invalidateQueries({ queryKey: aiKeys.analyses(doc.id) });
    },
  });

  const notConfigured = status.data && !status.data.configured;
  const notReady = doc.status !== 'Ready';
  const opened = analyses.data?.find((a) => a.id === openId);

  return (
    <div className={styles.section}>
      {notConfigured && (
        <Alert tone="warning" title="IA não configurada">
          {status.data?.reason ?? 'O servidor ainda não tem um provedor de IA configurado.'}
        </Alert>
      )}
      {notReady && <Alert tone="info">As análises ficam disponíveis quando o processamento do documento terminar.</Alert>}

      <div className={styles.modes} role="group" aria-label="Modo de análise">
        {MODES.map((m) => (
          <button key={m.mode} type="button" className={styles.mode} aria-pressed={mode === m.mode} onClick={() => setMode(m.mode)}>
            <strong>{m.label}</strong>
            <span>{m.description}</span>
          </button>
        ))}
      </div>

      {mode === 'Study' && (
        <label>
          <span className={styles.small}>Assunto (opcional)</span>
          <input
            className={styles.input}
            maxLength={2000}
            value={instruction}
            placeholder="Ex.: capítulo 2, juros compostos. Em branco: o documento inteiro"
            onChange={(e) => setInstruction(e.target.value)}
          />
        </label>
      )}

      {mode === 'Custom' && (
        <label>
          <span className={styles.small}>O que você quer saber?</span>
          <textarea
            className={styles.instruction}
            maxLength={2000}
            value={instruction}
            placeholder="Ex.: liste todas as obrigações do contratante com os prazos"
            onChange={(e) => setInstruction(e.target.value)}
          />
        </label>
      )}

      <Button
        icon={<Icon name="sparkle" size={18} />}
        loading={run.isPending}
        disabled={Boolean(notConfigured) || notReady || (mode === 'Custom' && !instruction.trim())}
        onClick={() => run.mutate()}
      >
        Gerar análise {label(mode).toLowerCase()}
      </Button>
      {run.isError && <Alert tone="danger">{errorMessage(run.error)}</Alert>}
      {doc.visualStatus === 'Running' && (
        <p className={styles.small}>
          A análise de gráficos e tabelas ainda está em andamento; uma análise feita agora pode não incluir tudo.
        </p>
      )}

      {opened && <AnalysisResult analysis={opened} documentId={doc.id} onOpenPage={onOpenPage} />}

      {analyses.data && analyses.data.length > 0 && (
        <>
          <h3 className={styles.small}>Histórico</h3>
          <ul className={styles.history}>
            {analyses.data.map((a) => (
              <li key={a.id} className={styles.historyItem}>
                <button type="button" onClick={() => setOpenId(a.id)} aria-current={a.id === openId || undefined}>
                  <strong>
                    {label(a.mode)}
                    {a.instruction ? `: ${a.instruction}` : ''}
                  </strong>
                  <span className={styles.small}>
                    {new Date(a.createdAt).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' })} · {statusText(a)}
                  </span>
                </button>
                <Button
                  variant="ghost"
                  aria-label="Excluir análise"
                  title="Excluir análise"
                  icon={<Icon name="trash" size={18} />}
                  disabled={a.status === 'Running' || a.status === 'Queued'}
                  loading={remove.isPending && remove.variables === a.id}
                  onClick={() => remove.mutate(a.id)}
                >
                  <span className="sr-only">Excluir</span>
                </Button>
              </li>
            ))}
          </ul>
        </>
      )}
    </div>
  );
}

function statusText(a: Analysis) {
  if (a.status === 'Done') return a.fromCache ? 'Pronta (reaproveitada, sem custo)' : 'Pronta';
  if (a.status === 'Failed') return 'Falhou';
  return a.status === 'Queued' ? 'Na fila' : 'Gerando…';
}

function AnalysisResult({
  analysis,
  documentId,
  onOpenPage,
}: {
  analysis: Analysis;
  documentId: string;
  onOpenPage: (page: number) => void;
}) {
  const progress = useQuery<AnalysisProgress | null>({
    queryKey: aiKeys.progress(analysis.id),
    queryFn: () => null,
    enabled: false,
    initialData: null,
  }).data;

  return (
    <article className={styles.result} aria-busy={analysis.status === 'Queued' || analysis.status === 'Running'}>
      <div className={styles.row}>
        <strong>{label(analysis.mode)}</strong>
        <span className={styles.badge}>{statusText(analysis)}</span>
      </div>
      {(analysis.status === 'Queued' || analysis.status === 'Running') && (
        <>
          <ProgressBar value={progress?.percent} label="Gerando análise" />
          <p className={styles.small}>
            {progress?.step ?? 'Documentos longos são lidos por partes; pode levar alguns minutos.'} Você pode sair desta tela: a análise
            continua e fica salva no histórico.
          </p>
        </>
      )}
      {analysis.status === 'Failed' && <Alert tone="danger">{analysis.failureReason ?? 'A análise falhou.'}</Alert>}
      {analysis.status === 'Done' && analysis.result && (
        <>
          {analysis.mode === 'Study' ? (
            <StudyMaterial text={analysis.result} onOpenPage={onOpenPage} />
          ) : (
            <RichText text={analysis.result} onPage={onOpenPage} />
          )}
          <p className={styles.small}>
            Gerado por {analysis.model} · prompt {analysis.promptVersion}. Confira as páginas citadas: a IA pode errar.
          </p>
          <ExportButtons urlFor={(format) => exportUrls.analysis(documentId, analysis.id, format)} />
        </>
      )}
    </article>
  );
}

/** Material de estudo com o gabarito escondido até a pessoa pedir, para tentar responder antes. */
export function StudyMaterial({ text, onOpenPage }: { text: string; onOpenPage: (page: number) => void }) {
  const [showKey, setShowKey] = useState(false);
  const { body, answerKey } = splitAnswerKey(text);
  return (
    <>
      <RichText text={body} onPage={onOpenPage} />
      {answerKey && (
        <section aria-label="Gabarito">
          <Button variant="secondary" aria-expanded={showKey} onClick={() => setShowKey((v) => !v)}>
            {showKey ? 'Esconder gabarito' : 'Mostrar gabarito'}
          </Button>
          {showKey && (
            <>
              <h2>Gabarito</h2>
              <RichText text={answerKey} onPage={onOpenPage} />
            </>
          )}
        </section>
      )}
    </>
  );
}

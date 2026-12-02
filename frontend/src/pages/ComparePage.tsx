import { useMemo, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert } from '../components/Alert';
import { Button } from '../components/Button';
import { Card } from '../components/Card';
import { Icon } from '../components/Icon';
import { ProgressBar } from '../components/ProgressBar';
import { Spinner } from '../components/Spinner';
import { useAiStatus } from '../features/ai/hooks';
import { RichText } from '../features/ai/RichText';
import { useDocumentList } from '../features/documents/hooks';
import { ExportButtons } from '../features/study/ExportButtons';
import * as study from '../features/study/api';
import type { Comparison } from '../features/study/api';
import { isRunning, studyKeys, useComparisons, useJobProgress, useStudyRealtime } from '../features/study/hooks';
import { useDebounced } from '../hooks/useDebounced';
import { errorMessage } from '../services/api/errors';
import styles from './ComparePage.module.css';

const MAX = 5;

/** Comparar documentos: diferenças, pontos em comum e contradições, com referência ao documento e à página. */
export function ComparePage() {
  useStudyRealtime();
  const client = useQueryClient();
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const openId = params.get('id');
  const status = useAiStatus();
  const [search, setSearch] = useState('');
  const debounced = useDebounced(search.trim());
  const documents = useDocumentList({ Status: 'Ready', Sort: 'LastOpened', Search: debounced || undefined });
  const options = useMemo(() => documents.data?.pages.flatMap((p) => p.items) ?? [], [documents.data]);
  const [selected, setSelected] = useState<{ id: string; title: string }[]>([]);
  const [instruction, setInstruction] = useState('');
  const comparisons = useComparisons();

  const create = useMutation({
    mutationFn: () =>
      study.createComparison(
        selected.map((d) => d.id),
        instruction.trim() || null,
      ),
    onSuccess: (comparison) => {
      setSelected([]);
      setInstruction('');
      void client.invalidateQueries({ queryKey: studyKeys.comparisons });
      setParams({ id: comparison.id });
    },
  });

  const toggle = (doc: { id: string; title: string }) =>
    setSelected((current) =>
      current.some((d) => d.id === doc.id) ? current.filter((d) => d.id !== doc.id) : current.length >= MAX ? current : [...current, doc],
    );
  const notConfigured = status.data && !status.data.configured;

  return (
    <div className={styles.page}>
      <header>
        <h1>Comparar documentos</h1>
        <p className={styles.subtitle}>
          Escolha de 2 a 5 documentos. A IA aponta diferenças, pontos em comum e contradições, citando cada documento e página.
        </p>
      </header>

      {openId ? (
        <ComparisonDetail
          id={openId}
          onBack={() => setParams({})}
          onOpen={(documentId, page) => navigate(`/documentos/${documentId}?pagina=${page}`)}
        />
      ) : (
        <>
          <Card>
            <div className={styles.form}>
              {notConfigured && <Alert tone="warning">{status.data?.reason ?? 'A IA não está configurada no servidor.'}</Alert>}
              <label className={styles.search}>
                <Icon name="search" size={18} />
                <span className="sr-only">Buscar documento</span>
                <input type="search" value={search} placeholder="Buscar documento pelo nome" onChange={(e) => setSearch(e.target.value)} />
              </label>
              {documents.isPending && <Spinner label="Carregando documentos" />}
              {documents.isSuccess && options.length === 0 && <p className={styles.muted}>Nenhum documento pronto encontrado.</p>}
              <ul className={styles.options}>
                {options.slice(0, 30).map((doc) => {
                  const checked = selected.some((d) => d.id === doc.id);
                  return (
                    <li key={doc.id}>
                      <label className={styles.option}>
                        <input
                          type="checkbox"
                          checked={checked}
                          disabled={!checked && selected.length >= MAX}
                          onChange={() => toggle({ id: doc.id, title: doc.title })}
                        />
                        <span>{doc.title}</span>
                        {checked && <span className={styles.label}>D{selected.findIndex((d) => d.id === doc.id) + 1}</span>}
                      </label>
                    </li>
                  );
                })}
              </ul>
              <label>
                <span className={styles.muted}>Foco da comparação (opcional)</span>
                <textarea
                  className={styles.textarea}
                  value={instruction}
                  maxLength={2000}
                  placeholder="Ex.: prazos, multas e obrigações de cada parte"
                  onChange={(e) => setInstruction(e.target.value)}
                />
              </label>
              {create.isError && <Alert tone="danger">{errorMessage(create.error)}</Alert>}
              <Button
                icon={<Icon name="compare" size={18} />}
                loading={create.isPending}
                disabled={selected.length < 2 || Boolean(notConfigured)}
                onClick={() => create.mutate()}
              >
                Comparar {selected.length >= 2 ? `${selected.length} documentos` : ''}
              </Button>
              {selected.length < 2 && <p className={styles.muted}>Selecione pelo menos 2 documentos.</p>}
            </div>
          </Card>

          <section aria-labelledby="historico-comparacoes" className={styles.history}>
            <h2 id="historico-comparacoes">Comparações feitas</h2>
            {comparisons.isPending && <Spinner label="Carregando comparações" />}
            {comparisons.data?.length === 0 && <p className={styles.muted}>Nenhuma comparação ainda.</p>}
            <ul className={styles.list}>
              {comparisons.data?.map((c) => (
                <li key={c.id}>
                  <button type="button" className={styles.item} onClick={() => setParams({ id: c.id })}>
                    <strong>{c.documents.map((d) => d.title ?? 'documento apagado').join(' × ')}</strong>
                    <span className={styles.muted}>
                      {new Date(c.createdAt).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' })} · {statusText(c)}
                      {c.instruction ? ` · foco: ${c.instruction}` : ''}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          </section>
        </>
      )}
    </div>
  );
}

function statusText(c: Comparison) {
  if (c.status === 'Done') return c.fromCache ? 'Pronta (reaproveitada, sem custo)' : 'Pronta';
  if (c.status === 'Failed') return 'Falhou';
  return c.status === 'Queued' ? 'Na fila' : 'Comparando…';
}

function ComparisonDetail({ id, onBack, onOpen }: { id: string; onBack: () => void; onOpen: (documentId: string, page: number) => void }) {
  const client = useQueryClient();
  const comparison = useQuery({
    queryKey: studyKeys.comparison(id),
    queryFn: () => study.getComparison(id),
    refetchInterval: (query) => (query.state.data && isRunning(query.state.data.status) ? 4000 : false),
  });
  const progress = useJobProgress(id);
  const remove = useMutation({
    mutationFn: () => study.deleteComparison(id),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: studyKeys.comparisons });
      onBack();
    },
  });

  return (
    <Card>
      <div className={styles.form}>
        <div className={styles.row}>
          <Button variant="ghost" icon={<Icon name="arrowLeft" size={18} />} onClick={onBack}>
            Voltar
          </Button>
          <Button variant="ghost" icon={<Icon name="trash" size={18} />} loading={remove.isPending} onClick={() => remove.mutate()}>
            Excluir
          </Button>
        </div>
        {comparison.isPending && <Spinner label="Carregando comparação" />}
        {comparison.isError && <Alert tone="danger">{errorMessage(comparison.error)}</Alert>}
        {comparison.data && (
          <>
            <ul className={styles.docs}>
              {comparison.data.documents.map((d) => (
                <li key={d.documentId}>
                  <span className={styles.label}>{d.label}</span> {d.title ?? 'documento apagado'}
                </li>
              ))}
            </ul>
            {comparison.data.instruction && <p className={styles.muted}>Foco: {comparison.data.instruction}</p>}
            {isRunning(comparison.data.status) && (
              <div role="status">
                <ProgressBar value={progress?.percent} label="Comparando" />
                <p className={styles.muted}>
                  {progress?.step ?? 'Lendo os documentos. Pode levar alguns minutos; você pode sair desta tela.'}
                </p>
              </div>
            )}
            {comparison.data.status === 'Failed' && <Alert tone="danger">{comparison.data.failureReason ?? 'A comparação falhou.'}</Alert>}
            {comparison.data.status === 'Done' && comparison.data.result && (
              <>
                <RichText
                  text={comparison.data.result}
                  onDocPage={(n, page) => {
                    const doc = comparison.data!.documents[n - 1];
                    if (doc) onOpen(doc.documentId, page);
                  }}
                />
                <p className={styles.muted}>
                  Gerado por {comparison.data.model} · prompt {comparison.data.promptVersion}. Toque numa referência (ex.: D1 p. 3) para
                  abrir o documento na página. Confira antes de usar: a IA pode errar.
                </p>
                <ExportButtons urlFor={(format) => study.exportUrls.comparison(id, format)} />
              </>
            )}
            {remove.isError && <Alert tone="danger">{errorMessage(remove.error)}</Alert>}
          </>
        )}
      </div>
    </Card>
  );
}

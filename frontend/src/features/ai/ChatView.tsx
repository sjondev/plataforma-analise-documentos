import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert } from '../../components/Alert';
import { Dialog } from '../../components/Dialog';
import { Button } from '../../components/Button';
import { Icon } from '../../components/Icon';
import { Spinner } from '../../components/Spinner';
import { errorMessage } from '../../services/api/errors';
import { documentKeys } from '../documents/hooks';
import type { DocumentItem } from '../documents/api';
import * as ai from './api';
import type { ChatMessage, Citation } from './api';
import { aiKeys, useAiStatus } from './hooks';
import { RichText } from './RichText';
import styles from './Assistant.module.css';

interface Pending {
  question: string;
  answer: string;
  sources: Citation[];
  semanticAvailable: boolean;
  error: string | null;
}

const GROUNDING: Record<string, { label: string; warn: boolean } | undefined> = {
  Partial: { label: 'Parte da resposta não está nos documentos', warn: true },
  NotFound: { label: 'Não encontrado nos documentos', warn: true },
  Unanswered: { label: 'Sem resposta', warn: true },
};

/** Chat sobre o documento aberto, com referências clicáveis que abrem a página no PDF. */
export function ChatView({ doc, onOpenPage }: { doc: DocumentItem; onOpenPage: (page: number) => void }) {
  const client = useQueryClient();
  const status = useAiStatus();
  const conversations = useQuery({ queryKey: aiKeys.conversations(doc.id), queryFn: () => ai.listConversations(doc.id) });
  const [selected, setSelected] = useState<string | null | undefined>(undefined);
  const conversationId = selected === undefined ? (conversations.data?.[0]?.id ?? null) : selected;
  const conversation = useQuery({
    queryKey: aiKeys.conversation(conversationId ?? ''),
    queryFn: () => ai.getConversation(conversationId!),
    enabled: Boolean(conversationId),
  });

  const [question, setQuestion] = useState('');
  const [pending, setPending] = useState<Pending | null>(null);
  const [active, setActive] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const abort = useRef<AbortController | null>(null);
  const bottom = useRef<HTMLDivElement>(null);

  useEffect(() => () => abort.current?.abort(), []);
  useEffect(() => {
    bottom.current?.scrollIntoView?.({ block: 'end' });
  }, [pending?.answer, conversation.data?.messages.length]);

  const prepare = useMutation({
    mutationFn: () => ai.reindex(doc.id),
    onSuccess: () => void client.invalidateQueries({ queryKey: documentKeys.detail(doc.id) }),
  });

  const remove = useMutation({
    mutationFn: (id: string) => ai.deleteConversation(id),
    onSuccess: () => {
      setConfirmDelete(false);
      setSelected(null);
      void client.invalidateQueries({ queryKey: aiKeys.conversations(doc.id) });
    },
  });

  const send = async () => {
    const text = question.trim();
    if (!text || pending) return;
    setQuestion('');
    setPending({ question: text, answer: '', sources: [], semanticAvailable: true, error: null });
    const controller = new AbortController();
    abort.current = controller;
    try {
      let id = conversationId;
      if (!id) {
        id = (await ai.createConversation([doc.id])).id;
        setSelected(id);
      }
      await ai.askQuestion(
        id,
        text,
        (event) =>
          setPending((p) => {
            if (!p) return p;
            if (event.type === 'sources') return { ...p, sources: event.sources, semanticAvailable: event.semanticSearchAvailable };
            if (event.type === 'delta') return { ...p, answer: p.answer + event.text };
            if (event.type === 'error') return { ...p, error: event.message };
            return p;
          }),
        controller.signal,
      );
      await Promise.all([
        client.invalidateQueries({ queryKey: aiKeys.conversation(id) }),
        client.invalidateQueries({ queryKey: aiKeys.conversations(doc.id) }),
      ]);
      setPending(null);
    } catch (error) {
      if (controller.signal.aborted) {
        // A pergunta e o que chegou da resposta ficam salvos; recarrega a conversa.
        setPending(null);
        if (conversationId) void client.invalidateQueries({ queryKey: aiKeys.conversation(conversationId) });
      } else {
        setPending((p) => (p ? { ...p, error: errorMessage(error) } : p));
      }
    } finally {
      abort.current = null;
      void client.invalidateQueries({ queryKey: aiKeys.status });
    }
  };

  const openCitation = (citations: Citation[], n: number, key: string) => {
    const citation = citations.find((c) => c.number === n);
    if (!citation) return;
    setActive(`${key}:${n}`);
    onOpenPage(citation.page);
  };

  const indexStatus = doc.indexStatus;
  const blocked =
    status.data && !status.data.configured ? (
      <Alert tone="warning" title="IA não configurada">
        {status.data.reason ?? 'O servidor ainda não tem um provedor de IA configurado.'}
      </Alert>
    ) : doc.status !== 'Ready' ? (
      <Alert tone="info">O chat fica disponível quando o processamento do documento terminar.</Alert>
    ) : indexStatus === 'Indexing' ? (
      <div className={styles.row} role="status">
        <Spinner size={18} /> <span className={styles.muted}>Preparando a busca deste documento…</span>
      </div>
    ) : indexStatus !== 'Indexed' ? (
      <Alert tone="warning" title="A busca deste documento ainda não foi preparada">
        <p>{doc.status === 'Ready' && indexStatus === 'Failed' ? 'A última tentativa falhou.' : 'O chat precisa do índice de busca.'}</p>
        <Button variant="secondary" loading={prepare.isPending} onClick={() => prepare.mutate()}>
          Preparar busca
        </Button>
        {prepare.isError && <p>{errorMessage(prepare.error)}</p>}
      </Alert>
    ) : null;

  const messages = conversationId ? (conversation.data?.messages ?? []) : [];
  const usage = status.data?.usage;

  return (
    <div className={styles.chat}>
      <div className={styles.chatHeader}>
        <label className="sr-only" htmlFor="conversation">
          Conversa
        </label>
        <select
          id="conversation"
          value={conversationId ?? ''}
          onChange={(e) => setSelected(e.target.value || null)}
          disabled={Boolean(pending)}
        >
          <option value="">Nova conversa</option>
          {conversations.data?.map((c) => (
            <option key={c.id} value={c.id}>
              {c.title || 'Conversa sem título'}
            </option>
          ))}
        </select>
        {conversationId && (
          <Button
            variant="ghost"
            aria-label="Excluir conversa"
            title="Excluir conversa"
            icon={<Icon name="trash" size={18} />}
            disabled={Boolean(pending)}
            onClick={() => setConfirmDelete(true)}
          >
            <span className="sr-only">Excluir</span>
          </Button>
        )}
      </div>

      <div className={styles.messages} aria-live="polite">
        {blocked}
        {!blocked && messages.length === 0 && !pending && (
          <div className={styles.muted}>
            <p>
              Pergunte qualquer coisa sobre este documento. As respostas citam as páginas usadas; toque numa referência para abrir a página.
            </p>
            <p className={styles.small}>Dica: cite páginas na pergunta (&quot;o que diz a página 15?&quot;).</p>
          </div>
        )}
        {conversation.isLoading && conversationId && <Spinner size={20} />}
        {messages.map((m) =>
          m.role === 'User' ? (
            <p key={m.id} className={styles.question}>
              {m.content}
            </p>
          ) : (
            <Answer key={m.id} message={m} active={active} onCitation={(n) => openCitation(m.citations, n, m.id)} />
          ),
        )}
        {pending && (
          <>
            <p className={styles.question}>{pending.question}</p>
            <div className={styles.answer}>
              {!pending.semanticAvailable && (
                <span className={`${styles.badge} ${styles.badgeWarn}`}>Busca semântica fora do ar: usando só palavras-chave</span>
              )}
              {pending.answer ? (
                <RichText text={pending.answer} onCitation={(n) => openCitation(pending.sources, n, 'pending')} />
              ) : (
                !pending.error && (
                  <div className={styles.row} role="status">
                    <Spinner size={16} /> <span className={styles.muted}>Procurando nos documentos…</span>
                  </div>
                )
              )}
              {pending.error && <Alert tone="danger">{pending.error}</Alert>}
            </div>
          </>
        )}
        <div ref={bottom} />
      </div>

      <form
        className={styles.composer}
        onSubmit={(e) => {
          e.preventDefault();
          void send();
        }}
      >
        <label className="sr-only" htmlFor="question">
          Sua pergunta
        </label>
        <textarea
          id="question"
          rows={1}
          value={question}
          maxLength={4000}
          placeholder={blocked ? 'Chat indisponível' : 'Pergunte sobre o documento…'}
          disabled={Boolean(blocked)}
          onChange={(e) => setQuestion(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && !e.shiftKey) {
              e.preventDefault();
              void send();
            }
          }}
        />
        {pending && !pending.error ? (
          <Button type="button" variant="secondary" onClick={() => abort.current?.abort()}>
            Parar
          </Button>
        ) : (
          <Button type="submit" disabled={Boolean(blocked) || !question.trim()}>
            Enviar
          </Button>
        )}
      </form>
      <Dialog
        open={confirmDelete}
        onClose={() => setConfirmDelete(false)}
        title="Excluir conversa?"
        footer={
          <>
            <Button variant="secondary" onClick={() => setConfirmDelete(false)}>
              Cancelar
            </Button>
            <Button variant="danger" loading={remove.isPending} onClick={() => conversationId && remove.mutate(conversationId)}>
              Excluir
            </Button>
          </>
        }
      >
        <p>As perguntas e respostas desta conversa serão apagadas. O documento não é afetado.</p>
        {remove.isError && <Alert tone="danger">{errorMessage(remove.error)}</Alert>}
      </Dialog>
      {usage && (
        <p className={styles.small} style={{ padding: '0 var(--space-3) var(--space-2)' }}>
          Uso de IA neste mês: US$ {usage.spentThisMonthUsd.toFixed(2)} de US$ {usage.monthlyLimitUsd.toFixed(2)}
        </p>
      )}
    </div>
  );
}

function Answer({ message, active, onCitation }: { message: ChatMessage; active: string | null; onCitation: (n: number) => void }) {
  const grounding = message.grounding ? GROUNDING[message.grounding] : undefined;
  return (
    <div className={styles.answer}>
      <RichText text={message.content} onCitation={onCitation} />
      <div className={styles.row}>
        {grounding && <span className={`${styles.badge} ${grounding.warn ? styles.badgeWarn : ''}`}>{grounding.label}</span>}
        {message.usesExternalKnowledge && <span className={`${styles.badge} ${styles.badgeWarn}`}>Inclui conhecimento externo</span>}
      </div>
      {message.citations.length > 0 && (
        <details>
          <summary className={styles.small}>Fontes ({message.citations.length})</summary>
          <ul className={styles.sources}>
            {message.citations.map((c) => (
              <li key={c.number}>
                <button
                  type="button"
                  className={`${styles.source} ${active === `${message.id}:${c.number}` ? styles.sourceActive : ''}`}
                  onClick={() => onCitation(c.number)}
                >
                  <strong>
                    [{c.number}] {c.pageEnd > c.page ? `Páginas ${c.page}–${c.pageEnd}` : `Página ${c.page}`}
                    {c.section ? ` · ${c.section}` : ''}
                    {c.isVisualElement ? ' · elemento visual' : ''}
                  </strong>
                  <span className={styles.excerpt}>{c.excerpt}</span>
                </button>
              </li>
            ))}
          </ul>
        </details>
      )}
    </div>
  );
}

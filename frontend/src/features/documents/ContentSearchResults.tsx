import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Spinner } from '../../components/Spinner';
import { errorMessage } from '../../services/api/errors';
import { useContentSearch } from './hooks';
import styles from './ContentSearchResults.module.css';

const COLLAPSED = 4;

const MATCH_LABEL = { Exact: null, Words: 'tem as palavras', Meaning: 'parecido pelo sentido' } as const;

/**
 * Páginas encontradas no texto dos PDFs, da mais relevante para a menos (a API junta frase exata, palavras e sentido).
 * Abrir leva direto à página.
 */
export function ContentSearchResults({ query }: { query: string }) {
  const search = useContentSearch(query);
  const [expanded, setExpanded] = useState(false);
  if (search.isPending) {
    return (
      <div className={styles.box} role="status">
        <Spinner size={16} /> Procurando no texto dos documentos…
      </div>
    );
  }
  if (search.isError) return <p className={styles.box}>{errorMessage(search.error)}</p>;
  const hits = search.data.hits;
  const meaningOff = !search.data.meaningAvailable && (
    <p className={styles.note}>A busca pelo sentido está fora do ar agora; mostrando só o que tem as palavras.</p>
  );
  if (hits.length === 0) return meaningOff ? <div className={styles.box}>{meaningOff}</div> : null;
  const shown = expanded ? hits : hits.slice(0, COLLAPSED);
  return (
    <section className={styles.box} aria-label="Trechos encontrados no texto">
      <h2 className={styles.heading}>
        Encontrado no texto: {hits.length}
        {search.data.truncated ? '+' : ''} {hits.length === 1 ? 'página' : 'páginas'}
      </h2>
      {meaningOff}
      <ul className={styles.list}>
        {shown.map((hit) => (
          <li key={`${hit.documentId}-${hit.page}`}>
            <Link to={`/documentos/${hit.documentId}?pagina=${hit.page}`} className={styles.hit}>
              <span className={styles.where}>
                {hit.title} · p. {hit.page}
                {MATCH_LABEL[hit.match] && <span className={styles.match}> · {MATCH_LABEL[hit.match]}</span>}
              </span>
              <span className={styles.snippet}>
                <Highlighted text={hit.snippet} term={hit.match === 'Exact' ? query : ''} />
              </span>
            </Link>
          </li>
        ))}
      </ul>
      {hits.length > COLLAPSED && (
        <button type="button" className={styles.more} onClick={() => setExpanded((e) => !e)}>
          {expanded ? 'Mostrar menos' : `Mostrar todos (${hits.length})`}
        </button>
      )}
    </section>
  );
}

const fold = (s: string) => s.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();

/** Marca o termo no trecho, sem diferenciar maiúsculas e acentos (como a busca da API). */
function Highlighted({ text, term }: { text: string; term: string }) {
  const folded = fold(text);
  const target = fold(term);
  // Só marca quando a remoção de acentos não muda o tamanho do texto (posições continuam alinhadas).
  const index = folded.length === text.length ? folded.indexOf(target) : -1;
  if (index < 0 || !target) return <>{text}</>;
  return (
    <>
      {text.slice(0, index)}
      <mark>{text.slice(index, index + term.length)}</mark>
      {text.slice(index + term.length)}
    </>
  );
}

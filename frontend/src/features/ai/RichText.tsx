import type { ReactNode } from 'react';
import { toBlocks } from './markdown';
import styles from './Assistant.module.css';

interface Props {
  text: string;
  /** Clique numa referência do chat ([1], [2]...). */
  onCitation?: (n: number) => void;
  /** Clique numa página citada numa análise ([p. 12] ou [p. 12–14]). */
  onPage?: (page: number) => void;
  /** Clique numa referência de comparação ([D2 p. 5]): documento N da comparação, página. */
  onDocPage?: (documentNumber: number, page: number) => void;
}

const INLINE =
  /(\*\*[^*]+\*\*)|\[(\d+(?:\s*,\s*\d+)*)\]|\[(?:p|pp|pág)\.?\s*(\d+)(?:\s*[–-]\s*(\d+))?\]|\[D(\d+)\s*(?:p|pp|pág)\.?\s*(\d+)(?:\s*[–-]\s*(\d+))?\]/g;

function inline(text: string, props: Props): ReactNode[] {
  const out: ReactNode[] = [];
  let last = 0;
  for (const match of text.matchAll(INLINE)) {
    if (match.index > last) out.push(text.slice(last, match.index));
    const key = `${match.index}`;
    if (match[1]) out.push(<strong key={key}>{match[1].slice(2, -2)}</strong>);
    else if (match[2]) {
      const numbers = match[2].split(',').map((n) => Number(n.trim()));
      out.push(
        <span key={key} className={styles.refs}>
          {numbers.map((n) =>
            props.onCitation ? (
              <button key={n} type="button" className={styles.ref} onClick={() => props.onCitation!(n)} aria-label={`Ver referência ${n}`}>
                {n}
              </button>
            ) : (
              <span key={n} className={styles.ref}>
                {n}
              </span>
            ),
          )}
        </span>,
      );
    } else if (match[3]) {
      const page = Number(match[3]);
      const label = match[4] ? `p. ${page}–${match[4]}` : `p. ${page}`;
      out.push(
        props.onPage ? (
          <button
            key={key}
            type="button"
            className={styles.pageRef}
            onClick={() => props.onPage!(page)}
            aria-label={`Ir para a página ${page}`}
          >
            {label}
          </button>
        ) : (
          <span key={key} className={styles.pageRef}>
            {label}
          </span>
        ),
      );
    } else if (match[5]) {
      const docNumber = Number(match[5]);
      const page = Number(match[6]);
      const label = `D${docNumber} p. ${page}${match[7] ? `–${match[7]}` : ''}`;
      out.push(
        props.onDocPage ? (
          <button
            key={key}
            type="button"
            className={styles.pageRef}
            onClick={() => props.onDocPage!(docNumber, page)}
            aria-label={`Abrir o documento ${docNumber} na página ${page}`}
          >
            {label}
          </button>
        ) : (
          <span key={key} className={styles.pageRef}>
            {label}
          </span>
        ),
      );
    }
    last = match.index + match[0].length;
  }
  if (last < text.length) out.push(text.slice(last));
  return out;
}

export function RichText(props: Props) {
  return (
    <div className={styles.rich}>
      {toBlocks(props.text).map((block, i) => {
        if (block.kind === 'h') {
          const Tag = block.level <= 2 ? 'h3' : 'h4';
          return <Tag key={i}>{inline(block.text, props)}</Tag>;
        }
        if (block.kind === 'p') {
          const external = /^conhecimento externo:/i.test(block.text);
          return (
            <p key={i} className={external ? styles.external : undefined}>
              {inline(block.text, props)}
            </p>
          );
        }
        const List = block.kind;
        return (
          <List key={i}>
            {block.items.map((item, j) => (
              <li key={j}>{inline(item, props)}</li>
            ))}
          </List>
        );
      })}
    </div>
  );
}

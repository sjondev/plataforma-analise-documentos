import { Icon } from '../../components/Icon';
import { Spinner } from '../../components/Spinner';
import { RATES, type useListening } from './useListening';
import styles from './ListenBar.module.css';

type Listening = ReturnType<typeof useListening>;

/** Barra do "Ouvir": frase atual, tocar/pausar, frase anterior/próxima, velocidade, voz e baixar o áudio. */
export function ListenBar({ listening, onClose, onDownload }: { listening: Listening; onClose: () => void; onDownload?: () => void }) {
  const { status, sentence, notice, position, rate, setRate, voices, voiceUri, setVoice, play, pause, skip } = listening;
  const playing = status === 'playing' || status === 'loading';

  return (
    <section className={styles.bar} aria-label="Ouvir o documento">
      <div className={styles.now}>
        <span className={styles.where}>
          Página {position.page}
          {notice && <span className={styles.notice}> · {notice}</span>}
        </span>
        <p className={styles.sentence} aria-live="off">
          {sentence || (status === 'finished' ? 'Leitura concluída.' : 'Toque em ouvir para começar.')}
        </p>
      </div>
      <div className={styles.controls}>
        <button
          type="button"
          className={styles.round}
          onClick={() => play({ page: 1, sentence: 0 })}
          aria-label="Voltar ao início"
          title="Voltar ao início do documento"
        >
          <Icon name="restart" size={20} />
        </button>
        <button
          type="button"
          className={styles.round}
          onClick={() => void skip(-1)}
          aria-label="Frase anterior"
          disabled={status === 'idle'}
        >
          <Icon name="prev" size={20} />
        </button>
        <button
          type="button"
          className={`${styles.round} ${styles.main}`}
          onClick={() => (playing ? pause() : play())}
          aria-label={playing ? 'Pausar' : 'Ouvir'}
        >
          {status === 'loading' ? <Spinner size={22} /> : <Icon name={playing ? 'pause' : 'play'} size={24} filled={!playing} />}
        </button>
        <button type="button" className={styles.round} onClick={() => void skip(1)} aria-label="Próxima frase" disabled={status === 'idle'}>
          <Icon name="next" size={20} />
        </button>
        <label className={styles.select}>
          <span className="sr-only">Velocidade</span>
          <select value={rate} onChange={(e) => setRate(Number(e.target.value))}>
            {RATES.map((r) => (
              <option key={r} value={r}>
                {String(r).replace('.', ',')}x
              </option>
            ))}
          </select>
        </label>
        {voices.length > 1 && (
          <label className={`${styles.select} ${styles.voice}`}>
            <span className="sr-only">Voz</span>
            <select value={voiceUri ?? voices[0]?.voiceURI} onChange={(e) => setVoice(e.target.value)}>
              {voices.map((v) => (
                <option key={v.voiceURI} value={v.voiceURI}>
                  {v.name}
                </option>
              ))}
            </select>
          </label>
        )}
        {onDownload && (
          <button
            type="button"
            className={styles.round}
            onClick={onDownload}
            aria-label="Baixar áudio para ouvir offline"
            title="Baixar áudio"
          >
            <Icon name="download" size={20} />
          </button>
        )}
        <button type="button" className={styles.round} onClick={onClose} aria-label="Fechar o ouvir">
          <Icon name="x" size={20} />
        </button>
      </div>
    </section>
  );
}

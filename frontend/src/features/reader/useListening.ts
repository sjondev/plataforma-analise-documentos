import { useCallback, useEffect, useRef, useState } from 'react';
import { getPages } from '../documents/api';
import { portugueseVoices, speechSupported, splitSentences } from './speech';

export type ListeningStatus = 'idle' | 'loading' | 'playing' | 'paused' | 'finished';

export const RATES = [0.75, 1, 1.25, 1.5, 1.75, 2] as const;
const RATE_KEY = 'leitor.listen.rate';
const VOICE_KEY = 'leitor.listen.voice';

interface Position {
  page: number;
  sentence: number;
}

/**
 * "Ouvir": lê o texto extraído em voz alta, frase a frase, com a voz do aparelho (Web Speech API).
 * Frase a frase porque o Safari e o Chrome cortam falas longas; também permite pular e retomar exatamente.
 * Páginas sem texto (imagem) são puladas com aviso.
 */
export function useListening(documentId: string, pageCount: number, onPosition: (p: Position) => void) {
  const supported = speechSupported();
  const [status, setStatus] = useState<ListeningStatus>('idle');
  const [position, setPosition] = useState<Position>({ page: 1, sentence: 0 });
  const [sentence, setSentence] = useState('');
  const [notice, setNotice] = useState<string | null>(null);
  const [rate, setRateState] = useState<number>(() => Number(localStorage.getItem(RATE_KEY)) || 1);
  const [voices, setVoices] = useState<SpeechSynthesisVoice[]>(() => portugueseVoices());
  const [voiceUri, setVoiceUri] = useState<string | null>(() => localStorage.getItem(VOICE_KEY));

  const texts = useRef(new Map<number, string[]>());
  const token = useRef(0); // cada fala tem um número; falas canceladas não avançam a leitura
  const state = useRef({ position, rate, voiceUri, status });
  state.current = { position, rate, voiceUri, status };
  const onPositionRef = useRef(onPosition);
  onPositionRef.current = onPosition;

  useEffect(() => {
    if (!supported) return;
    const update = () => setVoices(portugueseVoices());
    window.speechSynthesis.addEventListener?.('voiceschanged', update);
    return () => {
      window.speechSynthesis.removeEventListener?.('voiceschanged', update);
      // Invalida a fala em andamento ao sair da tela (é o valor atual que importa aqui).
      // eslint-disable-next-line react-hooks/exhaustive-deps
      token.current++;
      window.speechSynthesis.cancel();
    };
  }, [supported]);

  /** Busca o texto de um bloco de páginas (20 por vez) e guarda dividido em frases. */
  const sentencesOf = useCallback(
    async (page: number) => {
      if (!texts.current.has(page)) {
        const pages = await getPages(documentId, page, Math.min(pageCount, page + 19));
        for (const p of pages) texts.current.set(p.number, p.status === 'Done' && p.text ? splitSentences(p.text) : []);
        if (!texts.current.has(page)) texts.current.set(page, []);
      }
      return texts.current.get(page)!;
    },
    [documentId, pageCount],
  );

  const speak = useCallback(
    async (target: Position) => {
      const myToken = ++token.current;
      window.speechSynthesis.cancel();
      setStatus('loading');
      let { page, sentence: index } = target;
      let skipped = 0;
      try {
        let sentences = await sentencesOf(page);
        // Pula páginas sem texto (e o fim de páginas já lidas).
        while (index >= sentences.length) {
          if (sentences.length === 0) skipped++;
          if (page >= pageCount) {
            if (myToken === token.current) {
              setStatus('finished');
              setSentence('');
              setNotice('Fim do documento.');
            }
            return;
          }
          page++;
          index = 0;
          sentences = await sentencesOf(page);
        }
      } catch {
        if (myToken === token.current) {
          setStatus('paused');
          setNotice('Não foi possível carregar o texto. Verifique a conexão e toque em ouvir de novo.');
        }
        return;
      }
      if (myToken !== token.current) return;

      const text = texts.current.get(page)![index]!;
      setNotice(skipped > 0 ? (skipped === 1 ? '1 página sem texto foi pulada.' : `${skipped} páginas sem texto foram puladas.`) : null);
      const next = { page, sentence: index };
      setPosition(next);
      setSentence(text);
      onPositionRef.current(next);

      const utterance = new SpeechSynthesisUtterance(text);
      utterance.lang = 'pt-BR';
      utterance.rate = state.current.rate;
      const voice = window.speechSynthesis.getVoices().find((v) => v.voiceURI === state.current.voiceUri) ?? portugueseVoices()[0];
      if (voice) utterance.voice = voice;
      utterance.onend = () => {
        if (myToken === token.current) void speak({ page, sentence: index + 1 });
      };
      utterance.onerror = (e) => {
        if (myToken !== token.current || e.error === 'interrupted' || e.error === 'canceled') return;
        setStatus('paused');
        setNotice(
          e.error === 'not-allowed'
            ? 'Toque no botão de ouvir para liberar o áudio.'
            : window.speechSynthesis.getVoices().length === 0
              ? 'Este aparelho não tem voz para leitura instalada. No iPhone: Ajustes › Acessibilidade › Conteúdo Falado › Vozes.'
              : 'A leitura foi interrompida pelo aparelho. Toque em ouvir para continuar.',
        );
      };
      setStatus('playing');
      window.speechSynthesis.speak(utterance);
    },
    [pageCount, sentencesOf],
  );

  /** Precisa ser chamado direto de um toque do usuário (exigência do iPhone para liberar o áudio). */
  const play = useCallback(
    (from?: Position) => {
      if (!supported) return;
      void speak(from ?? state.current.position);
    },
    [speak, supported],
  );

  const pause = useCallback(() => {
    token.current++;
    window.speechSynthesis.cancel();
    setStatus('paused');
  }, []);

  const stop = useCallback(() => {
    token.current++;
    window.speechSynthesis.cancel();
    setStatus('idle');
    setSentence('');
    setNotice(null);
  }, []);

  const skip = useCallback(
    async (delta: 1 | -1) => {
      const { page, sentence: index } = state.current.position;
      if (delta === 1) return speak({ page, sentence: index + 1 });
      if (index > 0) return speak({ page, sentence: index - 1 });
      // Volta para a última frase da página anterior com texto.
      for (let p = page - 1; p >= 1; p--) {
        const sentences = await sentencesOf(p);
        if (sentences.length) return speak({ page: p, sentence: sentences.length - 1 });
      }
      return speak({ page, sentence: 0 });
    },
    [sentencesOf, speak],
  );

  const setRate = useCallback(
    (value: number) => {
      setRateState(value);
      localStorage.setItem(RATE_KEY, String(value));
      state.current.rate = value;
      if (state.current.status === 'playing') void speak(state.current.position);
    },
    [speak],
  );

  const setVoice = useCallback(
    (uri: string) => {
      setVoiceUri(uri);
      localStorage.setItem(VOICE_KEY, uri);
      state.current.voiceUri = uri;
      if (state.current.status === 'playing') void speak(state.current.position);
    },
    [speak],
  );

  return { supported, status, position, sentence, notice, rate, setRate, voices, voiceUri, setVoice, play, pause, stop, skip };
}

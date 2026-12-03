// Abreviações comuns em documentos em português: o ponto delas não termina a frase.
const ABBREVIATIONS = new Set([
  'art',
  'arts',
  'sr',
  'sra',
  'srs',
  'dr',
  'dra',
  'drs',
  'prof',
  'profa',
  'av',
  'n',
  'nº',
  'no',
  'p',
  'pp',
  'pág',
  'págs',
  'fl',
  'fls',
  'inc',
  'par',
  'cap',
  'ex',
  'obs',
  'etc',
  'ltda',
  'cia',
  'tel',
  'vol',
  'ed',
  'jan',
  'fev',
  'mar',
  'abr',
  'mai',
  'jun',
  'jul',
  'ago',
  'set',
  'out',
  'nov',
  'dez',
  'min',
  'máx',
  'aprox',
  'adv',
  'dir',
  'des',
  'exa',
  'exmo',
  'ilmo',
  'v',
  'vs',
]);

const SENTENCE_END = /([.!?…]+["'”’)\]]*)\s+(?=["“'(]?[A-ZÁÉÍÓÚÂÊÔÃÕÀÇ0-9])/g;

/** Linhas curtas sem pontuação final seguidas de outra linha viram frases próprias (títulos, itens). */
function paragraphs(text: string): string[] {
  const lines = text
    .split(/\r?\n/)
    .map((l) => l.replace(/\s+/g, ' ').trim())
    .filter(Boolean);
  const result: string[] = [];
  let current = '';
  for (const [i, line] of lines.entries()) {
    current = current ? `${current} ${line}` : line;
    const next = lines[i + 1];
    const heading = line.length < 60 && !/[.,;:!?…-]$/.test(line) && next !== undefined && /^[A-ZÁÉÍÓÚÂÊÔÃÕÀÇ0-9"“]/.test(next);
    if (heading || (/[.!?…:]["'”’)\]]*$/.test(line) && next !== undefined && /^[A-ZÁÉÍÓÚÂÊÔÃÕÀÇ"“]/.test(next))) {
      result.push(current);
      current = '';
    }
  }
  if (current) result.push(current);
  return result;
}

function splitParagraph(text: string): string[] {
  const parts: string[] = [];
  let start = 0;
  for (const match of text.matchAll(SENTENCE_END)) {
    const end = match.index! + match[1]!.length;
    const before = text.slice(start, match.index! + 1);
    const lastWord = /([\p{L}º]+)\.$/u.exec(before)?.[1]?.toLowerCase();
    // Não corta em abreviações ("Art.") nem em iniciais ("J. Silva").
    if (
      lastWord &&
      match[1]!.startsWith('.') &&
      (ABBREVIATIONS.has(lastWord) || (lastWord.length === 1 && /\p{Lu}/u.test(before.at(-2) ?? '')))
    )
      continue;
    parts.push(text.slice(start, end).trim());
    start = end;
  }
  const rest = text.slice(start).trim();
  if (rest) parts.push(rest);
  return parts;
}

/** Divide o texto em frases curtas para ler em voz alta (frases longas são cortadas em pausas naturais). */
export function splitSentences(text: string, maxLength = 220): string[] {
  const result: string[] = [];
  for (const piece of paragraphs(text).flatMap(splitParagraph)) {
    if (piece.length <= maxLength) {
      // Junta "frases" muito curtas (ex.: "1.") com a seguinte para não picotar a leitura.
      const previous = result[result.length - 1];
      if (previous && previous.length < 12 && /[.!?…]$/.test(previous)) result[result.length - 1] = `${previous} ${piece}`;
      else result.push(piece);
      continue;
    }
    let rest = piece;
    while (rest.length > maxLength) {
      const window = rest.slice(0, maxLength);
      const cut = Math.max(window.lastIndexOf(', '), window.lastIndexOf('; '), window.lastIndexOf(': '));
      const at = cut > maxLength * 0.4 ? cut + 1 : window.lastIndexOf(' ') > 0 ? window.lastIndexOf(' ') : maxLength;
      result.push(rest.slice(0, at).trim());
      rest = rest.slice(at).trim();
    }
    if (rest) result.push(rest);
  }
  return result;
}

export const speechSupported = () => typeof window !== 'undefined' && 'speechSynthesis' in window && 'SpeechSynthesisUtterance' in window;

/**
 * Vozes em português, com as do Brasil primeiro. Com `localOnly`, só as vozes do próprio aparelho (as "online",
 * como as do Google no Chrome, mandam o texto para um servidor).
 * No iPhone, vozes "Aprimoradas" soam melhor (Ajustes › Acessibilidade › Conteúdo Falado). */
export function portugueseVoices(localOnly = false): SpeechSynthesisVoice[] {
  if (!speechSupported()) return [];
  const voices = window.speechSynthesis
    .getVoices()
    .filter((v) => v.lang.toLowerCase().replace('_', '-').startsWith('pt') && (!localOnly || v.localService));
  const score = (v: SpeechSynthesisVoice) =>
    (v.lang.toLowerCase().replace('_', '-') === 'pt-br' ? 4 : 0) +
    (/enhanced|premium|aprimorad|natural/i.test(v.name) ? 2 : 0) +
    (v.localService ? 1 : 0);
  return voices.sort((a, b) => score(b) - score(a));
}

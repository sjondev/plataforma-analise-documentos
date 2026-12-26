// Números de documento (CPF, RG, CNPJ, CEP) lidos como números grandes soam errado ("493 milhões...").
// Aqui viram dígitos com pausa entre os grupos: "493.824.838-70" → "4 9 3, 8 2 4, 8 3 8, traço 7 0".
// Mesma regra do áudio baixável (backend: AudioText.SpellDigits).

const DOCUMENT_NUMBER =
  /(?<![\d.,/-])(?:\d{2,3}(?:\.\d{3}){2}(?:\/\d{4})?-[\dXx]{1,2}|\d{1,2}\.\d{3}\.\d{3}-[\dXx]|\d{5}-\d{3})(?![\d.,/-]\d|\d)/g;
const LABELED_NUMBER = /(\b(?:CPF|CNPJ|RG|CEP|PIS|NIS|CNH|RENAVAM|matr[íi]cula)(?:\s*(?:n[º°.]|número))?\s*:?\s*)(\d{5,14})(?![.,/-]?\d)/gi;

export function spellDigits(value: string): string {
  let out = '';
  for (const c of value) {
    if (c >= '0' && c <= '9') out += out === '' || out.endsWith(' ') ? c : ` ${c}`;
    else if (c === 'x' || c === 'X') out += ' xis';
    else if (c === '.' || c === ' ') out += ',';
    else if (c === '-') out += ', traço';
    else if (c === '/') out += ', barra';
  }
  return out.trim().replace(/,,/g, ',');
}

/** Prepara uma frase para a voz do aparelho (só o que a voz lê; o texto mostrado na tela não muda). */
export function speakable(sentence: string): string {
  return sentence
    .replace(LABELED_NUMBER, (_, label: string, digits: string) => label + spellDigits(digits))
    .replace(DOCUMENT_NUMBER, (m) => spellDigits(m));
}

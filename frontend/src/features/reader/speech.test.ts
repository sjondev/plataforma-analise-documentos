import { describe, expect, it } from 'vitest';
import { splitSentences } from './speech';

describe('splitSentences', () => {
  it('não corta em abreviações, iniciais nem números com ponto', () => {
    expect(splitSentences('Conforme o Art. 5 da lei, J. Silva pagará R$ 8.500,00 por mês. Sem distinção! E agora?')).toEqual([
      'Conforme o Art. 5 da lei, J. Silva pagará R$ 8.500,00 por mês.',
      'Sem distinção!',
      'E agora?',
    ]);
  });

  it('título numa linha própria vira uma frase separada', () => {
    const page =
      'Cláusula segunda: pagamento\nO valor mensal será de R$ 8.500,00, pago até o quinto dia útil de cada mês,\nmediante emissão de nota fiscal.';
    expect(splitSentences(page)).toEqual([
      'Cláusula segunda: pagamento',
      'O valor mensal será de R$ 8.500,00, pago até o quinto dia útil de cada mês, mediante emissão de nota fiscal.',
    ]);
  });

  it('corta frases longas em vírgulas sem perder texto', () => {
    const long = `${'palavra '.repeat(30)}, ${'outra '.repeat(40)}fim.`;
    const parts = splitSentences(long, 120);
    expect(parts.every((p) => p.length <= 120)).toBe(true);
    expect(parts.join(' ').replace(/\s+/g, ' ')).toBe(long.replace(/\s+/g, ' ').trim());
  });

  it('texto vazio não gera frases', () => {
    expect(splitSentences('   \n ')).toEqual([]);
  });
});

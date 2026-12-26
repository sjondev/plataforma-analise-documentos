import { afterEach, describe, expect, it, vi } from 'vitest';
import { joinTextItems } from './localText';
import { portugueseVoices } from '../reader/speech';

describe('modo sigiloso', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('monta o texto da página a partir dos pedaços do pdf.js, com as quebras de linha', () => {
    const text = joinTextItems([{ str: 'Cláusula 1', hasEOL: true }, { str: 'O valor é ' }, { str: 'R$ 10,00.', hasEOL: false }, {}]);
    expect(text).toBe('Cláusula 1\nO valor é R$ 10,00.');
    expect(joinTextItems([{ str: '  ', hasEOL: true }])).toBe('');
  });

  it('usa só vozes do aparelho: as online mandam o texto para fora', () => {
    const voices = [
      { name: 'Google português do Brasil', lang: 'pt-BR', localService: false, voiceURI: 'google' },
      { name: 'Luciana', lang: 'pt-BR', localService: true, voiceURI: 'luciana' },
      { name: 'Samantha', lang: 'en-US', localService: true, voiceURI: 'samantha' },
    ];
    vi.stubGlobal('speechSynthesis', { getVoices: () => voices });
    vi.stubGlobal('SpeechSynthesisUtterance', class {});
    expect(portugueseVoices(true).map((v) => v.voiceURI)).toEqual(['luciana']);
    expect(portugueseVoices().map((v) => v.voiceURI)).toEqual(['luciana', 'google']);
  });
});

import { describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { parseSse } from './api';
import { toBlocks } from './markdown';
import { RichText } from './RichText';
import { splitAnswerKey } from './answerKey';
import { StudyMaterial } from './AnalysisView';

describe('parseSse', () => {
  it('separa eventos completos e guarda o que ainda está chegando', () => {
    const { events, rest } = parseSse('event: delta\ndata: {"text":"Olá"}\n\nevent: delta\ndata: {"te');
    expect(events).toEqual([{ type: 'delta', text: 'Olá' }]);
    expect(rest).toBe('event: delta\ndata: {"te');
  });

  it('lê o evento final com a mensagem salva', () => {
    const { events } = parseSse('event: done\r\ndata: {"message":{"id":"1","citations":[]}}\r\n\r\n');
    expect(events[0]).toMatchObject({ type: 'done', message: { id: '1' } });
  });

  it('ignora evento malformado sem quebrar', () => {
    expect(parseSse('event: delta\ndata: {quebrado\n\n').events).toEqual([]);
  });
});

describe('toBlocks', () => {
  it('reconhece títulos, listas e parágrafos', () => {
    expect(toBlocks('## Resumo\n- um\n- dois\n\nTexto\ncontinua')).toEqual([
      { kind: 'h', level: 2, text: 'Resumo' },
      { kind: 'ul', items: ['um', 'dois'] },
      { kind: 'p', text: 'Texto continua' },
    ]);
  });
});

describe('RichText', () => {
  it('referências do chat abrem a fonte e páginas citadas abrem o PDF', async () => {
    const onCitation = vi.fn();
    const onPage = vi.fn();
    render(<RichText text={'A receita subiu [1, 2]. Ver tabela [p. 12–14].'} onCitation={onCitation} onPage={onPage} />);
    await userEvent.click(screen.getByRole('button', { name: 'Ver referência 2' }));
    await userEvent.click(screen.getByRole('button', { name: 'Ir para a página 12' }));
    expect(onCitation).toHaveBeenCalledWith(2);
    expect(onPage).toHaveBeenCalledWith(12);
  });

  it('não interpreta HTML vindo da IA', () => {
    const { container } = render(<RichText text={'<img src=x onerror=alert(1)> **negrito**'} />);
    expect(container.querySelector('img')).toBeNull();
    expect(container.querySelector('strong')?.textContent).toBe('negrito');
  });

  it('destaca conhecimento externo', () => {
    render(<RichText text={'Conhecimento externo: isso vem de fora do documento.'} />);
    expect(screen.getByText(/Conhecimento externo/).className).toMatch(/external/);
  });
});

describe('gabarito do material de estudo', () => {
  const material = '## Revisão por assunto\n- **P1.** O que é receita?\n\n## Gabarito\n- **P1.** É o valor vendido [p. 1].';

  it('separa o gabarito do resto e mantém material antigo inteiro', () => {
    expect(splitAnswerKey(material)).toEqual({
      body: '## Revisão por assunto\n- **P1.** O que é receita?',
      answerKey: '- **P1.** É o valor vendido [p. 1].',
    });
    expect(splitAnswerKey('## Glossário\n- x')).toEqual({ body: '## Glossário\n- x', answerKey: null });
    expect(splitAnswerKey('## Gabarito\n- a\n\n## Depois\n- b')).toEqual({ body: '## Depois\n- b', answerKey: '- a' });
  });

  it('esconde o gabarito até a pessoa pedir', async () => {
    render(<StudyMaterial text={material} onOpenPage={() => {}} />);
    expect(screen.queryByText(/É o valor vendido/)).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Mostrar gabarito' }));
    expect(screen.getByText(/É o valor vendido/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Esconder gabarito' })).toHaveAttribute('aria-expanded', 'true');
  });
});

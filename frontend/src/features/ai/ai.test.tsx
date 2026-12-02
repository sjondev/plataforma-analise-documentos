import { describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { parseSse } from './api';
import { toBlocks } from './markdown';
import { RichText } from './RichText';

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

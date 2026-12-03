import { describe, expect, it, vi } from 'vitest';
import { Api } from './api';
import { answerPuzzle, clampPosition, fetchPuzzle, maxPosition, pngSource } from './puzzle';

const size = { width: 300, pieceWidth: 56 };

describe('the position of the piece', () => {
  it('stays inside the picture, in whole pixels', () => {
    expect(maxPosition(size)).toBe(244);
    expect(clampPosition(-30, size)).toBe(0);
    expect(clampPosition(120.6, size)).toBe(121);
    expect(clampPosition(999, size)).toBe(244);
  });

  it('is shown from a PNG in base64', () => {
    expect(pngSource('AAAA')).toBe('data:image/png;base64,AAAA');
  });
});

describe('the calls of the puzzle', () => {
  function apiAnswering(body: unknown, status = 200) {
    const fetch = vi.fn().mockResolvedValue(new Response(JSON.stringify(body), { status }));
    return { api: new Api('/api/v1', fetch), fetch };
  }

  it('asks for a puzzle', async () => {
    const { api, fetch } = apiAnswering({
      id: 'x',
      background: 'a',
      piece: 'b',
      width: 300,
      height: 150,
      pieceWidth: 56,
    });

    expect((await fetchPuzzle(api)).id).toBe('x');
    expect(fetch.mock.calls[0]?.[0]).toBe('/api/v1/public/petitions/puzzle');
  });

  it('gives the answer and gets the ticket', async () => {
    const { api, fetch } = apiAnswering({ ticket: 'abc' });

    await expect(answerPuzzle(api, 'a/b', { x: 120, durationMs: 1500, moves: 9 })).resolves.toBe('abc');
    expect(fetch.mock.calls[0]?.[0]).toBe('/api/v1/public/petitions/puzzle/a%2Fb/answer');
    expect(JSON.parse(String((fetch.mock.calls[0]?.[1] as RequestInit).body))).toEqual({
      x: 120,
      durationMs: 1500,
      moves: 9,
    });
  });

  it('is refused with a 400 when the piece does not fit', async () => {
    const { api } = apiAnswering({ errors: { '': ['Puzzle'] } }, 400);

    await expect(answerPuzzle(api, 'x', { x: 1, durationMs: 1500, moves: 9 })).rejects.toMatchObject({ status: 400 });
  });
});

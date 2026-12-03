import { describe, expect, it } from 'vitest';
import { niceMax, percent, position, ringArcs, shareLabel } from './charts';

describe('ringArcs', () => {
  it('gives each value its share of the ring, clockwise from the top', () => {
    const arcs = ringArcs([3, 1, 0], 50, 50, 40, 25);

    expect(arcs.map((a) => a.share)).toEqual([0.75, 0.25, 0]);
    expect(arcs[0]?.d.startsWith('M 50.00 10.00 A 40 40 0 1 1 10.00 50.00')).toBe(true);
    expect(arcs[1]?.d).toContain('A 40 40 0 0 1 50.00 10.00');
    expect(arcs[2]?.d).toBe('');
  });

  it('draws a single value as a whole ring, and nothing without values', () => {
    expect(ringArcs([5], 50, 50, 40, 25)[0]?.share).toBe(1);
    expect(ringArcs([5], 50, 50, 40, 25)[0]?.d).toContain('A 40 40 0 1 1');
    expect(ringArcs([0, 0], 50, 50, 40, 25).map((a) => a.d)).toEqual(['', '']);
  });
});

describe('niceMax', () => {
  it.each([
    [0, 1],
    [1, 1],
    [3, 5],
    [7, 10],
    [12, 20],
    [48, 50],
    [51, 100],
  ])('rounds %s up to %s', (value, expected) => {
    expect(niceMax(value)).toBe(expected);
  });
});

describe('percent and position', () => {
  it('writes a share the French way', () => {
    expect(percent(0.4567)).toBe('46 %');
    expect(percent(0.001)).toBe('< 1 %');
    expect(percent(0)).toBe('0 %');
  });

  it('places a day on a strip of days', () => {
    expect(position('2026-09-01', '2026-08-01', '2026-10-01')).toBeCloseTo(0.508, 2);
    expect(position('2026-07-01', '2026-08-01', '2026-10-01')).toBe(0);
    expect(position('2026-12-01', '2026-08-01', '2026-10-01')).toBe(1);
    expect(position('2026-08-01', '2026-08-01', '2026-08-01')).toBe(0);
  });
});

describe('shareLabel', () => {
  it('gives the share of a part, and the fallback for an empty ring instead of NaN', () => {
    expect(shareLabel(1, 4, 'défauts')).toBe('25 %');
    expect(shareLabel(0, 0, 'défauts')).toBe('défauts');
  });
});

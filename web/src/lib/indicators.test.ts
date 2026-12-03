import { describe, expect, it } from 'vitest';
import {
  ageOf,
  byAge,
  byCategory,
  byFamily,
  byMonth,
  byPlace,
  dayOf,
  daysBetween,
  historyOf,
  isOpen,
  jours,
  MAX_SLICES,
  mostRecurring,
  recurrenceLabel,
  recurrenceOf,
  sortRows,
  summaryOf,
  timesSeen,
} from './indicators';
import type { PublicConstat } from './snapshot';

const paris = 'Europe/Paris';
const now = new Date('2026-11-27T12:00:00Z');

function constat(
  number: number,
  seen: string[],
  {
    category = 'portes',
    location = 'Hall B',
    status = 'open',
  }: { category?: string; location?: string | null; status?: string } = {},
): PublicConstat {
  return {
    number,
    title: `Constat ${number}`,
    categoryKey: category,
    category: category.toUpperCase(),
    location,
    status,
    firstObservedAt: seen[0] ?? now.toISOString(),
    updatedAt: seen.at(-1) ?? now.toISOString(),
    pieces: seen.map((observedAt) => ({ observedAt, text: null, photo: null })),
  };
}

describe('times seen', () => {
  it('counts the days a defect was seen on, in the building calendar: photos of one day are one time', () => {
    const door = constat(1, [
      '2026-08-04T06:40:00Z',
      '2026-08-04T07:10:00Z',
      '2026-09-05T22:30:00Z',
      '2026-10-15T19:05:00Z',
    ]);

    // 22:30 UTC on 5 September is 00:30 on the 6th in Paris.
    expect(timesSeen(door, paris)).toEqual(['2026-08-04', '2026-09-06', '2026-10-15']);
    expect(dayOf('2026-09-05T22:30:00Z', 'UTC')).toBe('2026-09-05');
  });

  it('says how often it comes back', () => {
    const door = constat(1, [
      '2026-08-04T08:00:00Z',
      '2026-09-06T08:00:00Z',
      '2026-10-15T08:00:00Z',
      '2026-11-22T08:00:00Z',
    ]);

    expect(recurrenceOf(door, paris)).toEqual({ times: 4, spanDays: 110, everyDays: 37 });
    expect(recurrenceLabel(recurrenceOf(door, paris))).toBe('constaté 4 fois en 110 jours');
    expect(recurrenceOf(constat(2, ['2026-11-01T08:00:00Z']), paris)).toEqual({
      times: 1,
      spanDays: 0,
      everyDays: null,
    });
    expect(recurrenceLabel({ times: 1, spanDays: 0, everyDays: null })).toBeNull();
    expect(recurrenceOf(constat(3, []), paris)).toEqual({ times: 0, spanDays: 0, everyDays: null });
  });
});

describe('summaryOf', () => {
  it('counts the open defects, the oldest, the median age, those that come back and the last thirty days', () => {
    const constats = [
      constat(1, ['2026-08-04T08:00:00Z', '2026-09-06T08:00:00Z', '2026-11-22T08:00:00Z']),
      constat(2, ['2026-10-28T08:00:00Z']),
      constat(3, ['2026-11-20T08:00:00Z']),
      constat(4, ['2026-05-01T08:00:00Z'], { status: 'closed' }),
    ];

    const summary = summaryOf(constats, now, paris);

    expect(summary.open).toBe(3);
    expect(summary.oldest?.constat.number).toBe(1);
    expect(summary.oldest?.days).toBe(115);
    expect(summary.medianDays).toBe(30);
    expect(summary.recurring).toBe(1);
    // The thirty days run from 29 October to 27 November: the 28th is out.
    expect(summary.lastThirtyDays).toBe(2);
  });

  it('takes the middle of two for an even count, and gives zeros without constats', () => {
    const even = [constat(1, ['2026-11-17T08:00:00Z']), constat(2, ['2026-11-07T08:00:00Z'])];
    expect(summaryOf(even, now, paris).medianDays).toBe(15);
    expect(summaryOf([], now, paris)).toEqual({
      open: 0,
      oldest: null,
      medianDays: 0,
      recurring: 0,
      lastThirtyDays: 0,
    });
  });
});

describe('breakdowns', () => {
  it('counts the times open defects were seen by category, recurrences included, the largest first', () => {
    const constats = [
      constat(1, ['2026-11-01T08:00:00Z'], { category: 'portes' }),
      constat(2, ['2026-11-01T08:00:00Z'], { category: 'portes' }),
      constat(3, ['2026-09-01T08:00:00Z', '2026-10-01T08:00:00Z', '2026-11-01T08:00:00Z'], { category: 'ascenseur' }),
      constat(4, ['2026-11-01T08:00:00Z'], { category: 'ascenseur', status: 'resolved' }),
    ];

    expect(byCategory(constats, paris)).toEqual([
      { key: 'ascenseur', label: 'ASCENSEUR', count: 3 },
      { key: 'portes', label: 'PORTES', count: 2 },
    ]);
    expect(isOpen(constats[3] as PublicConstat)).toBe(false);
  });

  it('folds the categories past the limit into "Autres"', () => {
    const constats = 'abcdefghij'.split('').map((key, i) => constat(i, ['2026-11-01T08:00:00Z'], { category: key }));

    expect(byCategory(constats, paris)).toHaveLength(MAX_SLICES);
    expect(byCategory(constats.slice(0, MAX_SLICES), paris)).toHaveLength(MAX_SLICES);
  });

  it('groups the open constats in four families, always in the same order', () => {
    const constats = [
      constat(1, ['2026-11-01T08:00:00Z'], { category: 'portes' }),
      constat(2, ['2026-11-01T08:00:00Z'], { category: 'electricite' }),
      constat(3, ['2026-11-01T08:00:00Z'], { category: 'poubelles' }),
      constat(4, ['2026-11-01T08:00:00Z'], { category: 'inconnue' }),
      constat(5, ['2026-11-01T08:00:00Z'], { category: 'ascenseur', status: 'closed' }),
    ];

    expect(byFamily(constats).map((s) => [s.key, s.count])).toEqual([
      ['securite', 2],
      ['equipements', 0],
      ['hygiene', 1],
      ['bati', 1],
    ]);
  });

  it('folds the places past the limit into "Autres"', () => {
    const constats = 'abcdefghij'.split('').map((key, i) => constat(i, ['2026-11-01T08:00:00Z'], { location: key }));

    const slices = byPlace(constats, paris);

    expect(slices).toHaveLength(8);
    expect(slices.at(-1)).toEqual({ key: 'autres', label: 'Autres', count: 3 });
    expect(byPlace(constats, paris)).toHaveLength(MAX_SLICES);
  });

  it('counts the times defects were seen by place, an unnamed place apart', () => {
    const constats = [
      constat(1, ['2026-09-01T08:00:00Z', '2026-10-01T08:00:00Z'], { location: 'Hall B' }),
      constat(2, ['2026-09-01T08:00:00Z'], { location: '  ' }),
      constat(3, ['2026-09-01T08:00:00Z'], { location: null }),
    ];

    expect(byPlace(constats, paris)).toEqual([
      { key: 'Hall B', label: 'Hall B', count: 2 },
      { key: 'Lieu non précisé', label: 'Lieu non précisé', count: 2 },
    ]);
  });

  it('puts the open constats in bands of age', () => {
    const constats = [
      constat(1, ['2026-11-20T08:00:00Z']),
      constat(2, ['2026-10-01T08:00:00Z']),
      constat(3, ['2026-07-01T08:00:00Z']),
      constat(4, ['2026-01-01T08:00:00Z']),
      constat(5, ['2026-01-01T08:00:00Z'], { status: 'closed' }),
    ];

    expect(byAge(constats, now, paris).map((s) => s.count)).toEqual([1, 1, 1, 1]);
    expect(ageOf(constats[0] as PublicConstat, now, paris)).toBe(7);
  });

  it('splits each month into defects seen for the first time and defects seen again', () => {
    const constats = [
      constat(1, ['2026-09-06T08:00:00Z', '2026-10-15T08:00:00Z', '2026-11-22T08:00:00Z']),
      constat(2, ['2026-11-02T08:00:00Z']),
      constat(3, ['2025-01-02T08:00:00Z', '2026-11-03T08:00:00Z']),
    ];

    const months = byMonth(constats, now, paris);

    expect(months.map((m) => m.key)).toEqual(['2026-06', '2026-07', '2026-08', '2026-09', '2026-10', '2026-11']);
    expect(months.map((m) => m.label)).toEqual(['juin', 'juil.', 'août', 'sept.', 'oct.', 'nov.']);
    expect(months.map((m) => [m.first, m.again])).toEqual([
      [0, 0],
      [0, 0],
      [0, 0],
      [1, 0],
      [0, 1],
      [1, 2],
    ]);
  });

  it('names the open defects that come back most', () => {
    const constats = [
      constat(1, ['2026-08-01T08:00:00Z', '2026-09-01T08:00:00Z']),
      constat(2, ['2026-08-01T08:00:00Z', '2026-08-11T08:00:00Z', '2026-08-21T08:00:00Z']),
      constat(3, ['2026-08-01T08:00:00Z', '2026-08-03T08:00:00Z']),
      constat(4, ['2026-08-01T08:00:00Z']),
      constat(5, ['2026-08-01T08:00:00Z', '2026-08-02T08:00:00Z', '2026-08-03T08:00:00Z'], { status: 'closed' }),
    ];

    expect(mostRecurring(constats, paris).map((r) => r.constat.number)).toEqual([2, 3, 1]);
    expect(mostRecurring(constats, paris, 1)).toHaveLength(1);
  });
});

describe('history of a defect', () => {
  it('groups the pieces by day, oldest first whatever the order they come in, with the gap between two days', () => {
    const door = constat(1, [
      '2026-09-05T08:00:00Z',
      '2026-08-04T06:40:00Z',
      '2026-08-04T07:10:00Z',
      '2026-09-06T08:00:00Z',
    ]);

    const history = historyOf(door, paris);

    expect(history.map((sitting) => sitting.day)).toEqual(['2026-08-04', '2026-09-05', '2026-09-06']);
    expect(history[0]?.pieces).toHaveLength(2);
    expect(history.map((sitting) => sitting.gapDays)).toEqual([null, 32, 1]);
  });

  it('is empty for a constat without pieces', () => {
    expect(historyOf(constat(1, []), paris)).toEqual([]);
  });

  it('writes a day count in the singular for one', () => {
    expect(jours(1)).toBe('1 jour');
    expect(jours(0)).toBe('0 jours');
    expect(jours(93)).toBe('93 jours');
    expect(daysBetween('2026-08-04', '2026-11-06')).toBe(94);
  });
});

describe('sortRows', () => {
  const rows = [
    { name: 'a', age: 10, times: 1 },
    { name: 'b', age: 50, times: 3 },
    { name: 'c', age: 30, times: 3 },
    { name: 'd', age: 70, times: 1 },
  ];
  const names = (order: 'oldest' | 'recurring' | 'recent') => sortRows(rows, order).map((row) => row.name);

  it('puts the oldest first, or the most recent first', () => {
    expect(names('oldest')).toEqual(['d', 'b', 'c', 'a']);
    expect(names('recent')).toEqual(['a', 'c', 'b', 'd']);
  });

  it('puts the defects that come back most first, the oldest first among equals', () => {
    expect(names('recurring')).toEqual(['b', 'c', 'd', 'a']);
  });

  it('leaves the list it was given as it was', () => {
    sortRows(rows, 'recent');
    expect(rows.map((row) => row.name)).toEqual(['a', 'b', 'c', 'd']);
  });
});

describe('the threshold of a defect that comes back', () => {
  const twice = constat(1, ['2026-09-01T08:00:00Z', '2026-10-01T08:00:00Z']);
  const once = constat(2, ['2026-10-01T08:00:00Z']);

  it('is two days: seen twice comes back, seen once does not, in the summary, the list and the label', () => {
    expect(summaryOf([twice, once], now, paris).recurring).toBe(1);
    expect(mostRecurring([twice, once], paris).map(({ constat: c }) => c.number)).toEqual([1]);
    expect(recurrenceLabel(recurrenceOf(twice, paris))).toBe('constaté 2 fois en 30 jours');
    expect(recurrenceLabel(recurrenceOf(once, paris))).toBeNull();
  });
});

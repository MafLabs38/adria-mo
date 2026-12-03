import { describe, expect, it } from 'vitest';
import {
  coverPhoto,
  dataUrl,
  fileUrl,
  openPetition,
  parseSnapshot,
  type PublicConstat,
  type PublicPetition,
} from './snapshot';

const constat: PublicConstat = {
  number: 3,
  title: 'Porte du hall forcée',
  categoryKey: 'portes',
  category: 'Portes et fermetures',
  location: null,
  status: 'open',
  firstObservedAt: '2026-11-23T09:15:00+01:00',
  updatedAt: '2026-11-27T14:05:00+01:00',
  pieces: [
    { observedAt: '2026-11-23T09:15:00+01:00', text: 'Gond arraché', photo: null },
    {
      observedAt: '2026-11-24T09:15:00+01:00',
      text: null,
      photo: { src: 'photos/a.jpg', thumbnail: 'photos/a-t.jpg', width: 4, height: 3 },
    },
  ],
};

const petition: PublicPetition = {
  id: 1,
  title: 'Un ascenseur qui marche',
  text: 'Nous demandons sa réparation.',
  fingerprint: 'f'.repeat(64),
  status: 'open',
  signatures: 7,
  openedAt: '2026-12-01T10:00:00+01:00',
  closedAt: null,
};

const snapshot = {
  version: 1,
  publishedAt: '2026-11-27T14:05:00+01:00',
  timeZone: 'Europe/Paris',
  constats: [constat],
  petitions: [] as unknown[],
};

describe('dataUrl', () => {
  it.each([
    ['/', undefined, '/data/'],
    ['/constats', undefined, '/constats/data/'],
    ['/constats/', '  ', '/constats/data/'],
    ['/', 'https://cdn.example.org/adria', 'https://cdn.example.org/adria/'],
    ['/', ' https://cdn.example.org/adria/ ', 'https://cdn.example.org/adria/'],
  ])('base %s and setting %s give %s', (base, configured, expected) => {
    expect(dataUrl(base, configured)).toBe(expected);
  });
});

describe('fileUrl', () => {
  it('joins a relative path to the data folder', () => {
    expect(fileUrl('/data/', 'photos/a.jpg')).toBe('/data/photos/a.jpg');
  });

  it.each(['/etc/passwd', '../secret.jpg', 'photos/../../x', 'javascript:alert(1)', 'https://evil.example/x.jpg'])(
    'refuses %s, which is not a path of the snapshot',
    (path) => {
      expect(() => fileUrl('/data/', path)).toThrow(RangeError);
    },
  );
});

describe('parseSnapshot', () => {
  it('accepts a snapshot of the known format', () => {
    expect(parseSnapshot(structuredClone(snapshot))).toEqual(snapshot);
  });

  it('reads a snapshot published before the petitions as one without petition', () => {
    const old: Record<string, unknown> = { ...snapshot };
    delete old['petitions'];
    expect(parseSnapshot(old).petitions).toEqual([]);
    expect(openPetition(parseSnapshot(old))).toBeUndefined();
  });

  it('accepts a snapshot with petitions', () => {
    expect(parseSnapshot({ ...snapshot, petitions: [petition] }).petitions).toEqual([petition]);
  });

  it('accepts a snapshot without constats', () => {
    expect(parseSnapshot({ ...snapshot, constats: [] }).constats).toEqual([]);
  });

  it.each([
    ['nothing', null],
    ['an array', []],
    ['an older version', { ...snapshot, version: 0 }],
    ['a newer version', { ...snapshot, version: 2 }],
    ['a list of petitions that is not a list', { ...snapshot, petitions: {} }],
    ['a petition that is not an object', { ...snapshot, petitions: ['x'] }],
    ['a petition without count', { ...snapshot, petitions: [{ ...petition, signatures: '3' }] }],
    ['a petition of an unknown status', { ...snapshot, petitions: [{ ...petition, status: 'draft' }] }],
    ['no date', { ...snapshot, publishedAt: undefined }],
    ['no time zone', { ...snapshot, timeZone: 3 }],
    ['no list', { ...snapshot, constats: {} }],
    ['a constat that is not an object', { ...snapshot, constats: ['x'] }],
    ['a constat without number', { ...snapshot, constats: [{ ...constat, number: '3' }] }],
    ['a constat without title', { ...snapshot, constats: [{ ...constat, title: null }] }],
    ['a constat without first observation', { ...snapshot, constats: [{ ...constat, firstObservedAt: 1 }] }],
    ['a constat without pieces', { ...snapshot, constats: [{ ...constat, pieces: null }] }],
  ])('refuses %s', (_, value) => {
    expect(() => parseSnapshot(value)).toThrow(TypeError);
  });
});

describe('coverPhoto', () => {
  it('is the first photo of the constat', () => {
    expect(coverPhoto(constat)?.src).toBe('photos/a.jpg');
  });

  it('is nothing for a constat without photo', () => {
    expect(coverPhoto({ ...constat, pieces: [] })).toBeNull();
  });
});

describe('openPetition', () => {
  it('is the petition that is open', () => {
    const closed: PublicPetition = { ...petition, id: 2, status: 'closed', closedAt: '2026-12-02T10:00:00+01:00' };
    expect(openPetition(parseSnapshot({ ...snapshot, petitions: [closed, petition] }))?.id).toBe(1);
  });

  it('is nothing when none is open', () => {
    expect(
      openPetition(parseSnapshot({ ...snapshot, petitions: [{ ...petition, status: 'closed' }] })),
    ).toBeUndefined();
    expect(openPetition(parseSnapshot(snapshot))).toBeUndefined();
  });
});

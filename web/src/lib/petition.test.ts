import { describe, expect, it, vi } from 'vitest';
import { Api, ApiError } from './api';
import {
  askToSign,
  confirmSignature,
  deadLinkMessage,
  emptySignForm,
  fieldMessages,
  pendingNote,
  petitionStatus,
  problemMessage,
  readMailLink,
  signatureCount,
  signatureLine,
  withdrawSignature,
} from './petition';

const TOKEN = 'abcDEF123_-abcDEF123_-abcDEF12';

describe('readMailLink', () => {
  it('reads the link to confirm and the link to withdraw', () => {
    expect(readMailLink(`#confirmer=${TOKEN}`)).toEqual({ action: 'confirm', token: TOKEN });
    expect(readMailLink(`#retirer=${TOKEN}`)).toEqual({ action: 'withdraw', token: TOKEN });
  });

  it.each([
    '',
    '#',
    '#confirmer=',
    '#confirmer=court',
    '#autre=' + TOKEN,
    `#confirmer=${TOKEN}&x=1`,
    `confirmer=${TOKEN}`,
    '#confirmer=<script>alert(1)</script>',
  ])('reads nothing from %j', (hash) => {
    expect(readMailLink(hash)).toBeNull();
  });
});

describe('signatureCount', () => {
  it.each([
    [0, 'Personne n’a encore signé.'],
    [1, '1 personne a signé.'],
    [2, '2 personnes ont signé.'],
    [130, '130 personnes ont signé.'],
  ])('says %i as %j', (count, text) => {
    expect(signatureCount(count)).toBe(text);
  });
});

describe('fieldMessages', () => {
  it('puts a plain sentence under each wrong field', () => {
    const error = new ApiError(400, { firstName: ['Required'], email: ['Invalid'], place: ['TooLong'] }, 'x');

    expect(fieldMessages(error)).toEqual({
      firstName: 'Écrivez votre prénom.',
      email: 'Cette adresse mail ne semble pas correcte. Exemple : marie.dupont@exemple.fr',
      place: 'C’est trop long. Écrivez seulement la cage et l’étage.',
    });
  });

  it('knows every code the back end gives for a name and an address', () => {
    const error = new ApiError(400, { firstName: ['Invalid'], lastName: ['TooLong'], email: ['Required'] }, 'x');

    expect(Object.keys(fieldMessages(error))).toEqual(['firstName', 'lastName', 'email']);
  });

  it('says nothing about a code it does not know', () => {
    expect(fieldMessages(new ApiError(400, { email: ['Surprise'], inconnu: ['Required'] }, 'x'))).toEqual({});
  });
});

describe('problemMessage', () => {
  it.each([
    [409, 'terminée'],
    [429, 'trop de fois'],
    [503, 'sur papier'],
    [502, 'pas pu partir'],
  ])('answers a %i', (status, part) => {
    expect(problemMessage(new ApiError(status, {}, 'x'))).toContain(part);
  });

  it('asks for the puzzle when the signature comes without one', () => {
    expect(problemMessage(new ApiError(400, { '': ['Puzzle'] }, 'x'))).toContain('puzzle');
  });

  it('tells a busy server from a mail that is not set up', () => {
    const busy = problemMessage(new ApiError(503, { '': ['Busy'] }, 'x'));
    expect(busy).toContain('en ce moment');
    expect(problemMessage(new ApiError(503, { '': ['MailUnavailable'] }, 'x'))).not.toBe(busy);
  });

  it('tells that nothing is recorded when the server does not answer', () => {
    expect(problemMessage(new TypeError('Failed to fetch'))).toContain('Rien n’est enregistré');
    expect(problemMessage(new ApiError(500, {}, 'x'))).toContain('Rien n’est enregistré');
  });
});

describe('deadLinkMessage', () => {
  it('differs for the two links', () => {
    expect(deadLinkMessage('confirm')).toContain('Recommencez à signer');
    expect(deadLinkMessage('withdraw')).toContain('déjà retirée');
  });
});

describe('the three calls', () => {
  function apiAnswering(status: number, body: unknown) {
    const fetcher = vi.fn(() =>
      Promise.resolve(new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })),
    );
    return { api: new Api('/api/v1', fetcher), fetcher };
  }

  it('sends the form trimmed, with the field only a robot fills, and the header of the application', async () => {
    const { api, fetcher } = apiAnswering(202, {});

    await askToSign(api, 3, { firstName: ' Marie ', lastName: 'Dupont ', email: ' m@exemple.test', place: '' });

    const [url, init] = fetcher.mock.calls[0] as unknown as [string, RequestInit];
    expect(url).toBe('/api/v1/public/petitions/3/sign');
    expect(init.method).toBe('POST');
    expect(JSON.parse(init.body as string)).toEqual({
      firstName: 'Marie',
      lastName: 'Dupont',
      email: 'm@exemple.test',
      place: '',
      website: '',
      ticket: '',
    });
    expect((init.headers as Record<string, string>)['X-Adria-Mo']).toBe('1');
    expect(init.credentials).toBe('same-origin');
  });

  it('refuses with the codes of the back end', async () => {
    const { api } = apiAnswering(400, { errors: { email: ['Invalid'] } });

    await expect(askToSign(api, 3, emptySignForm)).rejects.toMatchObject({
      status: 400,
      codes: { email: ['Invalid'] },
    });
  });

  it('confirms and withdraws by the secret of the link', async () => {
    const confirmed = {
      petitionTitle: 'T',
      firstName: 'M',
      lastName: 'D',
      reference: 'P1-0001',
      confirmedAt: 'x',
      receiptSent: true,
    };
    const one = apiAnswering(200, confirmed);
    const two = apiAnswering(200, { petitionTitle: 'T' });

    await expect(confirmSignature(one.api, TOKEN)).resolves.toEqual(confirmed);
    await expect(withdrawSignature(two.api, TOKEN)).resolves.toEqual({ petitionTitle: 'T' });

    expect((one.fetcher.mock.calls[0] as unknown as [string])[0]).toBe('/api/v1/public/petitions/confirm');
    expect((two.fetcher.mock.calls[0] as unknown as [string])[0]).toBe('/api/v1/public/petitions/withdraw');
  });
});

describe('the administration', () => {
  const line = {
    id: 1,
    reference: 'P1-0001',
    firstName: 'Fatou',
    lastName: 'Diallo',
    place: 'cage A, 2ᵉ',
    email: null,
    source: 'paper' as const,
    createdAt: '2026-12-04T10:00:00Z',
    confirmedAt: '2026-12-04T10:00:00Z',
  };

  it('names each status', () => {
    expect(petitionStatus('draft').label).toBe('En préparation');
    expect(petitionStatus('open').label).toBe('Ouverte');
    expect(petitionStatus('closed').label).toBe('Terminée');
  });

  it('writes a signature in one line', () => {
    expect(signatureLine(line)).toBe('Fatou Diallo (cage A, 2ᵉ) · sur papier');
    expect(signatureLine({ ...line, place: null, source: 'web', confirmedAt: null })).toBe(
      'Fatou Diallo · en attente de confirmation',
    );
  });

  it('tells how many have not confirmed', () => {
    expect(pendingNote(0)).toBeNull();
    expect(pendingNote(1)).toContain('1 personne');
    expect(pendingNote(3)).toContain('3 personnes');
  });
});

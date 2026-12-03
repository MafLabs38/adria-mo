import { ApiError, type Api } from './api';

/**
 * What a signer of a petition does and sees (spec §14): the three calls the public page makes, the texts that answer them, and the
 * links of the mails. Plain words and short sentences: the readers are not at ease with a screen.
 */

export interface SignForm {
  firstName: string;
  lastName: string;
  email: string;
  place: string;
}

export const emptySignForm: SignForm = { firstName: '', lastName: '', email: '', place: '' };

export interface Confirmed {
  petitionTitle: string;
  firstName: string;
  lastName: string;
  reference: string;
  confirmedAt: string;
  receiptSent: boolean;
}

export interface Withdrawn {
  petitionTitle: string;
}

/** What the page does with the link of a mail: `#confirmer=<secret>` or `#retirer=<secret>`. */
export interface MailLink {
  action: 'confirm' | 'withdraw';
  token: string;
}

export function readMailLink(hash: string): MailLink | null {
  const match = /^#(confirmer|retirer)=([A-Za-z0-9_-]{8,128})$/.exec(hash);
  if (match === null) {
    return null;
  }
  return { action: match[1] === 'confirmer' ? 'confirm' : 'withdraw', token: match[2] ?? '' };
}

/** How many people signed, in words. */
export function signatureCount(count: number): string {
  if (count === 0) {
    return 'Personne n’a encore signé.';
  }
  return count === 1 ? '1 personne a signé.' : `${count} personnes ont signé.`;
}

const FIELD_MESSAGES: Record<string, Record<string, string>> = {
  firstName: {
    Required: 'Écrivez votre prénom.',
    TooLong: 'Ce prénom est trop long.',
    Invalid: 'Écrivez seulement votre prénom, sans chiffre ni adresse.',
  },
  lastName: {
    Required: 'Écrivez votre nom.',
    TooLong: 'Ce nom est trop long.',
    Invalid: 'Écrivez seulement votre nom, sans chiffre ni adresse.',
  },
  email: {
    Required: 'Écrivez votre adresse mail.',
    Invalid: 'Cette adresse mail ne semble pas correcte. Exemple : marie.dupont@exemple.fr',
  },
  place: { TooLong: 'C’est trop long. Écrivez seulement la cage et l’étage.' },
};

/** The message under each field of a refused form. */
export function fieldMessages(error: ApiError): Partial<Record<keyof SignForm, string>> {
  const messages: Partial<Record<keyof SignForm, string>> = {};
  for (const field of Object.keys(FIELD_MESSAGES) as (keyof SignForm)[]) {
    const code = error.codes[field]?.[0];
    const text = code === undefined ? undefined : FIELD_MESSAGES[field]?.[code];
    if (text !== undefined) {
      messages[field] = text;
    }
  }
  return messages;
}

/** What to tell the signer when a call fails for another reason than a wrong field. */
export function problemMessage(error: unknown): string {
  if (error instanceof ApiError) {
    if (error.status === 400 && error.codes['']?.includes('Puzzle')) {
      return 'Faites d’abord le petit puzzle : glissez le morceau à sa place.';
    }
    switch (error.status) {
      case 409:
        return 'Cette pétition est terminée. On ne peut plus la signer.';
      case 429:
        return 'Vous avez essayé trop de fois. Attendez une minute, puis recommencez.';
      case 503:
        if (error.codes['']?.includes('Busy')) {
          return 'Beaucoup de personnes signent en ce moment. Réessayez dans une heure, ou signez sur papier auprès des administrateurs.';
        }
        return 'La signature par mail ne marche pas pour l’instant. Vous pouvez signer sur papier auprès des administrateurs.';
      case 502:
        return 'Le mail n’a pas pu partir. Réessayez dans un moment.';
      default:
        break;
    }
  }
  return 'Le serveur ne répond pas pour l’instant. Réessayez plus tard. Rien n’est enregistré tant que vous n’avez pas confirmé.';
}

/** The text a link of a mail answers with when it does not work. */
export function deadLinkMessage(action: MailLink['action']): string {
  return action === 'confirm'
    ? 'Ce lien ne marche plus. Il a peut-être trop attendu, ou la signature a été retirée. Recommencez à signer ci-dessous.'
    : 'Ce lien ne marche plus. Votre signature est peut-être déjà retirée.';
}

function trimmed(form: SignForm): SignForm {
  return {
    firstName: form.firstName.trim(),
    lastName: form.lastName.trim(),
    email: form.email.trim(),
    place: form.place.trim(),
  };
}

/**
 * Asks to sign: the back end sends a mail to confirm. `website` is the field only a robot fills; `ticket` is what a solved puzzle
 * gives (spec §14.5).
 */
export function askToSign(api: Api, petitionId: number, form: SignForm, website = '', ticket = ''): Promise<unknown> {
  return api.post(`/public/petitions/${petitionId}/sign`, { ...trimmed(form), website, ticket });
}

export function confirmSignature(api: Api, token: string): Promise<Confirmed> {
  return api.post<Confirmed>('/public/petitions/confirm', { token });
}

export function withdrawSignature(api: Api, token: string): Promise<Withdrawn> {
  return api.post<Withdrawn>('/public/petitions/withdraw', { token });
}

// ---- the administration ----

export type PetitionStatus = 'draft' | 'open' | 'closed';

export interface PetitionAdmin {
  id: number;
  title: string;
  text: string;
  status: PetitionStatus;
  fingerprint: string;
  createdAt: string;
  openedAt: string | null;
  closedAt: string | null;
  /** Signatures that count. */
  confirmed: number;
  /** Signatures waiting for their mail to be confirmed. */
  pending: number;
  /** How many of the confirmed ones were collected on paper. */
  paper: number;
}

export interface SignatureAdmin {
  id: number;
  reference: string;
  firstName: string;
  lastName: string;
  place: string | null;
  email: string | null;
  source: 'web' | 'paper';
  createdAt: string;
  confirmedAt: string | null;
}

export interface Report {
  petition: PetitionAdmin;
  signatures: SignatureAdmin[];
  listFingerprint: string;
  generatedAt: string;
}

const STATUS_LABELS: Record<PetitionStatus, { label: string; tone: string }> = {
  draft: { label: 'En préparation', tone: 'bg-slate-200 text-slate-800' },
  open: { label: 'Ouverte', tone: 'bg-brand-100 text-brand-900' },
  closed: { label: 'Terminée', tone: 'bg-amber-100 text-amber-900' },
};

export function petitionStatus(status: PetitionStatus): { label: string; tone: string } {
  return STATUS_LABELS[status];
}

/** "Fatou Diallo (cage A, 2ᵉ) · sur papier" for the administrator's list. */
export function signatureLine(signature: SignatureAdmin): string {
  const place = signature.place ? ` (${signature.place})` : '';
  const how = signature.source === 'paper' ? ' · sur papier' : '';
  const state = signature.confirmedAt === null ? ' · en attente de confirmation' : '';
  return `${signature.firstName} ${signature.lastName}${place}${how}${state}`;
}

/** What the administrator is told about the waiting signatures, or `null` when there are none. */
export function pendingNote(pending: number): string | null {
  if (pending === 0) {
    return null;
  }
  return pending === 1
    ? '1 personne n’a pas encore confirmé par mail : elle ne compte pas.'
    : `${pending} personnes n’ont pas encore confirmé par mail : elles ne comptent pas.`;
}

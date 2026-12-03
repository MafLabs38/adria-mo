/** The planned mails of the administration (spec §9): their words in French, and the form they are typed in. */
import type { ApiError } from './api';

export interface MailRoutine {
  id: number;
  name: string;
  to: string;
  cc: string;
  bcc: string;
  subject: string;
  body: string;
  frequency: string;
  /** 0 is Sunday, 6 Saturday. */
  weekday: number;
  dayOfMonth: number;
  sendTime: string;
  enabled: boolean;
  /** The local date and time of the next send, `2026-12-07T09:00`, or `null` for a routine in pause. */
  nextSend: string | null;
  lastSentAt: string | null;
  lastAttemptAt: string | null;
  lastError: string | null;
  /** Whether the scheduled send that is due has used its tries: nothing more is tried until the next one. */
  retriesStopped: boolean;
}

export interface MailInfo {
  configured: boolean;
  from: string | null;
  hasPublicLink: boolean;
  placeholders: string[];
  maxAddresses: number;
}

export interface MailPreview {
  configured: boolean;
  from: string;
  fromName: string | null;
  to: string[];
  cc: string[];
  bcc: string[];
  subject: string;
  body: string;
  attachments: string[];
  constatIds: number[];
  photosLeftOut: number;
}

export interface MailLogEntry {
  id: number;
  routineName: string;
  at: string;
  kind: 'scheduled' | 'manual';
  succeeded: boolean;
  error: string | null;
  subject: string;
  recipients: number;
  photos: number;
  constatIds: number[];
}

export const FREQUENCIES = [
  { key: 'working-days', label: 'Chaque jour ouvré' },
  { key: 'weekly', label: 'Chaque semaine' },
  { key: 'monthly', label: 'Chaque mois' },
] as const;

/** Monday first, as a French calendar does; the number is the one of the back end (0 is Sunday). */
export const WEEKDAYS = [
  { value: 1, label: 'lundi' },
  { value: 2, label: 'mardi' },
  { value: 3, label: 'mercredi' },
  { value: 4, label: 'jeudi' },
  { value: 5, label: 'vendredi' },
  { value: 6, label: 'samedi' },
  { value: 0, label: 'dimanche' },
] as const;

/** The longest day of the month a routine can choose: every month has it. */
export const LAST_DAY_OF_MONTH = 28;

/** "Chaque jour ouvré à 09:00", "Chaque lundi à 09:00", "Le 1er de chaque mois à 09:00". */
export function scheduleLabel(routine: Pick<MailRoutine, 'frequency' | 'weekday' | 'dayOfMonth' | 'sendTime'>): string {
  const time = routine.sendTime.replace(':', ' h ').replace(/ h 00$/, ' h');
  switch (routine.frequency) {
    case 'working-days':
      return `Chaque jour ouvré à ${time}`;
    case 'weekly': {
      const day = WEEKDAYS.find((d) => d.value === routine.weekday)?.label ?? '?';
      return `Chaque ${day} à ${time}`;
    }
    case 'monthly':
      return `Le ${routine.dayOfMonth === 1 ? '1er' : routine.dayOfMonth} de chaque mois à ${time}`;
    default:
      return routine.frequency;
  }
}

/** "lundi 7 décembre à 09:00" for the `2026-12-07T09:00` the back end gives: a local time, never converted. */
export function formatLocalDateTime(local: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})$/.exec(local);
  if (!match) {
    return local;
  }
  const [, year, month, day, hour, minute] = match;
  const date = new Date(Date.UTC(Number(year), Number(month) - 1, Number(day)));
  const text = new Intl.DateTimeFormat('fr-FR', {
    weekday: 'long',
    day: 'numeric',
    month: 'long',
    timeZone: 'UTC',
  }).format(date);
  return `${text} à ${hour}:${minute}`;
}

/** What a routine form holds: texts and a choice, the way they are typed. */
export interface MailForm {
  name: string;
  to: string;
  cc: string;
  bcc: string;
  subject: string;
  body: string;
  frequency: string;
  weekday: number;
  dayOfMonth: number;
  sendTime: string;
  enabled: boolean;
}

/** A starting point for the first routine: the administrator rewrites it in his own words. */
export function emptyForm(): MailForm {
  return {
    name: '',
    to: '',
    cc: '',
    bcc: '',
    subject: 'Parties communes : point du {{date}}',
    body: [
      'Bonjour,',
      '',
      'Voici le point sur les parties communes au {{date}}.',
      '',
      'Constats nouveaux depuis le dernier mail ({{nombreNouveaux}}) :',
      '{{nouveauxConstats}}',
      '',
      'Constats toujours ouverts ({{nombreOuverts}}) :',
      '{{constatsOuverts}}',
      '',
      '{{photosJointes}} photo(s) jointe(s).',
      '',
      'Cordialement',
    ].join('\n'),
    frequency: 'weekly',
    weekday: 1,
    dayOfMonth: 1,
    sendTime: '09:00',
    enabled: true,
  };
}

export function formOf(routine: MailRoutine): MailForm {
  return {
    name: routine.name,
    to: routine.to,
    cc: routine.cc,
    bcc: routine.bcc,
    subject: routine.subject,
    body: routine.body,
    frequency: routine.frequency,
    weekday: routine.weekday,
    dayOfMonth: routine.dayOfMonth,
    sendTime: routine.sendTime,
    enabled: routine.enabled,
  };
}

/** The sentences, in French, of the problems the back end found, by field of the form. */
export function fieldProblems(error: ApiError): Record<string, string[]> {
  const result: Record<string, string[]> = {};
  for (const [field, codes] of Object.entries(error.codes)) {
    result[field] = codes.map((code) => problemText(field, code));
  }
  return result;
}

const PROBLEMS: Record<string, string> = {
  Required: 'Obligatoire.',
  TooMany: 'Trop d’adresses.',
  Unknown: 'Valeur inconnue.',
  OutOfRange: 'Entre 1 et 28 : tous les mois ont ces jours.',
  Invalid: 'Valeur invalide.',
};

function problemText(field: string, code: string): string {
  const [kind = code, subject] = code.split(/:(.*)/s);
  if (kind === 'Invalid' && subject) {
    return `« ${subject} » n’est pas une adresse valable.`;
  }
  if (kind === 'UnknownPlaceholder' && subject) {
    return `« {{${subject}}} » n’est pas une variable connue : voyez la liste ci-dessous.`;
  }
  if (kind === 'TooLong') {
    return field === 'name' ? 'Trop long (80 caractères au plus).' : 'Trop long.';
  }
  return PROBLEMS[kind] ?? code;
}

/** What the last failure of a routine means for the person who reads it, and whether the server will try again. */
export function failureText(kind: string | null, retriesStopped = false): string | null {
  if (kind === null) {
    return null;
  }
  const what = `Le dernier essai a échoué (${kind}) : le serveur de mail n’a pas répondu ou a refusé le message.`;
  const next = retriesStopped
    ? ' Les essais sont arrêtés jusqu’au prochain envoi prévu : « Envoyer maintenant » reste possible.'
    : ' Un nouvel essai aura lieu.';
  return what + next;
}

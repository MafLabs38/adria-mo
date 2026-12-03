import { describe, expect, it } from 'vitest';
import { ApiError } from './api';
import {
  emptyForm,
  failureText,
  fieldProblems,
  formatLocalDateTime,
  formOf,
  scheduleLabel,
  type MailRoutine,
} from './mail';

const routine: MailRoutine = {
  id: 3,
  name: 'Point du lundi',
  to: 'gestion@exemple.test',
  cc: '',
  bcc: '',
  subject: 'Constats du {{date}}',
  body: '{{nombreOuverts}} constats.',
  frequency: 'weekly',
  weekday: 1,
  dayOfMonth: 1,
  sendTime: '09:00',
  enabled: true,
  nextSend: '2026-12-07T09:00',
  lastSentAt: null,
  lastAttemptAt: null,
  lastError: null,
  retriesStopped: false,
};

describe('scheduleLabel', () => {
  it.each([
    [{ frequency: 'working-days', weekday: 1, dayOfMonth: 1, sendTime: '09:00' }, 'Chaque jour ouvré à 09 h'],
    [{ frequency: 'weekly', weekday: 1, dayOfMonth: 1, sendTime: '09:00' }, 'Chaque lundi à 09 h'],
    [{ frequency: 'weekly', weekday: 0, dayOfMonth: 1, sendTime: '18:30' }, 'Chaque dimanche à 18 h 30'],
    [{ frequency: 'monthly', weekday: 1, dayOfMonth: 1, sendTime: '08:15' }, 'Le 1er de chaque mois à 08 h 15'],
    [{ frequency: 'monthly', weekday: 1, dayOfMonth: 15, sendTime: '09:00' }, 'Le 15 de chaque mois à 09 h'],
  ])('words %j as "%s"', (input, label) => {
    expect(scheduleLabel(input)).toBe(label);
  });

  it('shows an unknown frequency as it is', () => {
    expect(scheduleLabel({ frequency: 'hourly', weekday: 1, dayOfMonth: 1, sendTime: '09:00' })).toBe('hourly');
  });
});

describe('formatLocalDateTime', () => {
  it('writes a local date and time without shifting it to another zone', () => {
    expect(formatLocalDateTime('2026-12-07T09:00')).toBe('lundi 7 décembre à 09:00');
    expect(formatLocalDateTime('2026-12-31T23:59')).toBe('jeudi 31 décembre à 23:59');
  });

  it('gives back what it does not understand', () => {
    expect(formatLocalDateTime('bientôt')).toBe('bientôt');
  });
});

describe('the form', () => {
  it('starts with a template that uses only variables the back end knows', () => {
    const known = [
      'date',
      'nouveauxConstats',
      'nombreNouveaux',
      'constatsOuverts',
      'nombreOuverts',
      'photosJointes',
      'photosRestees',
      'lienPublic',
    ];
    const form = emptyForm();
    const used = [...`${form.subject} ${form.body}`.matchAll(/\{\{(\w+)\}\}/g)].map((m) => m[1]);
    expect(used.length).toBeGreaterThan(3);
    expect(used.every((name) => known.includes(name ?? ''))).toBe(true);
    expect(form.enabled).toBe(true);
  });

  it('keeps of a routine only what is typed, not what the server computes', () => {
    const form = formOf(routine);
    expect(form).toEqual({
      name: 'Point du lundi',
      to: 'gestion@exemple.test',
      cc: '',
      bcc: '',
      subject: 'Constats du {{date}}',
      body: '{{nombreOuverts}} constats.',
      frequency: 'weekly',
      weekday: 1,
      dayOfMonth: 1,
      sendTime: '09:00',
      enabled: true,
    });
    expect(Object.keys(form)).not.toContain('nextSend');
  });
});

describe('fieldProblems', () => {
  it('says each code in French, by field, naming the entry or the variable at fault', () => {
    const error = new ApiError(
      400,
      {
        name: ['Required'],
        to: ['Invalid:pas-une-adresse', 'TooMany'],
        subject: ['UnknownPlaceholder:datte'],
        dayOfMonth: ['OutOfRange'],
      },
      'x',
    );

    expect(fieldProblems(error)).toEqual({
      name: ['Obligatoire.'],
      to: ['« pas-une-adresse » n’est pas une adresse valable.', 'Trop d’adresses.'],
      subject: ['« {{datte}} » n’est pas une variable connue : voyez la liste ci-dessous.'],
      dayOfMonth: ['Entre 1 et 28 : tous les mois ont ces jours.'],
    });
  });

  it('keeps an address that holds a colon whole', () => {
    const error = new ApiError(400, { to: ['Invalid:a:b'] }, 'x');
    expect(fieldProblems(error)['to']).toEqual(['« a:b » n’est pas une adresse valable.']);
  });

  it('says too long by field and shows an unknown code as it is', () => {
    const error = new ApiError(400, { name: ['TooLong'], body: ['TooLong'], cc: ['Surprise'] }, 'x');
    expect(fieldProblems(error)).toEqual({
      name: ['Trop long (80 caractères au plus).'],
      body: ['Trop long.'],
      cc: ['Surprise'],
    });
  });
});

describe('failureText', () => {
  it('says nothing when the last try went well', () => {
    expect(failureText(null)).toBeNull();
    expect(failureText(null, true)).toBeNull();
  });

  it('names the kind of failure and says another try will come', () => {
    const text = failureText('IOException') ?? '';
    expect(text).toContain('IOException');
    expect(text).toContain('Un nouvel essai aura lieu.');
  });

  it('says when the tries have stopped and what can still be done', () => {
    const text = failureText('IOException', true) ?? '';
    expect(text).toContain('Les essais sont arrêtés');
    expect(text).toContain('Envoyer maintenant');
  });
});

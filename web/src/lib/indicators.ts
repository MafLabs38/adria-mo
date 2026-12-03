/**
 * The indicators of the public dashboard (spec §8), computed in the browser from the published snapshot only: the public part
 * never asks the back end (spec §10.2). What they measure is what the snapshot holds: when each defect was seen, how often it
 * came back, where and of which kind. Repairs, delays of the landlord and costs come with the follow-up (verticals 2 and 3).
 */
import { daysOpen } from './openSince';
import type { PublicConstat, PublicPiece } from './snapshot';

/** Statuses of a constat that is over: it no longer counts as open. */
const OVER = new Set(['resolved', 'closed']);

/** A constat seen on this many different days is a defect that comes back: the one threshold of the whole public part. */
export const RECURRING_TIMES = 2;

/** The most slices of a breakdown; the rest is folded into "Autres". */
export const MAX_SLICES = 8;

export function isOpen(constat: PublicConstat): boolean {
  return !OVER.has(constat.status);
}

const days = new Map<string, Intl.DateTimeFormat>();

/** The calendar day of an instant in the building's time zone: "2026-11-27". */
export function dayOf(instant: string, timeZone: string): string {
  let format = days.get(timeZone);
  if (format === undefined) {
    format = new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' });
    days.set(timeZone, format);
  }
  return format.format(new Date(instant));
}

/** The days a defect was seen on, oldest first: several photos of one day are one time. */
export function timesSeen(constat: PublicConstat, timeZone: string): string[] {
  return [...new Set(constat.pieces.map((piece) => dayOf(piece.observedAt, timeZone)))].sort((a, b) =>
    a.localeCompare(b),
  );
}

/** Whole days from one calendar day ("2026-11-27") to a later one. */
export function daysBetween(first: string, last: string): number {
  return Math.round((Date.parse(last) - Date.parse(first)) / 86_400_000);
}

/** "1 jour", "93 jours". */
export function jours(count: number): string {
  return count === 1 ? '1 jour' : `${count} jours`;
}

export interface Sitting {
  /** The calendar day. */
  day: string;
  /** What was seen that day. */
  pieces: PublicPiece[];
  /** Days since the previous sitting; `null` for the first. */
  gapDays: number | null;
}

/** The history of a defect: its pieces grouped by the day they show, oldest first, with the gap between two days. */
export function historyOf(constat: PublicConstat, timeZone: string): Sitting[] {
  const days = new Map<string, PublicPiece[]>();
  for (const piece of constat.pieces) {
    const day = dayOf(piece.observedAt, timeZone);
    days.set(day, [...(days.get(day) ?? []), piece]);
  }
  const entries = [...days.entries()].sort(([a], [b]) => a.localeCompare(b));
  return entries.map(([day, pieces], index) => {
    const previous = entries[index - 1]?.[0];
    return { day, pieces, gapDays: previous === undefined ? null : daysBetween(previous, day) };
  });
}

export type Order = 'oldest' | 'recurring' | 'recent';

/** The list of constats in an order: the oldest first, the ones that come back most, or the most recent. */
export function sortRows<T extends { age: number; times: number }>(rows: readonly T[], order: Order): T[] {
  return [...rows].sort((a, b) => {
    if (order === 'recurring') {
      return b.times - a.times || b.age - a.age;
    }
    return order === 'oldest' ? b.age - a.age : a.age - b.age;
  });
}

export interface Recurrence {
  /** Days it was seen on. */
  times: number;
  /** Days from the first time to the last. */
  spanDays: number;
  /** Days between two times, on average; `null` when seen once. */
  everyDays: number | null;
}

/** How often a defect comes back: "constaté 4 fois en 110 jours, tous les 37 jours en moyenne". */
export function recurrenceOf(constat: PublicConstat, timeZone: string): Recurrence {
  const seen = timesSeen(constat, timeZone);
  const first = seen[0];
  const last = seen.at(-1);
  if (first === undefined || last === undefined) {
    return { times: 0, spanDays: 0, everyDays: null };
  }
  const spanDays = daysBetween(first, last);
  return { times: seen.length, spanDays, everyDays: seen.length > 1 ? Math.round(spanDays / (seen.length - 1)) : null };
}

/** Days since a constat was first seen, in the building's calendar. */
export function ageOf(constat: PublicConstat, now: Date, timeZone: string): number {
  return daysOpen(new Date(constat.firstObservedAt), now, timeZone);
}

export interface Summary {
  open: number;
  /** The oldest open constat and its age, or `null`. */
  oldest: { constat: PublicConstat; days: number } | null;
  /** The median age of the open constats, in days. */
  medianDays: number;
  /** Open constats seen on at least `RECURRING_TIMES` days. */
  recurring: number;
  /** Times a defect was seen in the last 30 days. */
  lastThirtyDays: number;
}

export function summaryOf(constats: readonly PublicConstat[], now: Date, timeZone: string): Summary {
  const open = constats.filter(isOpen);
  const ages = open
    .map((constat) => ({ constat, days: ageOf(constat, now, timeZone) }))
    .sort((a, b) => b.days - a.days);
  const sorted = ages.map((a) => a.days).sort((a, b) => a - b);
  const middle = Math.floor(sorted.length / 2);
  const median =
    sorted.length % 2 === 1
      ? (sorted[middle] ?? 0)
      : Math.round(((sorted[middle - 1] ?? 0) + (sorted[middle] ?? 0)) / 2);
  const since = dayOf(new Date(now.getTime() - 30 * 86_400_000).toISOString(), timeZone);
  return {
    open: open.length,
    oldest: ages[0] ?? null,
    medianDays: sorted.length === 0 ? 0 : median,
    recurring: open.filter((c) => recurrenceOf(c, timeZone).times >= RECURRING_TIMES).length,
    lastThirtyDays: constats.flatMap((c) => timesSeen(c, timeZone)).filter((day) => day > since).length,
  };
}

export interface Slice {
  key: string;
  label: string;
  count: number;
}

/** Counts by a key, the largest first, the smallest folded into "Autres" past `limit` slices. */
function breakdown(items: readonly { key: string; label: string }[], limit: number): Slice[] {
  const counts = new Map<string, Slice>();
  for (const { key, label } of items) {
    const slice = counts.get(key) ?? { key, label, count: 0 };
    slice.count++;
    counts.set(key, slice);
  }
  const sorted = [...counts.values()].sort((a, b) => b.count - a.count || a.label.localeCompare(b.label, 'fr'));
  if (sorted.length <= limit) {
    return sorted;
  }
  const kept = sorted.slice(0, limit - 1);
  const rest = sorted.slice(limit - 1).reduce((sum, slice) => sum + slice.count, 0);
  return [...kept, { key: 'autres', label: 'Autres', count: rest }];
}

/**
 * The four families the thirteen categories fall into, for a whole read at a glance: how much is about safety, how much about
 * cleanliness. A category not listed (added later) goes to "Bâti et entretien".
 */
export const FAMILIES = [
  { key: 'securite', label: 'Sécurité et accès', categories: ['portes', 'securite', 'electricite'] },
  { key: 'equipements', label: 'Équipements', categories: ['ascenseur', 'eclairage'] },
  { key: 'hygiene', label: 'Propreté et hygiène', categories: ['proprete', 'poubelles', 'encombrants', 'nuisibles'] },
  { key: 'bati', label: 'Bâti et entretien', categories: ['peinture', 'humidite', 'degradations', 'exterieurs'] },
] as const;

/** Open constats by family, in the fixed order of `FAMILIES` (so a family keeps its color), empty ones included. */
export function byFamily(constats: readonly PublicConstat[]): Slice[] {
  const slices = FAMILIES.map((family) => ({ key: family.key, label: family.label, count: 0 }));
  for (const constat of constats.filter(isOpen)) {
    const index = FAMILIES.findIndex((family) =>
      (family.categories as readonly string[]).includes(constat.categoryKey),
    );
    const slice = slices[index === -1 ? FAMILIES.length - 1 : index];
    if (slice) {
      slice.count++;
    }
  }
  return slices;
}

/** Times the open defects were seen, by category, recurrences included: what weighs, rather than what exists. */
export function byCategory(constats: readonly PublicConstat[], timeZone: string, limit = MAX_SLICES): Slice[] {
  return breakdown(
    constats
      .filter(isOpen)
      .flatMap((c) => timesSeen(c, timeZone).map(() => ({ key: c.categoryKey, label: c.category }))),
    limit,
  );
}

/** Times defects were seen, by place: where it breaks most often; the places seen once are folded past `limit`. */
export function byPlace(constats: readonly PublicConstat[], timeZone: string, limit = MAX_SLICES): Slice[] {
  return breakdown(
    constats.flatMap((c) => {
      const place = c.location?.trim() || 'Lieu non précisé';
      return timesSeen(c, timeZone).map(() => ({ key: place, label: place }));
    }),
    limit,
  );
}

export const AGE_BANDS = [
  { label: "Moins d'un mois", upTo: 30 },
  { label: '1 à 3 mois', upTo: 91 },
  { label: '3 à 6 mois', upTo: 182 },
  { label: 'Plus de 6 mois', upTo: Number.POSITIVE_INFINITY },
] as const;

/** Open constats by how long they have been open. */
export function byAge(constats: readonly PublicConstat[], now: Date, timeZone: string): Slice[] {
  const counts = AGE_BANDS.map((band) => ({ key: band.label, label: band.label, count: 0 }));
  for (const constat of constats.filter(isOpen)) {
    const age = ageOf(constat, now, timeZone);
    const index = AGE_BANDS.findIndex((band) => age < band.upTo);
    const slice = counts[index];
    if (slice) {
      slice.count++;
    }
  }
  return counts;
}

export interface Month {
  /** "2026-11". */
  key: string;
  /** "nov." */
  label: string;
  /** Defects seen for the first time this month. */
  first: number;
  /** Defects seen again this month. */
  again: number;
}

/** The last `count` months, each with the defects seen for the first time and those seen again. */
export function byMonth(constats: readonly PublicConstat[], now: Date, timeZone: string, count = 6): Month[] {
  const label = new Intl.DateTimeFormat('fr-FR', { month: 'short', timeZone: 'UTC' });
  const [year, month] = dayOf(now.toISOString(), timeZone).split('-').map(Number) as [number, number];
  const months: Month[] = [];
  for (let back = count - 1; back >= 0; back--) {
    const start = new Date(Date.UTC(year, month - 1 - back, 1));
    months.push({ key: start.toISOString().slice(0, 7), label: label.format(start), first: 0, again: 0 });
  }
  const byKey = new Map(months.map((m) => [m.key, m]));
  for (const constat of constats) {
    timesSeen(constat, timeZone).forEach((day, index) => {
      const target = byKey.get(day.slice(0, 7));
      if (target) {
        if (index === 0) {
          target.first++;
        } else {
          target.again++;
        }
      }
    });
  }
  return months;
}

/** The open defects that come back most, the most frequent first. */
export function mostRecurring(constats: readonly PublicConstat[], timeZone: string, count = 3) {
  return constats
    .filter(isOpen)
    .map((constat) => ({ constat, recurrence: recurrenceOf(constat, timeZone) }))
    .filter(({ recurrence }) => recurrence.times >= RECURRING_TIMES)
    .sort(
      (a, b) =>
        b.recurrence.times - a.recurrence.times || (a.recurrence.everyDays ?? 0) - (b.recurrence.everyDays ?? 0),
    )
    .slice(0, count);
}

/** "constaté 4 fois en 110 jours" for a card, or `null` for a defect seen once. */
export function recurrenceLabel(recurrence: Recurrence): string | null {
  if (recurrence.times < RECURRING_TIMES) {
    return null;
  }
  return `constaté ${recurrence.times} fois en ${jours(recurrence.spanDays)}`;
}

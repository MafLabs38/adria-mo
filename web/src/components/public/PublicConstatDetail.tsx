import { useState } from 'react';
import { dayOf, recurrenceOf } from '../../lib/indicators';
import { formatDate, formatDateTime } from '../../lib/labels';
import { daysOpen } from '../../lib/openSince';
import { fileUrl, type PublicConstat, type PublicPiece } from '../../lib/snapshot';
import StatusBadge from './StatusBadge';
import { useSnapshot } from './useSnapshot';

interface Props {
  data: string;
  /** The address of the list, for the way back. */
  list: string;
}

function readNumber(): number | null {
  if (globalThis.location === undefined) {
    return null;
  }
  const value = Number(new URLSearchParams(globalThis.location.search).get('n'));
  return Number.isInteger(value) && value > 0 ? value : null;
}

export default function PublicConstatDetail({ data, list }: Readonly<Props>) {
  const state = useSnapshot(data);
  const [number] = useState(readNumber);

  const back = (
    <a href={list} className="text-sm font-semibold text-brand-700 underline">
      ← Tous les constats
    </a>
  );
  if (state.kind === 'loading') {
    return <p className="text-slate-600">Chargement…</p>;
  }
  if (state.kind === 'error') {
    return (
      <div className="space-y-3">
        <p role="alert" className="rounded-xl bg-red-50 p-3 text-red-900">
          Ce constat ne peut pas être affiché pour l'instant. Réessayez dans un moment.
        </p>
        {back}
      </div>
    );
  }
  const constat = state.kind === 'ready' ? state.snapshot.constats.find((c) => c.number === number) : undefined;
  if (state.kind !== 'ready' || constat === undefined) {
    return (
      <div className="space-y-3">
        <p role="alert" className="text-slate-700">
          Ce constat n'est pas (ou plus) publié.
        </p>
        {back}
      </div>
    );
  }

  const timeZone = state.snapshot.timeZone;
  const recurrence = recurrenceOf(constat, timeZone);
  const age = daysOpen(new Date(constat.firstObservedAt), new Date(), timeZone);
  return (
    <article className="space-y-4">
      {back}
      <header>
        <p className="text-sm text-slate-600">Constat n° {constat.number}</p>
        <h1 className="font-display text-3xl font-extrabold text-brand-900">{constat.title}</h1>
        <p className="text-slate-700">{[constat.category, constat.location].filter(Boolean).join(' · ')}</p>
        <p className="mt-2 flex flex-wrap items-center gap-2">
          <StatusBadge status={constat.status} />
          <span className="text-sm text-slate-600">
            constaté pour la première fois le {formatDate(constat.firstObservedAt, timeZone)}
          </span>
        </p>
        <dl className="mt-3 grid grid-cols-3 gap-2 text-center">
          <Figure label="ouvert depuis" value={age === 0 ? "aujourd'hui" : `${age} j`} />
          <Figure label="fois constaté" value={String(recurrence.times)} />
          <Figure label="entre deux fois" value={recurrence.everyDays === null ? '—' : `${recurrence.everyDays} j`} />
        </dl>
      </header>
      <Timeline constat={constat} data={data} timeZone={timeZone} />
      <p className="text-xs text-slate-500">À jour au {formatDateTime(state.snapshot.publishedAt, timeZone)}</p>
    </article>
  );
}

function daysLater(days: number): string {
  return days === 1 ? '1 jour plus tard' : `${days} jours plus tard`;
}

function Figure({ label, value }: Readonly<{ label: string; value: string }>) {
  return (
    <div className="rounded-xl bg-white p-2 shadow-sm ring-1 ring-brand-100">
      <dd className="text-2xl font-semibold text-slate-900">{value}</dd>
      <dt className="text-xs text-slate-600">{label}</dt>
    </div>
  );
}

/** The pieces grouped by the day they show, with the time elapsed between two days: the history of the defect. */
function Timeline({ constat, data, timeZone }: Readonly<{ constat: PublicConstat; data: string; timeZone: string }>) {
  const days = new Map<string, PublicPiece[]>();
  for (const piece of constat.pieces) {
    const day = dayOf(piece.observedAt, timeZone);
    days.set(day, [...(days.get(day) ?? []), piece]);
  }
  const entries = [...days.entries()].sort(([a], [b]) => a.localeCompare(b));
  return (
    <section aria-labelledby="pieces-title">
      <h2 id="pieces-title" className="font-display text-xl font-bold text-brand-800">
        Historique
      </h2>
      <ol className="mt-3">
        {entries.map(([day, pieces], index) => {
          const previous = entries[index - 1]?.[0];
          const gap = previous === undefined ? null : Math.round((Date.parse(day) - Date.parse(previous)) / 86_400_000);
          return (
            <li key={day} className="relative border-l-2 border-brand-200 pb-5 pl-5 last:border-transparent">
              <span
                aria-hidden="true"
                className="absolute top-1 -left-[7px] h-3 w-3 rounded-full bg-[var(--color-series-2)] ring-2 ring-brand-50"
              />
              <p className="text-sm font-semibold text-brand-900">
                {index === 0 ? 'Premier constat' : `Constaté de nouveau, ${daysLater(gap ?? 0)}`}
                <span className="font-normal text-slate-600">
                  {' '}
                  · {formatDate(pieces[0]?.observedAt ?? day, timeZone)}
                </span>
              </p>
              <ul className="mt-2 space-y-2">
                {pieces.map((piece, i) => (
                  <li key={`${piece.observedAt}-${i}`} className="overflow-hidden rounded-2xl bg-white shadow-sm">
                    {piece.photo ? (
                      <a href={fileUrl(data, piece.photo.src)} className="block">
                        <img
                          src={fileUrl(data, piece.photo.src)}
                          width={piece.photo.width}
                          height={piece.photo.height}
                          alt={`Constat n° ${constat.number}, ${formatDate(piece.observedAt, timeZone)}`}
                          loading="lazy"
                          className="h-auto w-full"
                        />
                      </a>
                    ) : null}
                    {piece.text ? <p className="p-3 whitespace-pre-line">{piece.text}</p> : null}
                  </li>
                ))}
              </ul>
            </li>
          );
        })}
      </ol>
    </section>
  );
}

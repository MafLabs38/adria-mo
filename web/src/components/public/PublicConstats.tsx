import { useMemo, useState } from 'react';
import { formatDateTime } from '../../lib/labels';
import { ageOf, recurrenceLabel, recurrenceOf, summaryOf } from '../../lib/indicators';
import { openSinceLabel } from '../../lib/openSince';
import { coverPhoto, fileUrl, type PublicConstat } from '../../lib/snapshot';
import StatusBadge from './StatusBadge';
import { useSnapshot } from './useSnapshot';

interface Props {
  /** The folder of the published data. */
  data: string;
  /** The address of the page of one constat. */
  detail: string;
  /** The address of the dashboard. */
  dashboard: string;
}

type Order = 'oldest' | 'recurring' | 'recent';

const ORDERS: { key: Order; label: string }[] = [
  { key: 'oldest', label: 'Les plus anciens' },
  { key: 'recurring', label: 'Qui reviennent' },
  { key: 'recent', label: 'Les plus récents' },
];

/** The age of a defect, in a tone that darkens with time: a defect open for months stands out. */
function ageTone(days: number): string {
  if (days >= 90) {
    return 'bg-red-100 text-red-900';
  }
  if (days >= 30) {
    return 'bg-amber-100 text-amber-900';
  }
  return 'bg-slate-100 text-slate-700';
}

interface Row {
  constat: PublicConstat;
  age: number;
  times: number;
  recurrence: string | null;
}

function Card({ row, data, detail }: Readonly<{ row: Row; data: string; detail: string }>) {
  const { constat } = row;
  const cover = coverPhoto(constat);
  return (
    <li>
      <a
        href={`${detail}?n=${constat.number}`}
        className="block overflow-hidden rounded-2xl bg-white shadow-sm ring-1 ring-brand-100 hover:ring-brand-400 focus-visible:outline-2 focus-visible:outline-brand-600"
      >
        {cover ? (
          <img
            src={fileUrl(data, cover.thumbnail)}
            alt=""
            loading="lazy"
            className="aspect-[16/9] w-full object-cover"
          />
        ) : (
          <div aria-hidden="true" className="aspect-[16/9] w-full bg-brand-100" />
        )}
        <div className="p-3">
          <p className="font-display text-lg leading-tight font-bold text-brand-900">{constat.title}</p>
          <p className="text-sm text-slate-600">{[constat.category, constat.location].filter(Boolean).join(' · ')}</p>
          <p className="mt-2 flex flex-wrap items-center gap-1.5 text-xs font-semibold">
            <StatusBadge status={constat.status} />
            <span className={`rounded-full px-2.5 py-0.5 ${ageTone(row.age)}`}>{openSinceLabel(row.age)}</span>
            {row.recurrence ? (
              <span className="rounded-full bg-[var(--color-series-2)]/15 px-2.5 py-0.5 text-orange-900">
                ↻ {row.recurrence}
              </span>
            ) : null}
          </p>
        </div>
      </a>
    </li>
  );
}

function Pill({ active, onClick, children }: Readonly<{ active: boolean; onClick: () => void; children: string }>) {
  return (
    <button
      type="button"
      aria-pressed={active}
      onClick={onClick}
      className={`shrink-0 rounded-full px-3 py-1.5 text-sm font-semibold ring-1 ${
        active ? 'bg-brand-700 text-white ring-brand-700' : 'bg-white text-brand-800 ring-brand-200 hover:bg-brand-50'
      }`}
    >
      {children}
    </button>
  );
}

export default function PublicConstats({ data, detail, dashboard }: Readonly<Props>) {
  const state = useSnapshot(data);
  const [category, setCategory] = useState('');
  const [order, setOrder] = useState<Order>('oldest');

  const snapshot = state.kind === 'ready' ? state.snapshot : null;
  const rows = useMemo<Row[]>(() => {
    if (!snapshot) {
      return [];
    }
    const now = new Date();
    return snapshot.constats.map((constat) => {
      const recurrence = recurrenceOf(constat, snapshot.timeZone);
      return {
        constat,
        age: ageOf(constat, now, snapshot.timeZone),
        times: recurrence.times,
        recurrence: recurrenceLabel(recurrence),
      };
    });
  }, [snapshot]);
  const categories = useMemo(
    () =>
      [...new Map(rows.map((r) => [r.constat.categoryKey, r.constat.category])).entries()].sort((a, b) =>
        a[1].localeCompare(b[1], 'fr'),
      ),
    [rows],
  );

  if (state.kind === 'loading') {
    return <p className="text-slate-600">Chargement des constats…</p>;
  }
  if (state.kind === 'error') {
    return (
      <p role="alert" className="rounded-xl bg-red-50 p-3 text-red-900">
        Les constats ne peuvent pas être affichés pour l'instant. Réessayez dans un moment.
      </p>
    );
  }
  if (state.kind === 'none' || rows.length === 0) {
    return <p className="text-slate-600">Aucun constat publié pour l'instant.</p>;
  }

  const summary = summaryOf(
    rows.map((r) => r.constat),
    new Date(),
    state.snapshot.timeZone,
  );
  const shown = rows
    .filter((r) => !category || r.constat.categoryKey === category)
    .sort((a, b) => {
      if (order === 'recurring') {
        return b.times - a.times || b.age - a.age;
      }
      return order === 'oldest' ? b.age - a.age : a.age - b.age;
    });

  return (
    <div className="space-y-4">
      <a
        href={dashboard}
        className="grid grid-cols-3 gap-2 rounded-2xl bg-brand-700 p-4 text-white hover:bg-brand-800 focus-visible:outline-2 focus-visible:outline-brand-600"
      >
        <span>
          <span className="block text-3xl font-semibold">{summary.open}</span>
          <span className="text-sm text-brand-100">défauts ouverts</span>
        </span>
        <span>
          <span className="block text-3xl font-semibold">{summary.oldest?.days ?? 0} j</span>
          <span className="text-sm text-brand-100">le plus ancien</span>
        </span>
        <span>
          <span className="block text-3xl font-semibold">{summary.recurring}</span>
          <span className="text-sm text-brand-100">qui reviennent</span>
        </span>
        <span className="col-span-3 text-sm font-semibold underline">Voir le tableau de bord →</span>
      </a>

      <div className="-mx-4 flex gap-2 overflow-x-auto px-4 pb-1" role="group" aria-label="Catégorie">
        <Pill active={category === ''} onClick={() => setCategory('')}>
          Toutes
        </Pill>
        {categories.map(([key, label]) => (
          <Pill key={key} active={category === key} onClick={() => setCategory(key)}>
            {label}
          </Pill>
        ))}
      </div>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-sm text-slate-600" aria-live="polite">
          {shown.length} constat{shown.length > 1 ? 's' : ''}
        </p>
        <label className="text-sm text-slate-700">
          <span className="mr-1">Trier :</span>
          <select
            value={order}
            onChange={(e) => setOrder(e.target.value as Order)}
            className="rounded-lg border border-slate-300 bg-white p-1.5"
          >
            {ORDERS.map((o) => (
              <option key={o.key} value={o.key}>
                {o.label}
              </option>
            ))}
          </select>
        </label>
      </div>
      <ul className="grid gap-3 sm:grid-cols-2">
        {shown.map((row) => (
          <Card key={row.constat.number} row={row} data={data} detail={detail} />
        ))}
      </ul>
      <p className="text-xs text-slate-500">
        À jour au {formatDateTime(state.snapshot.publishedAt, state.snapshot.timeZone)}
      </p>
    </div>
  );
}

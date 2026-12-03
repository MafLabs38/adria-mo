import { formatDate, formatDateTime } from '../../lib/labels';
import {
  byAge,
  byCategory,
  byFamily,
  byMonth,
  byPlace,
  dayOf,
  mostRecurring,
  RECURRING_TIMES,
  summaryOf,
  timesSeen,
  type Slice,
} from '../../lib/indicators';
import { percent } from '../../lib/charts';
import type { Snapshot } from '../../lib/snapshot';
import ChartCard from '../charts/ChartCard';
import MonthColumns from '../charts/MonthColumns';
import RankedBars from '../charts/RankedBars';
import Ring from '../charts/Ring';
import TimesStrip from '../charts/TimesStrip';
import { useSnapshot } from './useSnapshot';

function Tile({ label, value, hint }: Readonly<{ label: string; value: string; hint?: string }>) {
  return (
    <div className="rounded-2xl bg-white p-3 shadow-sm ring-1 ring-brand-100">
      <p className="text-sm text-slate-600">{label}</p>
      <p className="text-2xl font-semibold text-slate-900">{value}</p>
      {hint ? <p className="line-clamp-2 text-xs text-slate-600">{hint}</p> : null}
    </div>
  );
}

const rows = (slices: Slice[]) => slices.map((s) => [s.label, s.count]);

function Dashboard({ snapshot, detail }: Readonly<{ snapshot: Snapshot; detail: string }>) {
  const now = new Date();
  const { constats, timeZone } = snapshot;
  const summary = summaryOf(constats, now, timeZone);
  const families = byFamily(constats);
  const categories = byCategory(constats, timeZone);
  const places = byPlace(constats, timeZone);
  const ages = byAge(constats, now, timeZone);
  const months = byMonth(constats, now, timeZone);
  const recurring = mostRecurring(constats, timeZone);
  const to = dayOf(now.toISOString(), timeZone);
  const from = `${months[0]?.key ?? to.slice(0, 7)}-01`;
  const days = (n: number) => (n > 1 ? `${n} jours` : `${n} jour`);

  return (
    <div className="space-y-4">
      <section aria-label="L'essentiel" className="rounded-3xl bg-brand-700 p-5 text-white">
        <p className="text-6xl font-semibold">{summary.open}</p>
        <p className="text-lg">défauts ouverts dans les parties communes</p>
        <p className="mt-2 text-sm text-brand-100">À jour au {formatDateTime(snapshot.publishedAt, timeZone)}</p>
      </section>
      <div className="grid grid-cols-2 gap-2">
        <Tile
          label="Le plus ancien"
          value={summary.oldest ? days(summary.oldest.days) : '—'}
          {...(summary.oldest ? { hint: summary.oldest.constat.title } : {})}
        />
        <Tile label="Ancienneté médiane" value={days(summary.medianDays)} hint="la moitié des défauts dure plus" />
        <Tile
          label="Défauts qui reviennent"
          value={String(summary.recurring)}
          hint={`constatés ${RECURRING_TIMES} fois ou plus`}
        />
        <Tile label="Constats des 30 derniers jours" value={String(summary.lastThirtyDays)} />
      </div>

      {recurring.length > 0 ? (
        <section aria-labelledby="revient" className="rounded-2xl bg-white p-4 shadow-sm ring-1 ring-brand-100">
          <h2 id="revient" className="font-display text-lg font-bold text-brand-900">
            Ce qui revient
          </h2>
          <p className="text-sm text-slate-600">
            Réparé, puis cassé de nouveau : chaque point est un jour où le défaut a été constaté.
          </p>
          <ul className="mt-3 space-y-4">
            {recurring.map(({ constat, recurrence }) => (
              <li key={constat.number}>
                <a href={`${detail}?n=${constat.number}`} className="font-semibold text-brand-800 underline">
                  {constat.title}
                </a>
                <p className="text-sm text-slate-700">
                  {recurrence.times} fois en {days(recurrence.spanDays)}
                  {recurrence.everyDays === null ? '' : `, en moyenne tous les ${days(recurrence.everyDays)}`}
                </p>
                <TimesStrip
                  days={timesSeen(constat, timeZone)}
                  from={from}
                  to={to}
                  label={`Constaté le ${timesSeen(constat, timeZone)
                    .map((d) => formatDate(`${d}T12:00:00Z`, 'UTC'))
                    .join(', ')}`}
                />
              </li>
            ))}
          </ul>
          <p aria-hidden="true" className="mt-1 flex justify-between text-xs text-slate-500">
            <span>{formatDate(`${from}T12:00:00Z`, 'UTC')}</span>
            <span>aujourd'hui</span>
          </p>
        </section>
      ) : null}

      <ChartCard
        title="Mois par mois"
        caption="Les défauts constatés chaque mois : les nouveaux, et ceux qui reviennent après une réparation ou une relance."
        table={{ head: ['Mois', 'Nouveaux', 'Revenus'], rows: months.map((m) => [m.label, m.first, m.again]) }}
      >
        <MonthColumns months={months} />
      </ChartCard>

      <ChartCard
        title="De quoi il s'agit"
        caption="Les défauts ouverts, par grande famille."
        table={{
          head: ['Famille', 'Défauts', 'Part'],
          rows: families.map((s) => [s.label, s.count, percent(s.count / Math.max(1, summary.open))]),
        }}
      >
        <Ring slices={families} unit="défauts" />
      </ChartCard>

      <ChartCard
        title="Ce qui pèse"
        caption="Les constats des défauts ouverts, par nature, rechutes comprises."
        table={{ head: ['Catégorie', 'Constats'], rows: rows(categories) }}
      >
        <RankedBars slices={categories} unit="constats" tone="bg-[var(--color-series-1)]" />
      </ChartCard>

      <ChartCard
        title="Où ça casse"
        caption="Les constats par lieu, rechutes comprises."
        table={{ head: ['Lieu', 'Constats'], rows: rows(places) }}
      >
        <RankedBars slices={places} unit="constats" />
      </ChartCard>

      <ChartCard
        title="Depuis combien de temps"
        caption="Les défauts ouverts, par ancienneté."
        table={{ head: ['Ancienneté', 'Défauts'], rows: rows(ages) }}
      >
        <RankedBars slices={ages} unit="défauts" tone="bg-accent-500" />
      </ChartCard>

      <section className="rounded-2xl bg-brand-50 p-4 text-sm text-slate-700 ring-1 ring-brand-200">
        <h2 className="font-display text-lg font-bold text-brand-900">Bientôt</h2>
        <p>
          Les interventions et les signalements au bailleur donneront le délai de réponse et de réparation, à comparer
          aux engagements du bailleur ; le chiffrage donnera le coût cumulé des réparations qui ne tiennent pas.
        </p>
      </section>
    </div>
  );
}

/** The public dashboard (spec §8), read from the published snapshot only. */
export default function PublicDashboard({ data, detail }: Readonly<{ data: string; detail: string }>) {
  const state = useSnapshot(data);
  if (state.kind === 'loading') {
    return <p className="text-slate-600">Chargement…</p>;
  }
  if (state.kind === 'error') {
    return (
      <p role="alert" className="rounded-xl bg-red-50 p-3 text-red-900">
        Le tableau de bord ne peut pas être affiché pour l'instant. Réessayez dans un moment.
      </p>
    );
  }
  if (state.kind === 'none' || state.snapshot.constats.length === 0) {
    return <p className="text-slate-600">Aucun constat publié pour l'instant.</p>;
  }
  return <Dashboard snapshot={state.snapshot} detail={detail} />;
}

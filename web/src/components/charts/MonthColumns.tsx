import { useState } from 'react';
import { niceMax } from '../../lib/charts';
import type { Month } from '../../lib/indicators';

const HEIGHT = 140;

/**
 * Month by month, the defects seen for the first time and those seen again, stacked: a month where the second part grows is a
 * month where repairs did not hold.
 */
export default function MonthColumns({ months }: Readonly<{ months: Month[] }>) {
  const [hovered, setHovered] = useState<string | null>(null);
  const top = niceMax(Math.max(...months.map((m) => m.first + m.again)));
  const scale = (n: number) => (n / top) * HEIGHT;
  return (
    <div>
      <ul className="mb-2 flex gap-4 text-sm text-slate-700">
        <li className="flex items-center gap-1.5">
          <span aria-hidden="true" className="h-3 w-3 rounded-sm bg-[var(--color-series-1)]" /> Nouveaux défauts
        </li>
        <li className="flex items-center gap-1.5">
          <span aria-hidden="true" className="h-3 w-3 rounded-sm bg-[var(--color-series-2)]" /> Défauts revenus
        </li>
      </ul>
      <div className="relative" style={{ height: HEIGHT + 24 }}>
        <div aria-hidden="true" className="absolute inset-x-0 border-t border-slate-200" style={{ top: 0 }} />
        <div aria-hidden="true" className="absolute inset-x-0 border-t border-slate-200" style={{ top: HEIGHT / 2 }} />
        <span
          aria-hidden="true"
          className="absolute -top-2 right-0 bg-white pl-1 text-[11px] text-slate-500 tabular-nums"
        >
          {top}
        </span>
        <ol
          className="absolute inset-x-0 top-0 flex items-end justify-around border-b border-slate-300"
          style={{ height: HEIGHT }}
        >
          {months.map((m) => {
            const total = m.first + m.again;
            return (
              <li
                key={m.key}
                className="relative flex h-full w-full max-w-12 flex-col items-center justify-end"
                onMouseEnter={() => setHovered(m.key)}
                onMouseLeave={() => setHovered(null)}
                title={`${m.label} : ${m.first} nouveaux, ${m.again} revenus`}
              >
                {total > 0 ? (
                  <span className="mb-0.5 text-xs font-semibold text-slate-900 tabular-nums">{total}</span>
                ) : null}
                <div className="flex w-6 flex-col gap-[2px]">
                  {m.again > 0 ? (
                    <div className="rounded-t bg-[var(--color-series-2)]" style={{ height: scale(m.again) - 1 }} />
                  ) : null}
                  {m.first > 0 ? (
                    <div
                      className={`bg-[var(--color-series-1)] ${m.again > 0 ? '' : 'rounded-t'}`}
                      style={{ height: scale(m.first) - 1 }}
                    />
                  ) : null}
                </div>
                {hovered === m.key ? (
                  <span className="absolute -top-14 z-10 rounded-lg bg-slate-900 px-2 py-1 text-xs whitespace-nowrap text-white shadow">
                    {m.first} nouveau{m.first > 1 ? 'x' : ''} · {m.again} revenu{m.again > 1 ? 's' : ''}
                  </span>
                ) : null}
              </li>
            );
          })}
        </ol>
        <ol
          aria-hidden="true"
          className="absolute inset-x-0 flex justify-around text-xs text-slate-600"
          style={{ top: HEIGHT + 6 }}
        >
          {months.map((m) => (
            <li key={m.key} className="w-full max-w-12 text-center">
              {m.label}
            </li>
          ))}
        </ol>
      </div>
    </div>
  );
}

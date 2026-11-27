import { useState } from 'react';
import { percent, ringArcs } from '../../lib/charts';
import type { Slice } from '../../lib/indicators';

const SERIES = [1, 2, 3, 4, 5, 6].map((n) => `var(--color-series-${n})`);

function colorOf(slice: Slice, index: number): string {
  return slice.key === 'autres' ? 'var(--color-series-other)' : (SERIES[index] ?? 'var(--color-series-other)');
}

/** A ring split into at most six parts (the rest folded into "Autres"), with a legend that names and counts each part. */
export default function Ring({ slices, unit }: Readonly<{ slices: Slice[]; unit: string }>) {
  const [hovered, setHovered] = useState<number | null>(null);
  const total = slices.reduce((sum, s) => sum + s.count, 0);
  const arcs = ringArcs(
    slices.map((s) => s.count),
    100,
    100,
    92,
    58,
  );
  const shown = hovered === null ? null : slices[hovered];
  return (
    <div className="flex flex-wrap items-center gap-4">
      <svg
        viewBox="0 0 200 200"
        className="h-44 w-44 flex-none"
        role="img"
        aria-label={`Répartition de ${total} ${unit}`}
      >
        {arcs.map((arc, i) =>
          arc.d ? (
            <path
              key={slices[i]?.key}
              d={arc.d}
              fill={colorOf(slices[i] as Slice, i)}
              stroke="#fff"
              strokeWidth={2}
              opacity={hovered === null || hovered === i ? 1 : 0.35}
              onMouseEnter={() => setHovered(i)}
              onMouseLeave={() => setHovered(null)}
            >
              <title>{`${slices[i]?.label} : ${slices[i]?.count} ${unit} (${percent(arc.share)})`}</title>
            </path>
          ) : null,
        )}
        <text x="100" y="98" textAnchor="middle" className="fill-slate-900 text-[34px] font-semibold">
          {shown ? shown.count : total}
        </text>
        <text x="100" y="122" textAnchor="middle" className="fill-slate-600 text-[13px]">
          {shown ? percent(shown.count / total) : unit}
        </text>
      </svg>
      <ul className="min-w-40 flex-1 space-y-1 text-sm">
        {slices.map((slice, i) => (
          <li
            key={slice.key}
            className="flex items-center gap-2"
            onMouseEnter={() => setHovered(i)}
            onMouseLeave={() => setHovered(null)}
          >
            <span
              aria-hidden="true"
              className="h-3 w-3 flex-none rounded-sm"
              style={{ background: colorOf(slice, i) }}
            />
            <span className="flex-1 text-slate-800">{slice.label}</span>
            <span className="font-semibold text-slate-900 tabular-nums">{slice.count}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}

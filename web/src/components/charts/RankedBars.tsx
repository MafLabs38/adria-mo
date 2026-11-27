import type { Slice } from '../../lib/indicators';

/** Ranked horizontal bars in one color, the value at the tip; parts with a natural order (age bands) keep it. */
export default function RankedBars({
  slices,
  unit,
  tone = 'bg-brand-600',
}: Readonly<{ slices: Slice[]; unit: string; tone?: string }>) {
  const largest = Math.max(1, ...slices.map((s) => s.count));
  return (
    <ul className="space-y-2">
      {slices.map((slice) => (
        <li key={slice.key} title={`${slice.label} : ${slice.count} ${unit}`}>
          <div className="text-sm text-slate-800">{slice.label}</div>
          <div className="flex items-center gap-2">
            <div className="h-4 flex-1">
              <div
                className={`h-4 rounded-r ${tone}`}
                style={{ width: slice.count === 0 ? '0' : `max(4px, ${(slice.count / largest) * 100}%)` }}
              />
            </div>
            <span className="w-8 text-right text-sm font-semibold text-slate-900 tabular-nums">{slice.count}</span>
          </div>
        </li>
      ))}
    </ul>
  );
}

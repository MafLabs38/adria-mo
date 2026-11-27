import { position } from '../../lib/charts';

/** The days a defect was seen on, as dots on a strip of the last months: the rhythm at which it comes back. */
export default function TimesStrip({
  days,
  from,
  to,
  label,
}: Readonly<{ days: string[]; from: string; to: string; label: string }>) {
  return (
    <div className="relative mt-2 h-4" role="img" aria-label={label}>
      <div aria-hidden="true" className="absolute inset-x-0 top-1/2 h-px bg-slate-300" />
      {days.map((day) => (
        <span
          key={day}
          aria-hidden="true"
          title={day.split('-').reverse().join('/')}
          className="absolute top-1/2 h-3 w-3 -translate-x-1/2 -translate-y-1/2 rounded-full bg-[var(--color-series-2)] ring-2 ring-white"
          style={{ left: `${position(day, from, to) * 100}%` }}
        />
      ))}
    </div>
  );
}

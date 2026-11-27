import { useId, type ReactNode } from 'react';

/** A chart with its title, what it shows, and its figures in a table (the colors never carry a value alone). */
export default function ChartCard({
  title,
  caption,
  children,
  table,
}: Readonly<{
  title: string;
  caption?: string;
  children: ReactNode;
  table: { head: string[]; rows: (string | number)[][] };
}>) {
  const id = useId();
  return (
    <section aria-labelledby={id} className="rounded-2xl bg-white p-4 shadow-sm ring-1 ring-brand-100">
      <h2 id={id} className="font-display text-lg font-bold text-brand-900">
        {title}
      </h2>
      {caption ? <p className="text-sm text-slate-600">{caption}</p> : null}
      <div className="mt-3">{children}</div>
      <details className="mt-3 text-sm">
        <summary className="cursor-pointer text-brand-700 underline">Voir les chiffres</summary>
        <table className="mt-2 w-full text-left tabular-nums">
          <thead>
            <tr>
              {table.head.map((h) => (
                <th key={h} className="border-b border-slate-200 py-1 font-semibold">
                  {h}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {table.rows.map((row) => (
              <tr key={String(row[0])}>
                {row.map((cell, i) => (
                  <td key={`${String(row[0])}-${i}`} className="border-b border-slate-100 py-1">
                    {cell}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </details>
    </section>
  );
}

/** The geometry of the dashboard's charts (SVG), apart from React so it is tested. */

export interface Arc {
  /** The SVG path of the slice of a ring. */
  d: string;
  /** Its share of the whole, from 0 to 1. */
  share: number;
}

const point = (cx: number, cy: number, r: number, angle: number) =>
  `${(cx + r * Math.sin(angle)).toFixed(2)} ${(cy - r * Math.cos(angle)).toFixed(2)}`;

/**
 * The slices of a ring, clockwise from the top, one per value; a zero draws nothing. A single slice is a whole ring (drawn in
 * two halves, since one arc cannot close on itself).
 */
export function ringArcs(values: readonly number[], cx: number, cy: number, outer: number, inner: number): Arc[] {
  const total = values.reduce((sum, v) => sum + Math.max(0, v), 0);
  let angle = 0;
  return values.map((value) => {
    const share = total > 0 ? Math.max(0, value) / total : 0;
    if (share === 0) {
      return { d: '', share };
    }
    const start = angle;
    const end = share >= 1 ? start + 2 * Math.PI - 1e-4 : start + share * 2 * Math.PI;
    angle = end;
    const large = end - start > Math.PI ? 1 : 0;
    const d = [
      `M ${point(cx, cy, outer, start)}`,
      `A ${outer} ${outer} 0 ${large} 1 ${point(cx, cy, outer, end)}`,
      `L ${point(cx, cy, inner, end)}`,
      `A ${inner} ${inner} 0 ${large} 0 ${point(cx, cy, inner, start)}`,
      'Z',
    ].join(' ');
    return { d, share };
  });
}

/** A round top for an axis: 1, 2, 5 or 10 times a power of ten, at least the largest value. */
export function niceMax(value: number): number {
  if (value <= 0) {
    return 1;
  }
  const power = 10 ** Math.floor(Math.log10(value));
  const step = [1, 2, 5, 10].find((m) => m * power >= value) ?? 10;
  return step * power;
}

/** "46 %" (French spacing), rounded; under one percent "< 1 %". */
export function percent(share: number): string {
  if (share > 0 && share < 0.005) {
    return '< 1 %';
  }
  return `${Math.round(share * 100)} %`;
}

/** Where a day falls on a strip from `from` to `to` (calendar days "YYYY-MM-DD"), from 0 to 1. */
export function position(day: string, from: string, to: string): number {
  const span = Date.parse(to) - Date.parse(from);
  if (span <= 0) {
    return 0;
  }
  return Math.min(1, Math.max(0, (Date.parse(day) - Date.parse(from)) / span));
}

/** The share of a part of a ring for its centre: "46 %", or `fallback` when the ring is empty (no 0/0). */
export function shareLabel(count: number, total: number, fallback: string): string {
  return total > 0 ? percent(count / total) : fallback;
}

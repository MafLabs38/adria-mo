import { withSlash } from './paths';

/**
 * The public snapshot the back end publishes (spec §10.2, `constats.json`): the only data the public page reads. It is read in
 * the browser, so the page shows the last publication even while the back end is down.
 */

export interface PublicPhoto {
  src: string;
  thumbnail: string;
  width: number;
  height: number;
}

export interface PublicPiece {
  observedAt: string;
  text: string | null;
  photo: PublicPhoto | null;
}

export interface PublicConstat {
  number: number;
  title: string;
  /** The stable key of the category, for filters. */
  categoryKey: string;
  /** Its label, in French. */
  category: string;
  location: string | null;
  status: string;
  firstObservedAt: string;
  updatedAt: string;
  pieces: PublicPiece[];
}

/** A petition as the public sees it: its text, how many people signed, never a name (spec §14). */
export interface PublicPetition {
  id: number;
  title: string;
  text: string;
  /** The fingerprint of the title and the text, the one in the receipt of every signer. */
  fingerprint: string;
  status: 'open' | 'closed';
  signatures: number;
  openedAt: string;
  closedAt: string | null;
}

export interface Snapshot {
  version: number;
  publishedAt: string;
  timeZone: string;
  constats: PublicConstat[];
  petitions: PublicPetition[];
}

/** The format this page reads; a newer one is refused rather than shown wrong. */
export const SNAPSHOT_VERSION = 1;

/** The folder of the published data, from the build setting, else `data/` under the base path. */
export function dataUrl(base: string, configured: string | undefined): string {
  const url = configured?.trim() ? configured.trim() : `${withSlash(base)}data/`;
  return url.endsWith('/') ? url : `${url}/`;
}

/** The address of a published file (a photo), from a path relative to the snapshot. */
export function fileUrl(data: string, path: string): string {
  if (path.startsWith('/') || path.includes('..') || path.includes(':')) {
    throw new RangeError(`Not a relative path of the snapshot: ${path}`);
  }
  return `${data}${path}`;
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/** Checks the shape of a parsed `constats.json`: the page shows nothing rather than a half-read snapshot. */
export function parseSnapshot(json: unknown): Snapshot {
  if (!isObject(json) || json['version'] !== SNAPSHOT_VERSION) {
    throw new TypeError('Unknown snapshot format.');
  }
  const { publishedAt, timeZone, constats, petitions } = json;
  if (
    typeof publishedAt !== 'string' ||
    typeof timeZone !== 'string' ||
    !Array.isArray(constats) ||
    (petitions !== undefined && !Array.isArray(petitions))
  ) {
    throw new TypeError('Incomplete snapshot.');
  }
  // A snapshot published before the petitions existed has no such list: it reads as "no petition".
  for (const petition of petitions ?? []) {
    if (
      !isObject(petition) ||
      typeof petition['id'] !== 'number' ||
      typeof petition['title'] !== 'string' ||
      typeof petition['text'] !== 'string' ||
      typeof petition['signatures'] !== 'number' ||
      (petition['status'] !== 'open' && petition['status'] !== 'closed')
    ) {
      throw new TypeError('Incomplete petition in the snapshot.');
    }
  }
  for (const constat of constats) {
    if (
      !isObject(constat) ||
      typeof constat['number'] !== 'number' ||
      typeof constat['title'] !== 'string' ||
      typeof constat['firstObservedAt'] !== 'string' ||
      !Array.isArray(constat['pieces'])
    ) {
      throw new TypeError('Incomplete constat in the snapshot.');
    }
  }
  return { ...(json as unknown as Snapshot), petitions: (petitions ?? []) as PublicPetition[] };
}

/** The first photo of a constat, for its card. */
export function coverPhoto(constat: PublicConstat): PublicPhoto | null {
  return constat.pieces.find((piece) => piece.photo !== null)?.photo ?? null;
}

/** The petition that is open, the most recent one, or `undefined`. */
export function openPetition(snapshot: Snapshot): PublicPetition | undefined {
  return snapshot.petitions.find((petition) => petition.status === 'open');
}

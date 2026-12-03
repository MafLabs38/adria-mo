import type { Api } from './api';

/** A puzzle given by the back end (spec §14.5): a picture with a hole, and the piece that fits it. */
export interface Puzzle {
  id: string;
  /** The picture, a PNG in base64. */
  background: string;
  /** The piece, a PNG in base64, as tall as the picture, with the piece at the height of the hole. */
  piece: string;
  width: number;
  height: number;
  pieceWidth: number;
}

/** What the signer did with the piece, as the back end judges it. */
export interface PuzzleAnswer {
  x: number;
  durationMs: number;
  moves: number;
}

export function fetchPuzzle(api: Api): Promise<Puzzle> {
  return api.get<Puzzle>('/public/petitions/puzzle');
}

/** Gives the piece's place; the back end answers with the ticket to sign with, or refuses (400). */
export async function answerPuzzle(api: Api, id: string, answer: PuzzleAnswer): Promise<string> {
  const result = await api.post<{ ticket: string }>(
    `/public/petitions/puzzle/${encodeURIComponent(id)}/answer`,
    answer,
  );
  return result.ticket;
}

/** The furthest the piece goes: the right edge of the picture. */
export function maxPosition(puzzle: Pick<Puzzle, 'width' | 'pieceWidth'>): number {
  return puzzle.width - puzzle.pieceWidth;
}

/** A position kept inside the picture, as a whole number of pixels. */
export function clampPosition(position: number, puzzle: Pick<Puzzle, 'width' | 'pieceWidth'>): number {
  return Math.round(Math.min(Math.max(position, 0), maxPosition(puzzle)));
}

/** A data address for a PNG in base64. */
export function pngSource(base64: string): string {
  return `data:image/png;base64,${base64}`;
}

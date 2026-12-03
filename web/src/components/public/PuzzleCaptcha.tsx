import { useEffect, useRef, useState } from 'react';
import type { Api } from '../../lib/api';
import { answerPuzzle, clampPosition, fetchPuzzle, maxPosition, pngSource, type Puzzle } from '../../lib/puzzle';

interface Props {
  api: Api;
  /** Called with the ticket when the piece fits, and with `null` when a new puzzle replaces a solved or a failed one. */
  onTicket: (ticket: string | null) => void;
  /** The puzzle is fetched once this is true; before, its place is held empty so nothing moves when it appears. */
  active: boolean;
}

type Phase = 'idle' | 'loading' | 'ready' | 'checking' | 'solved' | 'wrong' | 'unavailable';

/** The keyboard moves the piece by this many pixels of the picture. */
const STEP = 6;

/**
 * The puzzle before the signature button (spec §14.5): slide the piece into its hole. It works with a finger, a mouse or the
 * arrow keys, and needs no reading.
 */
export default function PuzzleCaptcha({ api, onTicket, active }: Readonly<Props>) {
  const [puzzle, setPuzzle] = useState<Puzzle | null>(null);
  const [phase, setPhase] = useState<Phase>('idle');
  const [position, setShown] = useState(0);
  // The latest place of the piece, read when the finger lifts (a render may not have happened yet).
  const latest = useRef(0);
  const setPosition = (next: number) => {
    latest.current = next;
    setShown(next);
  };
  const track = useRef<HTMLDivElement>(null);
  const handle = useRef<HTMLDivElement>(null);
  // What the hand did, for the back end to tell a hand from a script.
  const gesture = useRef({ startedAt: 0, moves: 0, from: 0, origin: 0 });

  // The first puzzle, when the page opens. A new one after a signature is a new component (the form changes its key).
  useEffect(() => {
    if (!active) {
      return undefined;
    }
    let current = true;
    fetchPuzzle(api).then(
      (next) => {
        if (current) {
          setPuzzle(next);
          setPhase('ready');
        }
      },
      () => current && setPhase('unavailable'),
    );
    return () => {
      current = false;
    };
  }, [api, active]);

  /** A wrong answer uses the puzzle up: a new one replaces it. */
  function replace() {
    gesture.current = { startedAt: 0, moves: 0, from: 0, origin: 0 };
    setPhase('loading');
    setPosition(0);
    onTicket(null);
    fetchPuzzle(api).then(
      (next) => {
        setPuzzle(next);
        setPhase('wrong');
      },
      () => setPhase('unavailable'),
    );
  }

  // The finger moves the handle along the track; the piece follows in proportion, so the handle stays under the finger.
  const piecePerPixel = () => {
    const travel = (track.current?.clientWidth ?? 0) - (handle.current?.offsetWidth ?? 0);
    return puzzle && travel > 0 ? maxPosition(puzzle) / travel : 1;
  };

  async function release(final: number) {
    if (!puzzle) {
      return;
    }
    setPhase('checking');
    const durationMs = Math.round(performance.now() - gesture.current.startedAt);
    try {
      onTicket(await answerPuzzle(api, puzzle.id, { x: final, durationMs, moves: gesture.current.moves }));
      setPhase('solved');
    } catch {
      replace();
    }
  }

  function start(event: React.PointerEvent<HTMLDivElement>) {
    if (phase !== 'ready' && phase !== 'wrong') {
      return;
    }
    event.currentTarget.setPointerCapture(event.pointerId);
    gesture.current = { startedAt: performance.now(), moves: 0, from: event.clientX, origin: latest.current };
  }

  function move(event: React.PointerEvent<HTMLDivElement>) {
    if (!puzzle || !event.currentTarget.hasPointerCapture(event.pointerId)) {
      return;
    }
    gesture.current.moves += 1;
    setPosition(
      clampPosition(gesture.current.origin + (event.clientX - gesture.current.from) * piecePerPixel(), puzzle),
    );
  }

  function end(event: React.PointerEvent<HTMLDivElement>) {
    if (!event.currentTarget.hasPointerCapture(event.pointerId)) {
      return;
    }
    event.currentTarget.releasePointerCapture(event.pointerId);
    void release(latest.current);
  }

  function key(event: React.KeyboardEvent<HTMLDivElement>) {
    if (!puzzle || (phase !== 'ready' && phase !== 'wrong')) {
      return;
    }
    if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
      event.preventDefault();
      if (gesture.current.moves === 0) {
        gesture.current.startedAt = performance.now();
      }
      gesture.current.moves += 1;
      setPosition(clampPosition(latest.current + (event.key === 'ArrowRight' ? STEP : -STEP), puzzle));
    } else if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      void release(latest.current);
    }
  }

  if (phase === 'unavailable') {
    return (
      <p role="alert" className="text-lg font-semibold text-red-800">
        Le puzzle ne s’affiche pas. Rechargez la page, ou signez sur papier auprès des administrateurs.
      </p>
    );
  }

  const ratio = puzzle ? puzzle.height / puzzle.width : 0.5;
  return (
    <div className="space-y-2">
      <p id="puzzle-help" className="text-xl font-bold text-slate-900">
        {phase === 'solved' ? '✔ Bravo, c’est bien placé.' : 'Glissez le morceau à sa place.'}
      </p>
      <div
        className="relative w-full max-w-[320px] select-none overflow-hidden rounded-xl border-2 border-slate-400 bg-slate-200"
        style={{ aspectRatio: puzzle ? `${puzzle.width} / ${puzzle.height}` : `1 / ${ratio}` }}
      >
        {puzzle ? (
          <>
            <img
              src={pngSource(puzzle.background)}
              alt=""
              className="absolute inset-0 h-full w-full"
              draggable={false}
            />
            <img
              src={pngSource(puzzle.piece)}
              alt=""
              className="absolute top-0 h-full"
              style={{
                left: `${(position / puzzle.width) * 100}%`,
                width: `${(puzzle.pieceWidth / puzzle.width) * 100}%`,
              }}
              draggable={false}
            />
          </>
        ) : null}
      </div>
      <div
        ref={track}
        className={`relative h-14 w-full max-w-[320px] rounded-full border-2 ${phase === 'solved' ? 'border-green-700 bg-green-50' : 'border-slate-400 bg-white'}`}
      >
        <div
          ref={handle}
          role="slider"
          tabIndex={phase === 'solved' ? -1 : 0}
          aria-label="Morceau du puzzle"
          aria-describedby="puzzle-help"
          aria-valuemin={0}
          aria-valuemax={puzzle ? maxPosition(puzzle) : 0}
          aria-valuenow={position}
          aria-disabled={phase === 'solved' || phase === 'checking' || phase === 'loading' || phase === 'idle'}
          onPointerDown={start}
          onPointerMove={move}
          onPointerUp={end}
          onPointerCancel={end}
          onKeyDown={key}
          onDragStart={(event) => event.preventDefault()}
          className={`absolute top-1 flex h-10 w-14 touch-none select-none items-center justify-center rounded-full text-2xl font-bold text-white ${phase === 'solved' ? 'bg-green-700' : 'cursor-grab bg-brand-800'}`}
          style={{ left: puzzle ? `calc((100% - 3.5rem) * ${position / maxPosition(puzzle)})` : 0 }}
        >
          {phase === 'solved' ? '✔' : '→'}
        </div>
      </div>
      {phase === 'wrong' ? (
        <p role="status" className="text-lg font-semibold text-red-800">
          Ce n’est pas tout à fait ça. Voici un autre puzzle : essayez encore.
        </p>
      ) : null}
    </div>
  );
}

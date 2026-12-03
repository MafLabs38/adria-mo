import { signatureCount } from '../../lib/petition';
import { openPetition } from '../../lib/snapshot';
import { useSnapshot } from './useSnapshot';

interface Props {
  data: string;
  /** The address of the petition page. */
  petition: string;
}

/** A call to sign on the home page, only while a petition is open. Nothing is shown while the snapshot loads or fails. */
export default function PetitionBanner({ data, petition }: Readonly<Props>) {
  const state = useSnapshot(data);
  const open = state.kind === 'ready' ? openPetition(state.snapshot) : undefined;
  if (open === undefined) {
    return null;
  }
  return (
    <aside aria-label="Pétition en cours" className="mb-5 rounded-3xl bg-brand-900 p-5 text-white shadow-sm">
      <p className="text-sm font-semibold tracking-wide text-brand-200 uppercase">Pétition en cours</p>
      <p className="mt-1 font-display text-2xl font-extrabold">{open.title}</p>
      <p className="mt-1 text-lg">{signatureCount(open.signatures)}</p>
      <a
        href={`${petition}?n=${open.id}`}
        className="mt-3 inline-block rounded-2xl bg-white px-6 py-3 text-xl font-bold text-brand-900 hover:bg-brand-50 focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-white"
      >
        Lire et signer
      </a>
    </aside>
  );
}

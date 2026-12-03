import { useCallback, useState, useSyncExternalStore, type SyntheticEvent } from 'react';
import { Api, ApiError } from '../../lib/api';
import { formatDate } from '../../lib/labels';
import {
  askToSign,
  confirmSignature,
  deadLinkMessage,
  emptySignForm,
  fieldMessages,
  problemMessage,
  readMailLink,
  signatureCount,
  withdrawSignature,
  type Confirmed,
  type MailLink,
  type SignForm,
} from '../../lib/petition';
import { openPetition, type PublicPetition, type Snapshot } from '../../lib/snapshot';
import PuzzleCaptcha from './PuzzleCaptcha';
import { useSnapshot } from './useSnapshot';

interface Props {
  data: string;
  /** The address of the back end's API, already resolved by the page. */
  api: string;
  /** The address of the list of constats, for the way back. */
  list: string;
}

const BIG_BUTTON =
  'w-full rounded-2xl bg-brand-700 px-6 py-4 text-xl font-bold text-white shadow-sm hover:bg-brand-800 focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-brand-700 disabled:opacity-60 sm:w-auto';

function readId(): number | null {
  if (globalThis.location === undefined) {
    return null;
  }
  const value = Number(new URLSearchParams(globalThis.location.search).get('n'));
  return Number.isInteger(value) && value > 0 ? value : null;
}

function subscribeToHash(notify: () => void): () => void {
  globalThis.addEventListener('hashchange', notify);
  return () => globalThis.removeEventListener('hashchange', notify);
}

/** The part of the address after the `#`, where the links of the mails keep their secret (it never reaches a server log). */
function useHash(): string {
  return useSyncExternalStore(
    subscribeToHash,
    () => globalThis.location.hash,
    () => '',
  );
}

/** The petition of the address (`?n=`), or, with no number, the one that is open. */
function findPetition(snapshot: Snapshot, id: number | null): PublicPetition | undefined {
  return id === null ? openPetition(snapshot) : snapshot.petitions.find((petition) => petition.id === id);
}

function unavailableText(failed: boolean): string {
  return failed
    ? 'La pétition ne peut pas être affichée pour l’instant. Réessayez dans un moment.'
    : 'Il n’y a pas de pétition à cette adresse.';
}

function Notice({ tone, children }: Readonly<{ tone: 'good' | 'bad'; children: React.ReactNode }>) {
  if (tone === 'bad') {
    return (
      <div role="alert" className="rounded-2xl bg-red-50 p-4 text-lg text-red-900 ring-1 ring-red-200">
        {children}
      </div>
    );
  }
  return (
    <output className="block rounded-2xl bg-brand-50 p-4 text-lg text-brand-900 ring-1 ring-brand-200">
      {children}
    </output>
  );
}

function TextField({
  label,
  hint,
  error,
  name,
  ...input
}: Readonly<
  { label: string; hint?: string | undefined; error?: string | undefined; name: string } & Omit<
    React.InputHTMLAttributes<HTMLInputElement>,
    'name'
  >
>) {
  const hintId = `${name}-hint`;
  const errorId = `${name}-error`;
  return (
    <div>
      <label htmlFor={name} className="block text-lg font-semibold text-slate-900">
        {label}
      </label>
      {hint ? (
        <p id={hintId} className="text-base text-slate-700">
          {hint}
        </p>
      ) : null}
      <input
        id={name}
        name={name}
        aria-invalid={error ? true : undefined}
        aria-describedby={[hint ? hintId : '', error ? errorId : ''].filter(Boolean).join(' ') || undefined}
        className={`mt-1 w-full rounded-xl border-2 bg-white px-4 py-3 text-xl text-slate-900 ${error ? 'border-red-600' : 'border-slate-400'}`}
        {...input}
      />
      {error ? (
        <p id={errorId} className="mt-1 text-lg font-semibold text-red-800">
          {error}
        </p>
      ) : null}
    </div>
  );
}

function SignForm({ petition, api }: Readonly<{ petition: PublicPetition; api: Api }>) {
  const [form, setForm] = useState<SignForm>(emptySignForm);
  const [website, setWebsite] = useState('');
  const [errors, setErrors] = useState<Partial<Record<keyof SignForm, string>>>({});
  const [problem, setProblem] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [sent, setSent] = useState(false);
  // The puzzle is asked for when the person starts on the form, not when the page opens: a visitor who only reads costs the back end nothing.
  const [started, setStarted] = useState(false);
  // The puzzle's ticket, and a counter that asks for a new puzzle once a ticket is spent.
  const [ticket, setTicket] = useState<string | null>(null);
  const [puzzles, setPuzzles] = useState(0);
  const onTicket = useCallback((next: string | null) => {
    setTicket(next);
    if (next !== null) {
      // The sentence that asked for the puzzle has been answered.
      setProblem(null);
    }
  }, []);

  const set = (field: keyof SignForm) => (event: React.ChangeEvent<HTMLInputElement>) => {
    setForm((previous) => ({ ...previous, [field]: event.target.value }));
    // The sentence under a field goes away as soon as the person works on it.
    setErrors((previous) => ({ ...previous, [field]: undefined }));
  };

  async function submit(event: SyntheticEvent) {
    event.preventDefault();
    setBusy(true);
    setErrors({});
    setProblem(null);
    try {
      await askToSign(api, petition.id, form, website, ticket ?? '');
      setSent(true);
      setTicket(null);
      setPuzzles((count) => count + 1);
    } catch (error) {
      const fields = error instanceof ApiError && error.status === 400 ? fieldMessages(error) : {};
      setErrors(fields);
      setProblem(Object.keys(fields).length > 0 ? null : problemMessage(error));
      // A mistake in a field keeps the solved puzzle; any other answer has spent it (if there was one).
      if (ticket !== null && Object.keys(fields).length === 0) {
        setTicket(null);
        setPuzzles((count) => count + 1);
      }
    } finally {
      setBusy(false);
    }
  }

  if (sent) {
    return (
      <div className="space-y-3">
        <Notice tone="good">
          <p className="text-xl font-bold">Merci. Regardez vos mails.</p>
          <p className="mt-2">
            Nous venons de vous envoyer un message à <strong>{form.email.trim()}</strong>.
          </p>
          <p className="mt-2">
            Ouvrez-le et appuyez sur le lien. <strong>Votre signature ne compte qu’après.</strong>
          </p>
          <p className="mt-2 text-base">Rien reçu ? Regardez dans les courriers indésirables (spam).</p>
        </Notice>
        <button type="button" onClick={() => setSent(false)} className="text-lg font-semibold text-brand-800 underline">
          Je me suis trompé : recommencer
        </button>
      </div>
    );
  }

  return (
    <form
      onSubmit={(event) => void submit(event)}
      onFocus={() => setStarted(true)}
      noValidate
      className="space-y-5"
      aria-label="Signer la pétition"
    >
      <h2 className="font-display text-2xl font-extrabold text-brand-900">Je signe</h2>
      <TextField
        label="Votre prénom"
        name="firstName"
        autoComplete="given-name"
        value={form.firstName}
        onChange={set('firstName')}
        error={errors.firstName}
      />
      <TextField
        label="Votre nom"
        name="lastName"
        autoComplete="family-name"
        value={form.lastName}
        onChange={set('lastName')}
        error={errors.lastName}
      />
      <TextField
        label="Votre adresse mail"
        name="email"
        type="email"
        inputMode="email"
        autoComplete="email"
        hint="Nous vous envoyons un mail pour vérifier que c’est bien vous."
        value={form.email}
        onChange={set('email')}
        error={errors.email}
      />
      <TextField
        label="Votre cage et votre étage (facultatif)"
        name="place"
        hint="Exemple : cage B, 3ᵉ étage"
        value={form.place}
        onChange={set('place')}
        error={errors.place}
      />
      {/* A field no person sees or reaches: only a robot fills it. */}
      <div aria-hidden="true" className="absolute -left-[9999px] h-0 w-0 overflow-hidden">
        <label>
          <span>Ne pas remplir</span>
          <input
            tabIndex={-1}
            autoComplete="off"
            name="website"
            value={website}
            onChange={(event) => setWebsite(event.target.value)}
          />
        </label>
      </div>
      <PuzzleCaptcha key={puzzles} api={api} onTicket={onTicket} active={started} />
      {problem ? <Notice tone="bad">{problem}</Notice> : null}
      <button type="submit" disabled={busy} className={BIG_BUTTON}>
        {busy ? 'Un instant…' : 'Je signe'}
      </button>
      <p className="text-base text-slate-700">
        Votre nom reste privé : on ne montre que le nombre de signatures. Vous pourrez retirer votre signature quand
        vous voulez.
      </p>
    </form>
  );
}

function ConfirmView({ link, petition, api }: Readonly<{ link: MailLink; petition: PublicPetition; api: Api }>) {
  const [state, setState] = useState<
    | { kind: 'ask' }
    | { kind: 'busy' }
    | { kind: 'confirmed'; result: Confirmed }
    | { kind: 'withdrawn'; title: string }
    | { kind: 'failed'; message: string }
  >({ kind: 'ask' });

  async function act() {
    setState({ kind: 'busy' });
    try {
      if (link.action === 'confirm') {
        setState({ kind: 'confirmed', result: await confirmSignature(api, link.token) });
      } else {
        setState({ kind: 'withdrawn', title: (await withdrawSignature(api, link.token)).petitionTitle });
      }
    } catch (error) {
      const dead = error instanceof ApiError && error.status === 404;
      setState({ kind: 'failed', message: dead ? deadLinkMessage(link.action) : problemMessage(error) });
    }
  }

  if (state.kind === 'confirmed') {
    const { result } = state;
    return (
      <Notice tone="good">
        <p className="text-xl font-bold">Votre signature est enregistrée. Merci {result.firstName}.</p>
        <p className="mt-2">
          Votre référence : <strong>{result.reference}</strong>
        </p>
        <p className="mt-2 text-base">
          {result.receiptSent
            ? 'Un mail de reçu vous a été envoyé. Gardez-le : c’est votre preuve.'
            : 'Nous n’avons pas pu vous envoyer le mail de reçu. Notez votre référence.'}
        </p>
      </Notice>
    );
  }
  if (state.kind === 'withdrawn') {
    return (
      <Notice tone="good">
        <p className="text-xl font-bold">Votre signature est retirée.</p>
        <p className="mt-2">Votre nom et votre adresse sont effacés.</p>
      </Notice>
    );
  }
  const confirm = link.action === 'confirm';
  const buttonLabel = confirm ? 'Je confirme' : 'Je retire ma signature';
  return (
    <div className="space-y-4">
      <h2 className="font-display text-2xl font-extrabold text-brand-900">
        {confirm ? 'Dernière étape' : 'Retirer ma signature'}
      </h2>
      <p className="text-lg">
        {confirm
          ? 'Appuyez sur le bouton pour que votre signature compte.'
          : 'Appuyez sur le bouton pour retirer votre signature. Votre nom et votre adresse seront effacés.'}
      </p>
      {state.kind === 'failed' ? <Notice tone="bad">{state.message}</Notice> : null}
      <button type="button" disabled={state.kind === 'busy'} onClick={() => void act()} className={BIG_BUTTON}>
        {state.kind === 'busy' ? 'Un instant…' : buttonLabel}
      </button>
      {state.kind === 'failed' && confirm && petition.status === 'open' ? (
        <div className="rounded-3xl bg-white p-5 shadow-sm ring-1 ring-brand-100">
          <SignForm petition={petition} api={api} />
        </div>
      ) : null}
    </div>
  );
}

export default function PetitionPage({ data, api, list }: Readonly<Props>) {
  const state = useSnapshot(data);
  const [client] = useState(() => new Api(api));
  const [id] = useState(readId);
  const link = readMailLink(useHash());

  const back = (
    <a href={list} className="text-lg font-semibold text-brand-700 underline">
      ← Retour aux constats
    </a>
  );
  if (state.kind === 'loading') {
    return <p className="text-lg text-slate-700">Chargement…</p>;
  }
  const snapshot = state.kind === 'ready' ? state.snapshot : null;
  const petition = snapshot === null ? undefined : findPetition(snapshot, id);
  if (snapshot === null || petition === undefined) {
    const text = unavailableText(state.kind === 'error');
    return (
      <div className="space-y-3">
        <p role="alert" className="text-lg text-slate-800">
          {text}
        </p>
        {back}
      </div>
    );
  }

  const isOpen = petition.status === 'open';
  const timeZone = snapshot.timeZone;
  return (
    <article className="max-w-2xl space-y-6">
      <header className="space-y-2">
        <p className="text-base font-semibold tracking-wide text-brand-700 uppercase">Pétition</p>
        <h1 className="font-display text-3xl font-extrabold text-brand-900">{petition.title}</h1>
        {link ? null : <p className="text-lg font-semibold text-slate-900">{signatureCount(petition.signatures)}</p>}
        {isOpen ? null : (
          <p className="text-lg text-slate-700">
            Cette pétition est terminée
            {petition.closedAt ? ` depuis le ${formatDate(petition.closedAt, timeZone)}` : ''}.
          </p>
        )}
      </header>
      <div className="text-lg leading-relaxed whitespace-pre-line text-slate-900">{petition.text}</div>
      {link ? <ConfirmView key={link.token} link={link} petition={petition} api={client} /> : null}
      {isOpen && link === null ? (
        <div className="rounded-3xl bg-white p-5 shadow-sm ring-1 ring-brand-100">
          <SignForm petition={petition} api={client} />
        </div>
      ) : null}
      <details className="text-base text-slate-700">
        <summary className="cursor-pointer font-semibold">Comment savoir que le texte n’a pas changé ?</summary>
        <p className="mt-2">
          Chaque signataire reçoit par mail le code de contrôle du texte qu’il a signé. C’est le même que celui-ci. Si
          un seul mot change, le code change.
        </p>
        <p className="mt-2 font-mono break-all">{petition.fingerprint}</p>
      </details>
      {back}
    </article>
  );
}

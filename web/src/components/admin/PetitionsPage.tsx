import { useCallback, useEffect, useState, type SyntheticEvent } from 'react';
import { ApiError, type Api } from '../../lib/api';
import { formatDateTime } from '../../lib/labels';
import {
  pendingNote,
  petitionStatus,
  signatureLine,
  type PetitionAdmin,
  type Report,
  type SignatureAdmin,
} from '../../lib/petition';
import PetitionReport from './PetitionReport';
import { ErrorMessage, inputClass, Panel, primaryButton, secondaryButton } from './ui';

function codesOf(error: unknown): Record<string, string[]> {
  return error instanceof ApiError ? error.codes : {};
}

function PetitionForm({
  api,
  petition,
  onSaved,
  onCancel,
}: Readonly<{ api: Api; petition: PetitionAdmin | null; onSaved: () => void; onCancel: () => void }>) {
  const [title, setTitle] = useState(petition?.title ?? '');
  const [text, setText] = useState(petition?.text ?? '');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const problems = codesOf(error);

  async function save(event: SyntheticEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const body = { title, text };
      await (petition ? api.put(`/petitions/${petition.id}`, body) : api.post('/petitions', body));
      onSaved();
    } catch (error_) {
      setError(error_);
    } finally {
      setBusy(false);
    }
  }

  async function remove() {
    if (petition && globalThis.confirm('Supprimer cette pétition en préparation ?')) {
      setBusy(true);
      try {
        await api.delete(`/petitions/${petition.id}`);
        onSaved();
      } catch (error_) {
        setError(error_);
        setBusy(false);
      }
    }
  }

  return (
    <Panel title={petition ? 'Modifier la pétition' : 'Nouvelle pétition'}>
      <form onSubmit={(event) => void save(event)} className="space-y-3" noValidate>
        <label className="block font-medium">
          <span>Titre</span>
          <input
            className={inputClass}
            value={title}
            maxLength={120}
            onChange={(event) => setTitle(event.target.value)}
          />
        </label>
        {problems['title'] ? (
          <p className="text-sm text-red-800">Le titre est obligatoire (120 caractères au plus).</p>
        ) : null}
        <label className="block font-medium">
          <span>Texte</span>
          <textarea
            className={`${inputClass} min-h-48`}
            value={text}
            maxLength={6000}
            onChange={(event) => setText(event.target.value)}
          />
        </label>
        <p className="text-sm text-slate-600">
          Écrivez simplement, en phrases courtes. Une fois la pétition ouverte, le texte ne change plus : c’est ce que
          les signataires ont signé.
        </p>
        {problems['text'] ? (
          <p className="text-sm text-red-800">Le texte est obligatoire (6 000 caractères au plus).</p>
        ) : null}
        <ErrorMessage error={Object.keys(problems).length > 0 ? null : error} />
        <div className="flex flex-wrap gap-2">
          <button type="submit" className={primaryButton} disabled={busy}>
            Enregistrer
          </button>
          <button type="button" className={secondaryButton} disabled={busy} onClick={onCancel}>
            Annuler
          </button>
          {petition ? (
            <button
              type="button"
              className={`${secondaryButton} ml-auto`}
              disabled={busy}
              onClick={() => void remove()}
            >
              Supprimer
            </button>
          ) : null}
        </div>
      </form>
    </Panel>
  );
}

function PaperForm({ api, petition, onAdded }: Readonly<{ api: Api; petition: PetitionAdmin; onAdded: () => void }>) {
  const [firstName, setFirstName] = useState('');
  const [lastName, setLastName] = useState('');
  const [place, setPlace] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const problems = codesOf(error);

  async function add(event: SyntheticEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await api.post(`/petitions/${petition.id}/signatures`, { firstName, lastName, place });
      setFirstName('');
      setLastName('');
      setPlace('');
      onAdded();
    } catch (error_) {
      setError(error_);
    } finally {
      setBusy(false);
    }
  }

  return (
    <form
      onSubmit={(event) => void add(event)}
      className="space-y-2"
      noValidate
      aria-label="Ajouter une signature papier"
    >
      <p className="font-semibold">Ajouter une signature recueillie sur papier</p>
      <div className="grid gap-2 sm:grid-cols-3">
        <label className="block text-sm font-medium">
          <span>Prénom</span>
          <input className={inputClass} value={firstName} onChange={(event) => setFirstName(event.target.value)} />
        </label>
        <label className="block text-sm font-medium">
          <span>Nom</span>
          <input className={inputClass} value={lastName} onChange={(event) => setLastName(event.target.value)} />
        </label>
        <label className="block text-sm font-medium">
          <span>Cage, étage (facultatif)</span>
          <input className={inputClass} value={place} onChange={(event) => setPlace(event.target.value)} />
        </label>
      </div>
      {problems['firstName'] || problems['lastName'] ? (
        <p className="text-sm text-red-800">Le prénom et le nom sont obligatoires.</p>
      ) : null}
      <ErrorMessage error={Object.keys(problems).length > 0 ? null : error} />
      <button type="submit" className={secondaryButton} disabled={busy}>
        Ajouter
      </button>
    </form>
  );
}

function Signatures({
  api,
  petition,
  timeZone,
  onChanged,
}: Readonly<{ api: Api; petition: PetitionAdmin; timeZone: string; onChanged: () => void }>) {
  const [lines, setLines] = useState<SignatureAdmin[] | null>(null);
  const [error, setError] = useState<unknown>(null);
  const load = useCallback(
    () => api.get<SignatureAdmin[]>(`/petitions/${petition.id}/signatures`).then(setLines, setError),
    [api, petition.id],
  );
  useEffect(() => void load(), [load, petition.confirmed, petition.pending]);

  async function remove(line: SignatureAdmin) {
    if (globalThis.confirm(`Supprimer la signature de ${line.firstName} ${line.lastName} ? Son nom sera effacé.`)) {
      try {
        await api.delete(`/petitions/${petition.id}/signatures/${line.id}`);
        onChanged();
      } catch (error_) {
        setError(error_);
      }
    }
  }

  return (
    <div className="space-y-3">
      <ErrorMessage error={error} />
      {petition.status === 'open' ? <PaperForm api={api} petition={petition} onAdded={onChanged} /> : null}
      {pendingNote(petition.pending) ? <p className="text-sm text-slate-700">{pendingNote(petition.pending)}</p> : null}
      {lines === null ? <p className="text-sm text-slate-600">Chargement…</p> : null}
      {lines?.length === 0 ? <p className="text-sm text-slate-600">Aucune signature pour l’instant.</p> : null}
      <ul className="divide-y divide-slate-100">
        {lines?.map((line) => (
          <li key={line.id} className="flex items-start gap-2 py-2 text-sm">
            <div className="grow">
              <p className="font-semibold">{signatureLine(line)}</p>
              <p className="text-slate-600">
                {line.reference}
                {line.email ? ` · ${line.email}` : ''}
                {line.confirmedAt ? ` · enregistrée le ${formatDateTime(line.confirmedAt, timeZone)}` : ''}
              </p>
            </div>
            <button type="button" className="text-red-800 underline" onClick={() => void remove(line)}>
              Supprimer
            </button>
          </li>
        ))}
      </ul>
    </div>
  );
}

function Item({
  api,
  petition,
  timeZone,
  onChanged,
  onEdit,
  onReport,
}: Readonly<{
  api: Api;
  petition: PetitionAdmin;
  timeZone: string;
  onChanged: () => void;
  onEdit: () => void;
  onReport: () => void;
}>) {
  const [showing, setShowing] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const status = petitionStatus(petition.status);

  async function move(action: 'open' | 'close', question: string) {
    if (globalThis.confirm(question)) {
      try {
        await api.post(`/petitions/${petition.id}/${action}`);
        onChanged();
      } catch (error_) {
        setError(error_);
      }
    }
  }

  return (
    <li className="space-y-2 py-3">
      <div>
        <p className="font-semibold">
          {petition.title} <span className={`rounded-full px-2 py-0.5 text-xs ${status.tone}`}>{status.label}</span>
        </p>
        {petition.status === 'draft' ? null : (
          <p className="text-sm text-slate-700">
            {petition.confirmed} signature{petition.confirmed > 1 ? 's' : ''}
            {petition.paper > 0 ? ` (dont ${petition.paper} sur papier)` : ''}
            {petition.openedAt ? ` · ouverte le ${formatDateTime(petition.openedAt, timeZone)}` : ''}
          </p>
        )}
      </div>
      <ErrorMessage error={error} />
      <div className="flex flex-wrap gap-2">
        {petition.status === 'draft' ? (
          <>
            <button type="button" className={secondaryButton} onClick={onEdit}>
              Modifier
            </button>
            <button
              type="button"
              className={primaryButton}
              onClick={() =>
                void move('open', 'Ouvrir la pétition ? Elle devient publique et son texte ne pourra plus changer.')
              }
            >
              Ouvrir aux signatures
            </button>
          </>
        ) : (
          <>
            <button type="button" className={secondaryButton} onClick={() => setShowing(!showing)}>
              {showing ? 'Masquer les signatures' : 'Voir les signatures'}
            </button>
            <button type="button" className={secondaryButton} onClick={onReport}>
              Liste à remettre
            </button>
            {petition.status === 'open' ? (
              <button
                type="button"
                className={secondaryButton}
                onClick={() => void move('close', 'Terminer la pétition ? On ne pourra plus la signer.')}
              >
                Terminer
              </button>
            ) : null}
          </>
        )}
      </div>
      {showing ? <Signatures api={api} petition={petition} timeZone={timeZone} onChanged={onChanged} /> : null}
    </li>
  );
}

export default function PetitionsPage({ api, timeZone }: Readonly<{ api: Api; timeZone: string }>) {
  const [petitions, setPetitions] = useState<PetitionAdmin[] | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [editing, setEditing] = useState<{ petition: PetitionAdmin | null } | null>(null);
  const [report, setReport] = useState<Report | null>(null);

  const load = useCallback(
    () =>
      api.get<PetitionAdmin[]>('/petitions').then((loaded) => {
        setPetitions(loaded);
        setError(null);
      }, setError),
    [api],
  );
  useEffect(() => void load(), [load]);

  async function showReport(petition: PetitionAdmin) {
    try {
      setReport(await api.get<Report>(`/petitions/${petition.id}/report`));
    } catch (error_) {
      setError(error_);
    }
  }

  if (report) {
    return <PetitionReport report={report} timeZone={timeZone} onClose={() => setReport(null)} />;
  }
  if (editing) {
    return (
      <PetitionForm
        api={api}
        petition={editing.petition}
        onCancel={() => setEditing(null)}
        onSaved={() => {
          setEditing(null);
          void load();
        }}
      />
    );
  }
  return (
    <Panel title="Pétitions">
      <p className="text-sm text-slate-700">
        Une pétition se signe sur la page publique avec un prénom, un nom et une adresse mail confirmée. Pour ceux qui
        n’ont pas de mail, ajoutez les signatures recueillies sur papier.
      </p>
      <ErrorMessage error={error} />
      <button type="button" className={primaryButton} onClick={() => setEditing({ petition: null })}>
        Nouvelle pétition
      </button>
      {petitions === null ? <p className="text-sm text-slate-600">Chargement…</p> : null}
      {petitions?.length === 0 ? <p className="text-sm text-slate-600">Aucune pétition pour l’instant.</p> : null}
      <ul className="divide-y divide-slate-100">
        {petitions?.map((petition) => (
          <Item
            key={petition.id}
            api={api}
            petition={petition}
            timeZone={timeZone}
            onChanged={() => void load()}
            onEdit={() => setEditing({ petition })}
            onReport={() => void showReport(petition)}
          />
        ))}
      </ul>
    </Panel>
  );
}

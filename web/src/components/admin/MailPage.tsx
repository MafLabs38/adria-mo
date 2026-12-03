import { useCallback, useEffect, useState } from 'react';
import type { Api } from '../../lib/api';
import { formatDateTime } from '../../lib/labels';
import {
  emptyForm,
  failureText,
  formatLocalDateTime,
  formOf,
  scheduleLabel,
  type MailInfo,
  type MailLogEntry,
  type MailPreview,
  type MailRoutine,
} from '../../lib/mail';
import MailPreviewView from './MailPreviewView';
import MailRoutineForm from './MailRoutineForm';
import { ErrorMessage, Panel, primaryButton, secondaryButton } from './ui';

type Editing = { routine: MailRoutine | null } | null;

function RoutineItem({
  routine,
  timeZone,
  busy,
  onPreview,
  onSend,
  onEdit,
}: Readonly<{
  routine: MailRoutine;
  timeZone: string;
  busy: boolean;
  onPreview: () => void;
  onSend: () => void;
  onEdit: () => void;
}>) {
  const failure = failureText(routine.lastError, routine.retriesStopped);
  return (
    <li className="space-y-2 py-3">
      <div>
        <p className="font-semibold">{routine.name}</p>
        <p className="text-sm text-slate-700">
          {scheduleLabel(routine)}
          {routine.nextSend ? ` · prochain envoi : ${formatLocalDateTime(routine.nextSend)}` : ' · en pause'}
        </p>
        <p className="text-sm text-slate-600">
          À : {routine.to.replaceAll('\n', ', ')}
          {routine.lastSentAt
            ? ` · dernier envoi : ${formatDateTime(routine.lastSentAt, timeZone)}`
            : ' · jamais envoyé'}
        </p>
        {failure ? <p className="text-sm text-red-800">{failure}</p> : null}
      </div>
      <div className="flex flex-wrap gap-2">
        <button type="button" className={secondaryButton} disabled={busy} onClick={onPreview}>
          Aperçu
        </button>
        <button type="button" className={secondaryButton} disabled={busy} onClick={onSend}>
          Envoyer maintenant
        </button>
        <button type="button" className={secondaryButton} disabled={busy} onClick={onEdit}>
          Modifier
        </button>
      </div>
    </li>
  );
}

function constatsText(numbers: number[]): string {
  return numbers.length > 0 ? ', constats ' + numbers.map((n) => 'n° ' + String(n)).join(', ') : '';
}

function History({ entries, timeZone }: Readonly<{ entries: MailLogEntry[]; timeZone: string }>) {
  if (entries.length === 0) {
    return <p className="text-sm text-slate-600">Aucun mail n’est encore parti.</p>;
  }
  return (
    <ul className="divide-y divide-slate-100">
      {entries.map((entry) => (
        <li key={entry.id} className="py-2 text-sm">
          <p className="font-semibold">
            {entry.succeeded ? 'Envoyé' : 'Échec'} · {formatDateTime(entry.at, timeZone)} ·{' '}
            {entry.kind === 'scheduled' ? 'planifié' : 'à la demande'}
          </p>
          <p className="break-words">{entry.subject || entry.routineName}</p>
          <p className="text-slate-600">
            {entry.recipients} destinataire(s), {entry.photos} photo(s)
            {constatsText(entry.constatIds)}
            {entry.error ? ` · ${entry.error}` : ''}
          </p>
        </li>
      ))}
    </ul>
  );
}

export default function MailPage({ api, timeZone }: Readonly<{ api: Api; timeZone: string }>) {
  const [info, setInfo] = useState<MailInfo | null>(null);
  const [routines, setRoutines] = useState<MailRoutine[]>([]);
  const [history, setHistory] = useState<MailLogEntry[]>([]);
  const [editing, setEditing] = useState<Editing>(null);
  const [preview, setPreview] = useState<MailPreview | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  const load = useCallback(
    () =>
      Promise.all([
        api.get<MailInfo>('/mail/info'),
        api.get<MailRoutine[]>('/mail/routines'),
        api.get<MailLogEntry[]>('/mail/history'),
      ]).then(([loadedInfo, loadedRoutines, loadedHistory]) => {
        setInfo(loadedInfo);
        setRoutines(loadedRoutines);
        setHistory(loadedHistory);
      }, setError),
    [api],
  );
  useEffect(() => void load(), [load]);

  const act = async (action: () => Promise<void>) => {
    setError(null);
    setNotice(null);
    setBusy(true);
    try {
      await action();
    } catch (error_) {
      setError(error_);
    } finally {
      setBusy(false);
      await load();
    }
  };

  const showPreview = (routine: MailRoutine) =>
    act(async () => setPreview(await api.post<MailPreview>(`/mail/routines/${routine.id}/preview`)));

  const send = (routine: MailRoutine) => {
    if (!globalThis.confirm(`Envoyer maintenant « ${routine.name} » à ${routine.to.replaceAll('\n', ', ')} ?`)) {
      return Promise.resolve();
    }
    return act(async () => {
      await api.post(`/mail/routines/${routine.id}/send`);
      setNotice(`Le mail « ${routine.name} » est parti.`);
    });
  };

  const done = (message: string | null) => {
    setEditing(null);
    setNotice(message);
    void load();
  };

  if (!info) {
    return <ErrorMessage error={error} />;
  }
  return (
    <div className="space-y-4">
      {info.configured ? null : (
        <p className="rounded-lg bg-amber-50 p-3 text-sm text-amber-900">
          Ce serveur n’a pas de messagerie réglée : vous pouvez préparer les envois et les prévisualiser, mais rien ne
          partira.
        </p>
      )}
      {notice ? <output className="block rounded-lg bg-brand-50 p-3 text-sm text-brand-900">{notice}</output> : null}
      <ErrorMessage error={error} />

      {editing ? (
        <MailRoutineForm
          key={editing.routine?.id ?? 'new'}
          api={api}
          info={info}
          routine={editing.routine}
          initial={editing.routine ? formOf(editing.routine) : emptyForm()}
          onSaved={(saved) => done(`L’envoi « ${saved.name} » est enregistré.`)}
          onDeleted={() => done('L’envoi est supprimé.')}
          onCancel={() => setEditing(null)}
        />
      ) : (
        <Panel title="Mails au bailleur">
          <p className="text-sm text-slate-700">
            Un envoi planifié écrit un mail à partir de ce que contient l’application (constats nouveaux, constats
            ouverts, photos nouvelles) et l’envoie à l’heure choisie, depuis {info.from ?? 'votre adresse'}.
          </p>
          {routines.length === 0 ? (
            <p className="text-sm text-slate-600">Aucun envoi n’est encore préparé.</p>
          ) : (
            <ul className="divide-y divide-slate-100">
              {routines.map((routine) => (
                <RoutineItem
                  key={routine.id}
                  routine={routine}
                  timeZone={timeZone}
                  busy={busy}
                  onPreview={() => void showPreview(routine)}
                  onSend={() => void send(routine)}
                  onEdit={() => {
                    setPreview(null);
                    setEditing({ routine });
                  }}
                />
              ))}
            </ul>
          )}
          <button type="button" className={`${primaryButton} w-full`} onClick={() => setEditing({ routine: null })}>
            Nouvel envoi
          </button>
        </Panel>
      )}

      {preview ? <MailPreviewView preview={preview} info={info} onClose={() => setPreview(null)} /> : null}

      <Panel title="Historique des envois">
        <History entries={history} timeZone={timeZone} />
      </Panel>
    </div>
  );
}

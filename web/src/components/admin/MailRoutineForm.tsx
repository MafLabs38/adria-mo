import { useState, type ReactNode, type SyntheticEvent } from 'react';
import { ApiError, type Api } from '../../lib/api';
import {
  FREQUENCIES,
  LAST_DAY_OF_MONTH,
  WEEKDAYS,
  fieldProblems,
  type MailForm,
  type MailInfo,
  type MailRoutine,
} from '../../lib/mail';
import { ErrorMessage, inputClass, Panel, primaryButton, secondaryButton } from './ui';

function Field({
  label,
  problems,
  hint,
  children,
}: Readonly<{ label: string; problems?: string[] | undefined; hint?: string; children: ReactNode }>) {
  return (
    <div>
      <label className="block font-medium">
        <span>{label}</span>
        {children}
      </label>
      {hint ? <p className="mt-1 text-sm text-slate-600">{hint}</p> : null}
      {problems?.map((problem) => (
        <p key={problem} className="mt-1 text-sm text-red-800">
          {problem}
        </p>
      ))}
    </div>
  );
}

interface Props {
  api: Api;
  info: MailInfo;
  /** The routine being changed, or `null` for a new one. */
  routine: MailRoutine | null;
  initial: MailForm;
  onSaved: (routine: MailRoutine) => void;
  onDeleted: () => void;
  onCancel: () => void;
}

export default function MailRoutineForm({
  api,
  info,
  routine,
  initial,
  onSaved,
  onDeleted,
  onCancel,
}: Readonly<Props>) {
  const [form, setForm] = useState<MailForm>(initial);
  const [problems, setProblems] = useState<Record<string, string[]>>({});
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const set = <K extends keyof MailForm>(key: K, value: MailForm[K]) =>
    setForm((current) => ({ ...current, [key]: value }));

  const run = async (action: () => Promise<void>) => {
    setError(null);
    setProblems({});
    setBusy(true);
    try {
      await action();
    } catch (error_) {
      if (error_ instanceof ApiError && error_.status === 400) {
        setProblems(fieldProblems(error_));
      } else {
        setError(error_);
      }
    } finally {
      setBusy(false);
    }
  };

  const save = (event: SyntheticEvent) => {
    event.preventDefault();
    void run(async () => {
      const saved = routine
        ? await api.put<MailRoutine>(`/mail/routines/${routine.id}`, form)
        : await api.post<MailRoutine>('/mail/routines', form);
      onSaved(saved);
    });
  };

  const remove = () => {
    if (
      routine &&
      globalThis.confirm(`Supprimer l’envoi « ${routine.name} » ? L’historique de ses envois est gardé.`)
    ) {
      void run(async () => {
        await api.delete(`/mail/routines/${routine.id}`);
        onDeleted();
      });
    }
  };

  const addresses = `Séparées par des virgules, des espaces ou des retours à la ligne (${info.maxAddresses} au plus).`;
  return (
    <Panel title={routine ? `Modifier « ${routine.name} »` : 'Nouvel envoi'}>
      <form onSubmit={save} className="space-y-3">
        <Field label="Nom (pour vous)" problems={problems['name']}>
          <input
            className={inputClass}
            required
            maxLength={80}
            value={form.name}
            onChange={(e) => set('name', e.target.value)}
          />
        </Field>
        <Field label="À" problems={problems['to']} hint={addresses}>
          <textarea
            className={inputClass}
            rows={2}
            required
            value={form.to}
            onChange={(e) => set('to', e.target.value)}
          />
        </Field>
        <Field label="Copie (Cc)" problems={problems['cc']}>
          <textarea className={inputClass} rows={1} value={form.cc} onChange={(e) => set('cc', e.target.value)} />
        </Field>
        <Field label="Copie cachée (Cci)" problems={problems['bcc']}>
          <textarea className={inputClass} rows={1} value={form.bcc} onChange={(e) => set('bcc', e.target.value)} />
        </Field>
        <Field label="Objet" problems={problems['subject']}>
          <input
            className={inputClass}
            required
            maxLength={200}
            value={form.subject}
            onChange={(e) => set('subject', e.target.value)}
          />
        </Field>
        <Field label="Message" problems={problems['body']}>
          <textarea
            className={inputClass}
            rows={14}
            required
            maxLength={5000}
            value={form.body}
            onChange={(e) => set('body', e.target.value)}
          />
        </Field>
        <p className="text-sm text-slate-700">
          Variables que vous pouvez écrire dans l’objet et le message :{' '}
          {info.placeholders.map((name) => (
            <code
              key={name}
              className="mr-2 inline-block rounded bg-slate-100 px-1.5 py-0.5 text-xs"
            >{`{{${name}}}`}</code>
          ))}
        </p>

        <fieldset className="space-y-3 rounded-xl bg-slate-50 p-3">
          <legend className="px-1 font-medium">Quand</legend>
          <Field label="Fréquence" problems={problems['frequency']}>
            <select className={inputClass} value={form.frequency} onChange={(e) => set('frequency', e.target.value)}>
              {FREQUENCIES.map((f) => (
                <option key={f.key} value={f.key}>
                  {f.label}
                </option>
              ))}
            </select>
          </Field>
          {form.frequency === 'weekly' ? (
            <Field label="Le jour" problems={problems['weekday']}>
              <select
                className={inputClass}
                value={form.weekday}
                onChange={(e) => set('weekday', Number(e.target.value))}
              >
                {WEEKDAYS.map((d) => (
                  <option key={d.value} value={d.value}>
                    {d.label}
                  </option>
                ))}
              </select>
            </Field>
          ) : null}
          {form.frequency === 'monthly' ? (
            <Field label={`Le jour du mois (1 à ${LAST_DAY_OF_MONTH})`} problems={problems['dayOfMonth']}>
              <input
                className={inputClass}
                type="number"
                min={1}
                max={LAST_DAY_OF_MONTH}
                value={form.dayOfMonth}
                onChange={(e) => set('dayOfMonth', Number(e.target.value))}
              />
            </Field>
          ) : null}
          <Field label="À l’heure" problems={problems['sendTime']}>
            <input
              className={inputClass}
              type="time"
              required
              value={form.sendTime}
              onChange={(e) => set('sendTime', e.target.value)}
            />
          </Field>
          <label className="flex items-center gap-2 font-medium">
            <input type="checkbox" checked={form.enabled} onChange={(e) => set('enabled', e.target.checked)} />
            <span>Actif (décochez pour mettre en pause)</span>
          </label>
        </fieldset>

        <ErrorMessage error={error} />
        <div className="flex flex-wrap gap-2">
          <button type="submit" className={`${primaryButton} flex-1`} disabled={busy}>
            Enregistrer
          </button>
          <button type="button" className={secondaryButton} disabled={busy} onClick={onCancel}>
            Annuler
          </button>
          {routine ? (
            <button type="button" className={secondaryButton} disabled={busy} onClick={remove}>
              Supprimer
            </button>
          ) : null}
        </div>
      </form>
    </Panel>
  );
}

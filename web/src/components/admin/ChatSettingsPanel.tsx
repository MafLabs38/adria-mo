import { useEffect, useState, type SyntheticEvent } from 'react';
import type { Api } from '../../lib/api';
import { loadSettings, reminderOption, saveSettings, type ChatSettings } from '../../lib/chat';
import { ErrorMessage, inputClass, Panel, secondaryButton } from './ui';

/** The reminder mail of the messaging: after how long without reading, and where to write. Off by default. */
export default function ChatSettingsPanel({ api }: Readonly<{ api: Api }>) {
  const [settings, setSettings] = useState<ChatSettings | null>(null);
  const [minutes, setMinutes] = useState('');
  const [email, setEmail] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    loadSettings(api).then((loaded) => {
      setSettings(loaded);
      setMinutes(loaded.reminderMinutes === null ? '' : String(loaded.reminderMinutes));
      setEmail(loaded.email ?? '');
    }, setError);
  }, [api]);

  const save = (event: SyntheticEvent) => {
    event.preventDefault();
    saveSettings(api, minutes === '' ? null : Number(minutes), email).then((kept) => {
      setSettings(kept);
      setError(null);
      setSaved(true);
    }, setError);
  };

  return (
    <Panel title="Me prévenir par mail">
      <p className="text-sm text-slate-700">
        Si des messages restent sans lecture, Adria MO peut vous écrire. Le mail dit seulement qu’un message vous
        attend, jamais ce qu’il dit.
      </p>
      {settings?.mailAvailable === false ? (
        <p className="rounded-lg bg-amber-50 p-3 text-sm text-amber-900">
          L’envoi de mails n’est pas réglé sur ce serveur : le rappel est enregistré, mais rien ne partira.
        </p>
      ) : null}
      <ErrorMessage error={error} />
      {settings?.reminderError ? (
        <p role="alert" className="rounded-lg bg-red-50 p-3 text-sm text-red-900">
          Le dernier rappel n’a pas pu partir ({settings.reminderError}) : le serveur de mail n’a pas répondu ou a
          refusé l’adresse. Il ne sera pas renvoyé pour les mêmes messages. Corrigez votre adresse et enregistrez : un
          nouvel essai aura lieu.
        </p>
      ) : null}
      {settings === null ? null : (
        <form onSubmit={save} className="space-y-3">
          <div>
            <label className="block font-semibold" htmlFor="chat-delay">
              Me prévenir
            </label>
            <select
              id="chat-delay"
              className={inputClass}
              value={minutes}
              onChange={(event) => {
                setMinutes(event.target.value);
                setSaved(false);
              }}
            >
              {[null, ...settings.delays].map((delay) => (
                <option key={delay ?? 'never'} value={delay === null ? '' : String(delay)}>
                  {reminderOption(delay)}
                </option>
              ))}
            </select>
          </div>
          <div>
            <label className="block font-semibold" htmlFor="chat-email">
              Mon adresse mail
            </label>
            <input
              id="chat-email"
              type="email"
              className={inputClass}
              autoComplete="email"
              value={email}
              onChange={(event) => {
                setEmail(event.target.value);
                setSaved(false);
              }}
            />
          </div>
          <button type="submit" className={secondaryButton}>
            Enregistrer
          </button>
          {saved ? <output className="ml-3 text-sm font-semibold text-brand-800">Enregistré.</output> : null}
        </form>
      )}
    </Panel>
  );
}

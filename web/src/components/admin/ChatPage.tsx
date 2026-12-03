import { useCallback, useEffect, useRef, useState, type SyntheticEvent } from 'react';
import type { Api } from '../../lib/api';
import {
  firstNewId,
  loadMessages,
  loadState,
  markRead,
  MESSAGE_MAX_LENGTH,
  MESSAGES_POLL_MS,
  mergeMessages,
  newestId,
  sendMessage,
  type ChatMessage,
} from '../../lib/chat';
import { formatDateTime } from '../../lib/labels';
import ChatSettingsPanel from './ChatSettingsPanel';
import { ErrorMessage, inputClass, Panel, primaryButton } from './ui';

interface Props {
  api: Api;
  timeZone: string;
  /** Called once the thread has been marked read, so the badge of the menu follows. */
  onRead: () => void;
}

function Bubble({ message, timeZone }: Readonly<{ message: ChatMessage; timeZone: string }>) {
  const tone = message.mine ? 'ml-auto bg-brand-100' : 'mr-auto bg-white';
  return (
    <li className={`max-w-[85%] rounded-2xl p-3 shadow-sm ${tone}`}>
      <p className="text-sm font-semibold text-brand-800">
        {message.mine ? 'Vous' : message.author}
        <span className="ml-2 font-normal text-slate-600">{formatDateTime(message.createdAt, timeZone)}</span>
      </p>
      <p className="mt-1 whitespace-pre-wrap break-words">{message.text}</p>
    </li>
  );
}

/** The one thread of the administrators (spec §15). New messages come by looking again every few seconds. */
export default function ChatPage({ api, timeZone, onRead }: Readonly<Props>) {
  const [messages, setMessages] = useState<ChatMessage[] | null>(null);
  // What had been read when the page opened: "new" is drawn after it.
  const [readOnOpen, setReadOnOpen] = useState(0);
  const [error, setError] = useState<unknown>(null);
  const [draft, setDraft] = useState('');
  const [sending, setSending] = useState(false);
  const newest = useRef(0);
  const readUpTo = useRef(0);
  const end = useRef<HTMLLIElement>(null);

  const markAsRead = useCallback(() => {
    if (newest.current > readUpTo.current && document.visibilityState === 'visible') {
      const [before, upTo] = [readUpTo.current, newest.current];
      readUpTo.current = upTo;
      markRead(api, upTo).then(onRead, (failure: unknown) => {
        // Not read after all: the next look tries again.
        readUpTo.current = Math.min(readUpTo.current, before);
        setError(failure);
      });
    }
  }, [api, onRead]);

  const look = useCallback(() => {
    loadMessages(api, newest.current).then((fresh) => {
      setError(null);
      setMessages((shown) => mergeMessages(shown ?? [], fresh));
      newest.current = Math.max(newest.current, newestId(fresh));
      markAsRead();
    }, setError);
  }, [api, markAsRead]);

  useEffect(() => {
    // The place of the read marker is taken before the first look marks everything read.
    loadState(api).then((state) => {
      setReadOnOpen(state.lastReadMessageId);
      readUpTo.current = state.lastReadMessageId;
      look();
    }, setError);
    const timer = globalThis.setInterval(look, MESSAGES_POLL_MS);
    document.addEventListener('visibilitychange', markAsRead);
    return () => {
      globalThis.clearInterval(timer);
      document.removeEventListener('visibilitychange', markAsRead);
    };
  }, [api, look, markAsRead]);

  const count = messages?.length ?? 0;
  useEffect(() => {
    end.current?.scrollIntoView?.({ block: 'end' });
  }, [count]);

  const send = (event: SyntheticEvent) => {
    event.preventDefault();
    if (sending || draft.trim() === '') {
      return;
    }
    setSending(true);
    sendMessage(api, draft)
      .then((sent) => {
        setDraft('');
        setError(null);
        setMessages((shown) => mergeMessages(shown ?? [], [sent]));
        newest.current = Math.max(newest.current, sent.id);
        readUpTo.current = newest.current;
        onRead();
      }, setError)
      .finally(() => setSending(false));
  };

  const firstNew = firstNewId(messages ?? [], readOnOpen);
  return (
    <div className="space-y-4">
      <Panel title="Messagerie">
        <p className="text-sm text-slate-700">
          Un seul fil pour tous les administrateurs. Les messages restent entre vous.
        </p>
        <ErrorMessage error={error} />
        {messages === null ? <p>Chargement…</p> : null}
        {messages?.length === 0 ? (
          <p className="text-slate-700">Aucun message pour l’instant. Écrivez le premier.</p>
        ) : null}
        <ul
          aria-label="Messages"
          className="flex max-h-[60vh] flex-col gap-2 overflow-y-auto rounded-xl bg-slate-50 p-2"
        >
          {(messages ?? []).map((message) => (
            <Fragment key={message.id} message={message} timeZone={timeZone} isFirstNew={message.id === firstNew} />
          ))}
          <li ref={end} aria-hidden="true" />
        </ul>
        <form onSubmit={send} className="space-y-2">
          <label className="block font-semibold" htmlFor="chat-text">
            Votre message
          </label>
          <textarea
            id="chat-text"
            className={inputClass}
            rows={3}
            maxLength={MESSAGE_MAX_LENGTH}
            value={draft}
            onChange={(event) => setDraft(event.target.value)}
          />
          <button type="submit" className={primaryButton} disabled={sending || draft.trim() === ''}>
            Envoyer
          </button>
        </form>
      </Panel>
      <ChatSettingsPanel api={api} />
    </div>
  );
}

function Fragment({
  message,
  timeZone,
  isFirstNew,
}: Readonly<{ message: ChatMessage; timeZone: string; isFirstNew: boolean }>) {
  return (
    <>
      {isFirstNew ? (
        <li className="flex items-center gap-2 text-sm font-semibold text-accent-700" aria-label="Nouveaux messages">
          <span className="h-px flex-1 bg-accent-400" />
          <span>Nouveaux messages</span>
          <span className="h-px flex-1 bg-accent-400" />
        </li>
      ) : null}
      <Bubble message={message} timeZone={timeZone} />
    </>
  );
}

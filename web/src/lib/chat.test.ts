import { describe, expect, it, vi } from 'vitest';
import { Api } from './api';
import {
  delayLabel,
  firstNewId,
  loadMessages,
  loadSettings,
  loadState,
  markRead,
  mergeMessages,
  newestId,
  reminderOption,
  saveSettings,
  sendMessage,
  unreadBadge,
  unreadSpeech,
  type ChatMessage,
} from './chat';

function message(id: number, mine = false): ChatMessage {
  return { id, author: mine ? 'eric' : 'marie', text: `message ${id}`, createdAt: '2026-12-04T09:00:00+00:00', mine };
}

describe('mergeMessages', () => {
  it('adds the new messages after those shown', () => {
    expect(mergeMessages([message(1), message(2)], [message(3)]).map((m) => m.id)).toEqual([1, 2, 3]);
  });

  it('keeps a message that comes twice once, as a poll that crosses a send brings it', () => {
    expect(mergeMessages([message(1), message(2, true)], [message(2, true), message(3)]).map((m) => m.id)).toEqual([
      1, 2, 3,
    ]);
  });

  it('gives back the same list when nothing is new, so the page does not draw again', () => {
    const shown = [message(1)];
    expect(mergeMessages(shown, [message(1)])).toBe(shown);
    expect(mergeMessages(shown, [])).toBe(shown);
  });
});

describe('newestId and firstNewId', () => {
  it('knows the newest message, and 0 for an empty thread', () => {
    expect(newestId([message(4), message(9), message(7)])).toBe(9);
    expect(newestId([])).toBe(0);
  });

  it('shows "new" at the first message of the others after what was read', () => {
    const thread = [message(1), message(2, true), message(3), message(4)];
    expect(firstNewId(thread, 1)).toBe(3);
    expect(firstNewId(thread, 3)).toBe(4);
  });

  it('shows nothing new when everything was read or only my own messages follow', () => {
    expect(firstNewId([message(1), message(2)], 2)).toBeNull();
    expect(firstNewId([message(1), message(2, true)], 1)).toBeNull();
    expect(firstNewId([], 0)).toBeNull();
  });
});

describe('the words', () => {
  it('draws no badge for nothing unread, the count, then 9+', () => {
    expect(unreadBadge(0)).toBeNull();
    expect(unreadBadge(-1)).toBeNull();
    expect(unreadBadge(1)).toBe('1');
    expect(unreadBadge(9)).toBe('9');
    expect(unreadBadge(10)).toBe('9+');
  });

  it('says the unread count to a screen reader', () => {
    expect(unreadSpeech(0)).toBe('Messagerie');
    expect(unreadSpeech(1)).toBe('Messagerie, 1 message non lu');
    expect(unreadSpeech(3)).toBe('Messagerie, 3 messages non lus');
  });

  it('writes the delays of the reminder', () => {
    expect(delayLabel(15)).toBe('15 minutes');
    expect(delayLabel(60)).toBe('1 heure');
    expect(delayLabel(240)).toBe('4 heures');
    expect(reminderOption(null)).toBe('Jamais');
    expect(reminderOption(60)).toBe('Après 1 heure sans lecture');
  });
});

describe('the calls', () => {
  function fakeApi(answer: unknown = undefined) {
    const calls: { method: string; url: string; body: unknown }[] = [];
    const fetcher = vi.fn((url: RequestInfo | URL, init?: RequestInit) => {
      calls.push({
        method: init?.method ?? 'GET',
        url: String(url),
        body: init?.body ? JSON.parse(init.body as string) : undefined,
      });
      return Promise.resolve(
        new Response(answer === undefined ? null : JSON.stringify(answer), {
          status: answer === undefined ? 204 : 200,
        }),
      );
    });
    return { api: new Api('/api/v1', fetcher as typeof fetch), calls };
  }

  it('asks for the whole thread, then only what follows the last message it has', async () => {
    const { api, calls } = fakeApi([]);
    await loadMessages(api, 0);
    await loadMessages(api, 12);
    expect(calls.map((c) => c.url)).toEqual(['/api/v1/chat/messages', '/api/v1/chat/messages?after=12']);
  });

  it('sends a message, marks the thread read, and reads the state and the settings', async () => {
    const sent = fakeApi(message(5, true));
    await sendMessage(sent.api, 'Bonjour');
    expect(sent.calls).toEqual([{ method: 'POST', url: '/api/v1/chat/messages', body: { text: 'Bonjour' } }]);

    const read = fakeApi();
    await markRead(read.api, 5);
    expect(read.calls).toEqual([{ method: 'POST', url: '/api/v1/chat/read', body: { upTo: 5 } }]);

    const state = fakeApi({ unread: 2, lastReadMessageId: 3 });
    expect(await loadState(state.api)).toEqual({ unread: 2, lastReadMessageId: 3 });
    expect(state.calls[0]?.url).toBe('/api/v1/chat/state');

    const settings = fakeApi({
      reminderMinutes: null,
      email: null,
      mailAvailable: true,
      delays: [15, 60, 240],
      reminderError: null,
    });
    expect((await loadSettings(settings.api)).delays).toEqual([15, 60, 240]);
    await saveSettings(settings.api, 60, 'eric@exemple.test');
    expect(settings.calls[1]).toEqual({
      method: 'PUT',
      url: '/api/v1/chat/settings',
      body: { reminderMinutes: 60, email: 'eric@exemple.test' },
    });
  });
});

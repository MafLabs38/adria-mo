/** The messaging between administrators (spec §15): the calls, and the words of the page in French. */
import type { Api } from './api';

/** How often the open page looks for new messages, in milliseconds. A prototype: polling, not a live connection. */
export const MESSAGES_POLL_MS = 5_000;

/** How often the menu looks for unread messages, in milliseconds. */
export const UNREAD_POLL_MS = 30_000;

/** The longest message, as the back end accepts. */
export const MESSAGE_MAX_LENGTH = 2000;

export interface ChatMessage {
  id: number;
  author: string;
  text: string;
  createdAt: string;
  mine: boolean;
}

export interface ChatState {
  unread: number;
  lastReadMessageId: number;
}

export interface ChatSettings {
  reminderMinutes: number | null;
  email: string | null;
  mailAvailable: boolean;
  delays: number[];
  /** Why the last reminder did not leave; `null` when it left or none was tried. */
  reminderError: string | null;
}

export function loadMessages(api: Api, after: number): Promise<ChatMessage[]> {
  return api.get<ChatMessage[]>(after > 0 ? `/chat/messages?after=${after}` : '/chat/messages');
}

export function sendMessage(api: Api, text: string): Promise<ChatMessage> {
  return api.post<ChatMessage>('/chat/messages', { text });
}

export function markRead(api: Api, upTo: number): Promise<undefined> {
  return api.post<undefined>('/chat/read', { upTo });
}

export function loadState(api: Api): Promise<ChatState> {
  return api.get<ChatState>('/chat/state');
}

export function loadSettings(api: Api): Promise<ChatSettings> {
  return api.get<ChatSettings>('/chat/settings');
}

export function saveSettings(api: Api, reminderMinutes: number | null, email: string): Promise<ChatSettings> {
  return api.put<ChatSettings>('/chat/settings', { reminderMinutes, email });
}

/** The messages already shown, then the new ones; one that comes twice (a poll crossing a send) is kept once. */
export function mergeMessages(shown: ChatMessage[], fresh: ChatMessage[]): ChatMessage[] {
  const known = new Set(shown.map((message) => message.id));
  const added = fresh.filter((message) => !known.has(message.id));
  return added.length === 0 ? shown : [...shown, ...added];
}

/** The number of the newest message, or 0 for an empty thread. */
export function newestId(messages: ChatMessage[]): number {
  return messages.reduce((newest, message) => Math.max(newest, message.id), 0);
}

/** The first message of the others written after what was read when the page opened, where "new" is drawn; `null` if none. */
export function firstNewId(messages: ChatMessage[], readUpTo: number): number | null {
  return messages.find((message) => message.id > readUpTo && !message.mine)?.id ?? null;
}

/** The badge of the menu: nothing for none, "9+" past nine. */
export function unreadBadge(count: number): string | null {
  if (count <= 0) {
    return null;
  }
  return count > 9 ? '9+' : String(count);
}

/** The words of the link of the menu for a screen reader: "Messagerie, 3 messages non lus". */
export function unreadSpeech(count: number): string {
  if (count <= 0) {
    return 'Messagerie';
  }
  return count === 1 ? 'Messagerie, 1 message non lu' : `Messagerie, ${count} messages non lus`;
}

/** "15 minutes", "1 heure", "4 heures". */
export function delayLabel(minutes: number): string {
  if (minutes < 60) {
    return `${minutes} minutes`;
  }
  const hours = Math.floor(minutes / 60);
  return hours === 1 ? '1 heure' : `${hours} heures`;
}

/** What each choice of the reminder says, in the select of the page. */
export function reminderOption(minutes: number | null): string {
  return minutes === null ? 'Jamais' : `Après ${delayLabel(minutes)} sans lecture`;
}

/**
 * The video room of the administrators (spec §16). The pictures and the sound go from one browser to the other (WebRTC); the back
 * end only carries the small messages two browsers use to find each other, asked for every second. Each person is linked to each
 * other one, so the room is small (four).
 */
import { ApiError, type Api } from './api';

/** How often the room is asked for news, in milliseconds. */
export const VISIO_POLL_MS = 1_000;

export interface IceServer {
  urls: string[];
  userName: string | null;
  credential: string | null;
}

export interface VisioConfig {
  iceServers: IceServer[];
  maxParticipants: number;
  occupants: string[];
  /** The relay is set up but its secret cannot be read: the room works without it. */
  relayUnavailable: boolean;
}

export interface VisioPeer {
  peerId: string;
  userName: string;
}

export type SignalType = 'offer' | 'answer' | 'candidate';

export interface VisioSignal {
  id: number;
  from: string;
  type: SignalType;
  data: string;
}

export interface VisioJoined {
  peerId: string;
  peers: VisioPeer[];
}

export interface VisioNews {
  peers: VisioPeer[];
  signals: VisioSignal[];
}

export function loadVisioConfig(api: Api): Promise<VisioConfig> {
  return api.get<VisioConfig>('/visio/config');
}

export function joinRoom(api: Api): Promise<VisioJoined> {
  return api.post<VisioJoined>('/visio/peers');
}

export function askForNews(api: Api, peerId: string, after: number): Promise<VisioNews> {
  return api.get<VisioNews>(`/visio/peers/${encodeURIComponent(peerId)}?after=${after}`);
}

export function sendSignal(api: Api, peerId: string, to: string, type: SignalType, data: string): Promise<undefined> {
  return api.post<undefined>(`/visio/peers/${encodeURIComponent(peerId)}/signals`, { to, type, data });
}

export function leaveRoom(api: Api, peerId: string): Promise<undefined> {
  return api.delete<undefined>(`/visio/peers/${encodeURIComponent(peerId)}`);
}

/** The settings of a browser's connection, from the servers the back end names. */
export function rtcConfiguration(config: VisioConfig): RTCConfiguration {
  return {
    iceServers: config.iceServers.map((server) => ({
      urls: server.urls,
      ...(server.userName === null ? {} : { username: server.userName }),
      ...(server.credential === null ? {} : { credential: server.credential }),
    })),
  };
}

/** What a link needs from a browser connection: the part of `RTCPeerConnection` it uses, so a test can stand in for it. */
export interface Connection {
  readonly remoteDescription: RTCSessionDescriptionInit | null;
  readonly localDescription: RTCSessionDescriptionInit | null;
  connectionState: RTCPeerConnectionState;
  onicecandidate: ((event: { candidate: RTCIceCandidateInit | null }) => void) | null;
  ontrack: ((event: { track: MediaStreamTrack }) => void) | null;
  onconnectionstatechange: (() => void) | null;
  addTransceiver(kind: 'audio' | 'video', init: { direction: 'sendrecv' }): Transceiver;
  getTransceivers(): Transceiver[];
  createOffer(): Promise<RTCSessionDescriptionInit>;
  createAnswer(): Promise<RTCSessionDescriptionInit>;
  setLocalDescription(description: RTCSessionDescriptionInit): Promise<void>;
  setRemoteDescription(description: RTCSessionDescriptionInit): Promise<void>;
  addIceCandidate(candidate: RTCIceCandidateInit): Promise<void>;
  close(): void;
}

export interface Transceiver {
  direction: string;
  readonly receiver: { track: { kind: string } };
  readonly sender: { replaceTrack(track: MediaStreamTrack | null): Promise<void> };
}

/** What we send to the others: the microphone, and the camera or the screen. */
export interface LocalTracks {
  audio: MediaStreamTrack | null;
  video: MediaStreamTrack | null;
}

/** One link to one other person: the offer and answer, the network addresses, and what arrives. */
export class PeerLink {
  private readonly waiting: RTCIceCandidateInit[] = [];
  private readonly transceivers: Record<'audio' | 'video', Transceiver | null> = { audio: null, video: null };
  private local: LocalTracks = { audio: null, video: null };

  constructor(
    private readonly connection: Connection,
    private readonly send: (type: SignalType, data: string) => void,
    private readonly onTrack: (track: MediaStreamTrack) => void,
    private readonly onState: (state: RTCPeerConnectionState) => void,
  ) {
    connection.onicecandidate = (event) => {
      if (event.candidate) {
        this.send('candidate', JSON.stringify(event.candidate));
      }
    };
    connection.ontrack = (event) => this.onTrack(event.track);
    connection.onconnectionstatechange = () => this.onState(connection.connectionState);
  }

  /** Calls the other person: the one who arrives calls each one already there. */
  async call(local: LocalTracks): Promise<void> {
    this.local = local;
    this.transceivers.audio = this.connection.addTransceiver('audio', { direction: 'sendrecv' });
    this.transceivers.video = this.connection.addTransceiver('video', { direction: 'sendrecv' });
    await this.attach();
    const offer = await this.connection.createOffer();
    await this.connection.setLocalDescription(offer);
    this.send('offer', JSON.stringify(this.connection.localDescription ?? offer));
  }

  /** Takes a message of the other person. */
  async receive(type: SignalType, data: string, local: LocalTracks): Promise<void> {
    if (type === 'candidate') {
      const candidate = JSON.parse(data) as RTCIceCandidateInit;
      if (this.connection.remoteDescription) {
        await this.connection.addIceCandidate(candidate);
      } else {
        this.waiting.push(candidate);
      }
      return;
    }
    await this.connection.setRemoteDescription(JSON.parse(data) as RTCSessionDescriptionInit);
    for (const candidate of this.waiting.splice(0)) {
      await this.connection.addIceCandidate(candidate);
    }
    if (type === 'offer') {
      this.local = local;
      for (const transceiver of this.connection.getTransceivers()) {
        transceiver.direction = 'sendrecv';
        this.transceivers[transceiver.receiver.track.kind === 'audio' ? 'audio' : 'video'] = transceiver;
      }
      await this.attach();
      const answer = await this.connection.createAnswer();
      await this.connection.setLocalDescription(answer);
      this.send('answer', JSON.stringify(this.connection.localDescription ?? answer));
    }
  }

  /** Changes what is sent (the camera, then the screen) without calling again. */
  async setTracks(local: LocalTracks): Promise<void> {
    this.local = local;
    await this.attach();
  }

  close(): void {
    this.connection.onicecandidate = null;
    this.connection.ontrack = null;
    this.connection.onconnectionstatechange = null;
    this.connection.close();
  }

  private async attach(): Promise<void> {
    await this.transceivers.audio?.sender.replaceTrack(this.local.audio);
    await this.transceivers.video?.sender.replaceTrack(this.local.video);
  }
}

/** Someone of the room as the page shows them. */
export interface Participant {
  peerId: string;
  userName: string;
  stream: MediaStream | null;
  state: RTCPeerConnectionState | 'new';
}

export interface SessionDeps {
  createConnection: (configuration: RTCConfiguration) => Connection;
  createStream: () => MediaStream;
  /** Called with the people of the room each time it changes. */
  onChange: (participants: Participant[]) => void;
  /** Called when the back end no longer knows this browser in the room (silent too long): the page goes back to the start. */
  onExpired: () => void;
}

/** Whether an error says the room no longer knows this browser. */
export function isExpired(error: unknown): boolean {
  return error instanceof ApiError && error.status === 404;
}

/** The room as one browser lives it: it joins, calls the people already there, answers those who arrive, and follows who leaves. */
export class VisioSession {
  private peerId = '';
  private after = 0;
  private local: LocalTracks = { audio: null, video: null };
  private readonly links = new Map<string, PeerLink>();
  private readonly people = new Map<string, Participant>();
  private sending: Promise<unknown> = Promise.resolve();
  private left = false;

  constructor(
    private readonly api: Api,
    private readonly config: VisioConfig,
    private readonly deps: SessionDeps,
  ) {}

  /** Enters the room and calls whoever is there. */
  async join(local: LocalTracks): Promise<void> {
    this.local = local;
    const joined = await joinRoom(this.api);
    this.peerId = joined.peerId;
    if (this.left) {
      // Left while the room was answering: the room has the browser now, so it is taken out again.
      await leaveRoom(this.api, joined.peerId).catch(() => undefined);
      return;
    }
    for (const peer of joined.peers) {
      if (this.left) {
        // Left while the calls were being placed: nobody else is called.
        return;
      }
      this.person(peer);
      await this.link(peer.peerId).call(local);
    }
    this.publish();
  }

  /** Asks for news once: who came, who left, and the messages for this browser. */
  async tick(): Promise<void> {
    if (this.left) {
      return;
    }
    let news: VisioNews;
    try {
      news = await askForNews(this.api, this.peerId, this.after);
    } catch (error) {
      if (isExpired(error)) {
        this.close();
        this.deps.onExpired();
        return;
      }
      throw error;
    }
    const present = new Set(news.peers.map((peer) => peer.peerId));
    for (const peer of news.peers) {
      this.person(peer);
    }
    for (const id of this.people.keys()) {
      if (!present.has(id)) {
        this.drop(id);
      }
    }
    for (const signal of news.signals) {
      this.after = Math.max(this.after, signal.id);
      try {
        await this.handle(signal);
      } catch {
        // A message this browser cannot use must not hide the ones after it.
      }
    }
    this.publish();
  }

  /** Changes what is sent to everybody. */
  async setTracks(local: LocalTracks): Promise<void> {
    this.local = local;
    await Promise.all([...this.links.values()].map((link) => link.setTracks(local)));
  }

  /** Leaves the room. */
  async leave(): Promise<void> {
    if (this.left) {
      return;
    }
    this.close();
    if (this.peerId) {
      await leaveRoom(this.api, this.peerId).catch(() => undefined);
    }
  }

  private close(): void {
    this.left = true;
    for (const link of this.links.values()) {
      link.close();
    }
    this.links.clear();
    this.people.clear();
    this.publish();
  }

  private async handle(signal: VisioSignal): Promise<void> {
    // Only people known to be in the room; the link keeps the addresses that come before their offer.
    const link = this.links.get(signal.from) ?? (this.people.has(signal.from) ? this.link(signal.from) : null);
    await link?.receive(signal.type, signal.data, this.local);
  }

  private person(peer: VisioPeer): Participant {
    let person = this.people.get(peer.peerId);
    if (!person) {
      person = { peerId: peer.peerId, userName: peer.userName, stream: null, state: 'new' };
      this.people.set(peer.peerId, person);
    }
    return person;
  }

  private link(peerId: string): PeerLink {
    const person = this.people.get(peerId) ?? this.person({ peerId, userName: '' });
    const link = new PeerLink(
      this.deps.createConnection(rtcConfiguration(this.config)),
      (type, data) => {
        // One at a time and in order: an offer must reach the other browser before the addresses that follow it.
        this.sending = this.sending
          .then(() => sendSignal(this.api, this.peerId, peerId, type, data))
          .catch(() => undefined);
      },
      (track) => {
        person.stream ??= this.deps.createStream();
        person.stream.addTrack(track);
        this.publish();
      },
      (state) => {
        person.state = state;
        this.publish();
      },
    );
    this.links.set(peerId, link);
    return link;
  }

  private drop(peerId: string): void {
    this.links.get(peerId)?.close();
    this.links.delete(peerId);
    this.people.delete(peerId);
  }

  private publish(): void {
    this.deps.onChange([...this.people.values()].map((person) => ({ ...person })));
  }
}

/** The part of `navigator.mediaDevices` the room uses, so a test can stand in for it. */
export interface MediaDevicesLike {
  getUserMedia(constraints: { audio?: boolean; video?: boolean }): Promise<MediaStream>;
}

/** What the browser gave: the microphone and the camera, or less, and what to tell the person about it. */
export interface Devices {
  stream: MediaStream | null;
  notice: string | null;
}

/**
 * Asks for the microphone and the camera, and falls back on the microphone alone, then on nothing: the room is still useful to
 * see and hear the others.
 */
export async function openDevices(devices: MediaDevicesLike | undefined): Promise<Devices> {
  if (!devices?.getUserMedia) {
    return {
      stream: null,
      notice:
        'Ce navigateur ne donne pas accès au micro ni à la caméra (il faut une connexion sécurisée). Vous verrez les autres sans qu’ils vous voient.',
    };
  }
  try {
    return { stream: await devices.getUserMedia({ audio: true, video: true }), notice: null };
  } catch {
    // Refused, or no camera: try the microphone alone.
  }
  try {
    return {
      stream: await devices.getUserMedia({ audio: true }),
      notice: 'Pas de caméra : seul le micro est partagé.',
    };
  } catch {
    return {
      stream: null,
      notice:
        'Ni micro ni caméra : vous voyez et entendez les autres, mais ils ne vous voient pas ni ne vous entendent.',
    };
  }
}

/** The text of the state of a link, for the label of a person. */
export function stateLabel(state: Participant['state']): string {
  switch (state) {
    case 'connected': {
      return 'connecté';
    }
    case 'failed':
    case 'disconnected':
    case 'closed': {
      return 'connexion perdue';
    }
    default: {
      return 'connexion…';
    }
  }
}

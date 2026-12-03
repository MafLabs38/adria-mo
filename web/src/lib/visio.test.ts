import { describe, expect, it, vi } from 'vitest';
import { Api, ApiError } from './api';
import {
  askForNews,
  isExpired,
  joinRoom,
  leaveRoom,
  loadVisioConfig,
  PeerLink,
  openDevices,
  rtcConfiguration,
  sendSignal,
  stateLabel,
  VisioSession,
  type Connection,
  type LocalTracks,
  type Participant,
  type Transceiver,
  type VisioConfig,
  type VisioNews,
  type VisioSignal,
} from './visio';

const track = (kind: string) => ({ kind }) as unknown as MediaStreamTrack;
const LOCAL: LocalTracks = { audio: track('audio'), video: track('video') };

class FakeTransceiver implements Transceiver {
  direction = 'recvonly';
  sent: (MediaStreamTrack | null)[] = [];
  readonly sender = {
    replaceTrack: (next: MediaStreamTrack | null) => {
      this.sent.push(next);
      return Promise.resolve();
    },
  };
  readonly receiver: { track: { kind: string } };
  constructor(kind: string) {
    this.receiver = { track: { kind } };
  }
}

class FakeConnection implements Connection {
  remoteDescription: RTCSessionDescriptionInit | null = null;
  localDescription: RTCSessionDescriptionInit | null = null;
  connectionState: RTCPeerConnectionState = 'new';
  onicecandidate: Connection['onicecandidate'] = null;
  ontrack: Connection['ontrack'] = null;
  onconnectionstatechange: (() => void) | null = null;
  transceivers: FakeTransceiver[] = [];
  candidates: RTCIceCandidateInit[] = [];
  closed = false;
  readonly calls: string[] = [];

  addTransceiver(kind: 'audio' | 'video'): Transceiver {
    const transceiver = new FakeTransceiver(kind);
    transceiver.direction = 'sendrecv';
    this.transceivers.push(transceiver);
    return transceiver;
  }
  getTransceivers(): Transceiver[] {
    return this.transceivers;
  }
  createOffer() {
    this.calls.push('createOffer');
    return Promise.resolve({ type: 'offer', sdp: 'offer-sdp' } as RTCSessionDescriptionInit);
  }
  createAnswer() {
    this.calls.push('createAnswer');
    return Promise.resolve({ type: 'answer', sdp: 'answer-sdp' } as RTCSessionDescriptionInit);
  }
  setLocalDescription(description: RTCSessionDescriptionInit) {
    this.calls.push(`local:${description.type}`);
    this.localDescription = description;
    return Promise.resolve();
  }
  setRemoteDescription(description: RTCSessionDescriptionInit) {
    this.calls.push(`remote:${description.type}`);
    this.remoteDescription = description;
    // As the browser does for an offer: one transceiver per kind, receive only.
    if (description.type === 'offer') {
      this.transceivers = [new FakeTransceiver('audio'), new FakeTransceiver('video')];
    }
    return Promise.resolve();
  }
  addIceCandidate(candidate: RTCIceCandidateInit) {
    this.calls.push('candidate');
    this.candidates.push(candidate);
    return Promise.resolve();
  }
  close() {
    this.closed = true;
  }
}

describe('rtcConfiguration', () => {
  it('gives the browser the servers of the back end, with the login of a relay only', () => {
    const config: VisioConfig = {
      iceServers: [
        { urls: ['stun:a:3478'], userName: null, credential: null },
        { urls: ['turn:b:3478'], userName: 'adria', credential: 'secret' },
      ],
      maxParticipants: 4,
      occupants: [],
      relayUnavailable: false,
    };

    expect(rtcConfiguration(config).iceServers).toEqual([
      { urls: ['stun:a:3478'] },
      { urls: ['turn:b:3478'], username: 'adria', credential: 'secret' },
    ]);
    expect(rtcConfiguration({ ...config, iceServers: [] }).iceServers).toEqual([]);
  });
});

describe('the calls to the room', () => {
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

  it('asks for the configuration, joins, asks for news after the last message, sends and leaves', async () => {
    const { api, calls } = fakeApi({});
    await loadVisioConfig(api);
    await joinRoom(api);
    await askForNews(api, 'a/b', 7);
    await sendSignal(api, 'a/b', 'c', 'offer', '{}');
    await leaveRoom(api, 'a/b');

    expect(calls).toEqual([
      { method: 'GET', url: '/api/v1/visio/config', body: undefined },
      { method: 'POST', url: '/api/v1/visio/peers', body: undefined },
      { method: 'GET', url: '/api/v1/visio/peers/a%2Fb?after=7', body: undefined },
      { method: 'POST', url: '/api/v1/visio/peers/a%2Fb/signals', body: { to: 'c', type: 'offer', data: '{}' } },
      { method: 'DELETE', url: '/api/v1/visio/peers/a%2Fb', body: undefined },
    ]);
  });

  it('knows that a 404 means the room no longer knows the browser', () => {
    expect(isExpired(new ApiError(404, {}, 'x'))).toBe(true);
    expect(isExpired(new ApiError(500, {}, 'x'))).toBe(false);
    expect(isExpired(new Error('network'))).toBe(false);
  });
});

describe('PeerLink', () => {
  function link() {
    const connection = new FakeConnection();
    const sent: [string, string][] = [];
    const tracks: MediaStreamTrack[] = [];
    const states: string[] = [];
    const peer = new PeerLink(
      connection,
      (type, data) => sent.push([type, data]),
      (t) => tracks.push(t),
      (s) => states.push(s),
    );
    return { connection, sent, tracks, states, peer };
  }

  it('calls: two transceivers carrying what we send, then an offer', async () => {
    const { connection, sent, peer } = link();

    await peer.call(LOCAL);

    expect(connection.transceivers.map((t) => t.sent)).toEqual([[LOCAL.audio], [LOCAL.video]]);
    expect(connection.calls).toEqual(['createOffer', 'local:offer']);
    expect(sent).toEqual([['offer', JSON.stringify({ type: 'offer', sdp: 'offer-sdp' })]]);
  });

  it('answers an offer: it sends in return, and gives the addresses that came first to the browser', async () => {
    const { connection, sent, peer } = link();
    await peer.receive('candidate', JSON.stringify({ candidate: 'c1' }), LOCAL);
    expect(connection.candidates).toEqual([]);

    await peer.receive('offer', JSON.stringify({ type: 'offer', sdp: 'x' }), LOCAL);

    expect(connection.candidates).toEqual([{ candidate: 'c1' }]);
    expect(connection.transceivers.map((t) => t.direction)).toEqual(['sendrecv', 'sendrecv']);
    expect(connection.transceivers.map((t) => t.sent)).toEqual([[LOCAL.audio], [LOCAL.video]]);
    expect(sent).toEqual([['answer', JSON.stringify({ type: 'answer', sdp: 'answer-sdp' })]]);
    expect(connection.calls).toEqual(['remote:offer', 'candidate', 'createAnswer', 'local:answer']);
  });

  it('takes an address at once once it knows the other side, and an answer without answering it', async () => {
    const { connection, sent, peer } = link();
    await peer.call(LOCAL);
    sent.length = 0;

    await peer.receive('answer', JSON.stringify({ type: 'answer', sdp: 'y' }), LOCAL);
    await peer.receive('candidate', JSON.stringify({ candidate: 'c2' }), LOCAL);

    expect(connection.candidates).toEqual([{ candidate: 'c2' }]);
    expect(sent).toEqual([]);
  });

  it('sends the addresses it finds, and nothing at the end of the search', () => {
    const { connection, sent } = link();

    connection.onicecandidate?.({ candidate: { candidate: 'mine' } });
    connection.onicecandidate?.({ candidate: null });

    expect(sent).toEqual([['candidate', JSON.stringify({ candidate: 'mine' })]]);
  });

  it('tells what arrives and how the link goes', () => {
    const { connection, tracks, states } = link();
    const incoming = track('video');

    connection.ontrack?.({ track: incoming });
    connection.connectionState = 'connected';
    connection.onconnectionstatechange?.();

    expect(tracks).toEqual([incoming]);
    expect(states).toEqual(['connected']);
  });

  it('changes what it sends without calling again, and stops listening when closed', async () => {
    const { connection, sent, peer } = link();
    await peer.call(LOCAL);
    const screen = track('video');

    await peer.setTracks({ audio: LOCAL.audio, video: screen });
    peer.close();

    expect(connection.transceivers[1]?.sent).toEqual([LOCAL.video, screen]);
    expect(sent).toHaveLength(1);
    expect(connection.closed).toBe(true);
    expect(connection.onicecandidate).toBeNull();
    expect(connection.ontrack).toBeNull();
    expect(connection.onconnectionstatechange).toBeNull();
  });

  it('can send nothing: a browser without microphone or camera still sees the others', async () => {
    const { connection, peer } = link();

    await peer.call({ audio: null, video: null });

    expect(connection.transceivers.map((t) => t.sent)).toEqual([[null], [null]]);
  });
});

describe('VisioSession', () => {
  interface Harness {
    session: VisioSession;
    connections: FakeConnection[];
    posted: { to: string; type: string }[];
    deleted: string[];
    shown: Participant[][];
    expired: () => number;
    news: (value: VisioNews | ApiError) => void;
    joinWith: (peers: { peerId: string; userName: string }[]) => void;
  }

  function harness(): Harness {
    const connections: FakeConnection[] = [];
    const posted: { to: string; type: string }[] = [];
    const deleted: string[] = [];
    const shown: Participant[][] = [];
    let nextNews: VisioNews | ApiError = { peers: [], signals: [] };
    let joined = { peerId: 'me', peers: [] as { peerId: string; userName: string }[] };
    let expiredCount = 0;
    const fetcher = vi.fn((url: RequestInfo | URL, init?: RequestInit) => {
      const path = String(url);
      const method = init?.method ?? 'GET';
      if (method === 'POST' && path.endsWith('/visio/peers')) {
        return Promise.resolve(Response.json(joined));
      }
      if (method === 'POST') {
        const body = JSON.parse(init?.body as string) as { to: string; type: string };
        posted.push({ to: body.to, type: body.type });
        return Promise.resolve(new Response(null, { status: 204 }));
      }
      if (method === 'DELETE') {
        deleted.push(path);
        return Promise.resolve(new Response(null, { status: 204 }));
      }
      if (nextNews instanceof ApiError) {
        return Promise.resolve(Response.json({}, { status: nextNews.status }));
      }
      return Promise.resolve(Response.json(nextNews));
    });
    const session = new VisioSession(
      new Api('/api/v1', fetcher as typeof fetch),
      { iceServers: [], maxParticipants: 4, occupants: [], relayUnavailable: false },
      {
        createConnection: () => {
          const connection = new FakeConnection();
          connections.push(connection);
          return connection;
        },
        createStream: () => {
          const added: MediaStreamTrack[] = [];
          return { addTrack: (t: MediaStreamTrack) => added.push(t), added } as unknown as MediaStream;
        },
        onChange: (people) => shown.push(people),
        onExpired: () => {
          expiredCount += 1;
        },
      },
    );
    return {
      session,
      connections,
      posted,
      deleted,
      shown,
      expired: () => expiredCount,
      news: (value) => {
        nextNews = value;
      },
      joinWith: (peers) => {
        joined = { peerId: 'me', peers };
      },
    };
  }

  const signal = (id: number, from: string, type: VisioSignal['type'], data: object): VisioSignal => ({
    id,
    from,
    type,
    data: JSON.stringify(data),
  });
  const settle = () => new Promise((resolve) => setTimeout(resolve, 0));

  it('joins and calls each person already there, one offer each, in order', async () => {
    const h = harness();
    h.joinWith([
      { peerId: 'a', userName: 'eric' },
      { peerId: 'b', userName: 'marie' },
    ]);

    await h.session.join(LOCAL);
    await settle();

    expect(h.connections).toHaveLength(2);
    expect(h.posted).toEqual([
      { to: 'a', type: 'offer' },
      { to: 'b', type: 'offer' },
    ]);
    expect(h.shown.at(-1)?.map((p) => [p.peerId, p.userName, p.state])).toEqual([
      ['a', 'eric', 'new'],
      ['b', 'marie', 'new'],
    ]);
  });

  it('answers a person who arrives and calls, and shows what they send', async () => {
    const h = harness();
    await h.session.join(LOCAL);
    h.news({
      peers: [{ peerId: 'c', userName: 'paul' }],
      signals: [signal(3, 'c', 'offer', { type: 'offer', sdp: 'x' })],
    });

    await h.session.tick();
    await settle();

    expect(h.connections).toHaveLength(1);
    expect(h.posted).toEqual([{ to: 'c', type: 'answer' }]);
    h.connections[0]?.ontrack?.({ track: track('video') });
    h.connections[0]?.onconnectionstatechange?.();
    const paul = h.shown.at(-1)?.find((p) => p.peerId === 'c');
    expect(paul?.userName).toBe('paul');
    expect((paul?.stream as unknown as { added: unknown[] }).added).toHaveLength(1);
  });

  it('keeps the addresses that arrive before their offer and gives them once the offer is there', async () => {
    const h = harness();
    await h.session.join(LOCAL);
    h.news({
      peers: [{ peerId: 'c', userName: 'paul' }],
      signals: [signal(1, 'c', 'candidate', { candidate: 'early' })],
    });
    await h.session.tick();
    expect(h.connections[0]?.candidates).toEqual([]);

    h.news({
      peers: [{ peerId: 'c', userName: 'paul' }],
      signals: [signal(2, 'c', 'offer', { type: 'offer', sdp: 'x' })],
    });
    await h.session.tick();

    expect(h.connections[0]?.candidates).toEqual([{ candidate: 'early' }]);
  });

  it('takes the browser out of the room again when it was left while the room was answering', async () => {
    const h = harness();
    h.joinWith([{ peerId: 'a', userName: 'eric' }]);

    const joining = h.session.join(LOCAL);
    await h.session.leave();
    await joining;

    expect(h.connections).toHaveLength(0);
    expect(h.deleted.some((path) => path.endsWith('/visio/peers/me'))).toBe(true);
  });

  it('calls nobody else once it was left while the calls were being placed', async () => {
    const h = harness();
    h.joinWith([
      { peerId: 'a', userName: 'eric' },
      { peerId: 'b', userName: 'marie' },
    ]);

    // The person leaves while the first call is being placed.
    const spy = vi.spyOn(FakeConnection.prototype, 'createOffer').mockImplementationOnce(async () => {
      await h.session.leave();
      return { type: 'offer', sdp: 'x' } as RTCSessionDescriptionInit;
    });

    await h.session.join(LOCAL);
    spy.mockRestore();

    expect(h.connections).toHaveLength(1);
    expect(h.connections[0]?.closed).toBe(true);
  });

  it('asks only for what is new, and closes the link of someone who has left', async () => {
    const h = harness();
    h.joinWith([{ peerId: 'a', userName: 'eric' }]);
    await h.session.join(LOCAL);
    h.news({
      peers: [{ peerId: 'a', userName: 'eric' }],
      signals: [signal(5, 'a', 'answer', { type: 'answer', sdp: 'y' })],
    });
    await h.session.tick();
    expect(h.connections[0]?.remoteDescription?.type).toBe('answer');

    h.news({ peers: [], signals: [] });
    await h.session.tick();

    expect(h.connections[0]?.closed).toBe(true);
    expect(h.shown.at(-1)).toEqual([]);
  });

  it('does not let a message it cannot use hide the ones after it', async () => {
    const h = harness();
    h.joinWith([
      { peerId: 'a', userName: 'eric' },
      { peerId: 'b', userName: 'marie' },
    ]);
    await h.session.join(LOCAL);
    const unreadable = h.connections[0];
    if (unreadable) {
      unreadable.setRemoteDescription = () => Promise.reject(new Error('unreadable'));
    }
    h.news({
      peers: [
        { peerId: 'a', userName: 'eric' },
        { peerId: 'b', userName: 'marie' },
      ],
      signals: [
        signal(1, 'a', 'answer', { type: 'answer', sdp: 'x' }),
        signal(2, 'b', 'answer', { type: 'answer', sdp: 'y' }),
      ],
    });

    await h.session.tick();

    expect(h.connections[1]?.remoteDescription?.type).toBe('answer');
  });

  it('ignores a message of someone who is not in the room', async () => {
    const h = harness();
    await h.session.join(LOCAL);
    h.news({ peers: [], signals: [signal(1, 'ghost', 'answer', { type: 'answer', sdp: 'z' })] });

    await h.session.tick();

    expect(h.connections).toHaveLength(0);
  });

  it('closes everything and says so when the room no longer knows the browser', async () => {
    const h = harness();
    h.joinWith([{ peerId: 'a', userName: 'eric' }]);
    await h.session.join(LOCAL);
    h.news(new ApiError(404, {}, 'gone'));

    await h.session.tick();
    await h.session.tick();

    expect(h.expired()).toBe(1);
    expect(h.connections[0]?.closed).toBe(true);
    expect(h.shown.at(-1)).toEqual([]);
  });

  it('lets another failure of the news come out, for the page to try again', async () => {
    const h = harness();
    await h.session.join(LOCAL);
    h.news(new ApiError(500, {}, 'down'));

    await expect(h.session.tick()).rejects.toBeInstanceOf(ApiError);
    expect(h.expired()).toBe(0);
  });

  it('changes what is sent to everybody, and leaves once', async () => {
    const h = harness();
    h.joinWith([{ peerId: 'a', userName: 'eric' }]);
    await h.session.join(LOCAL);
    const screen = track('video');

    await h.session.setTracks({ audio: LOCAL.audio, video: screen });
    await h.session.leave();
    await h.session.leave();

    expect(h.connections[0]?.transceivers[1]?.sent).toEqual([LOCAL.video, screen]);
    expect(h.connections[0]?.closed).toBe(true);
    expect(h.deleted).toEqual(['/api/v1/visio/peers/me']);
  });

  it('does nothing more after leaving', async () => {
    const h = harness();
    await h.session.join(LOCAL);
    await h.session.leave();
    h.news({ peers: [{ peerId: 'z', userName: 'x' }], signals: [] });

    await h.session.tick();

    expect(h.shown.at(-1)).toEqual([]);
  });
});

describe('openDevices', () => {
  const stream = { id: 'stream' } as unknown as MediaStream;

  it('gives the microphone and the camera when the browser does', async () => {
    const getUserMedia = vi.fn(() => Promise.resolve(stream));

    expect(await openDevices({ getUserMedia })).toEqual({ stream, notice: null });
    expect(getUserMedia).toHaveBeenCalledWith({ audio: true, video: true });
  });

  it('falls back on the microphone alone when there is no camera or it is refused', async () => {
    const getUserMedia = vi.fn((constraints: { video?: boolean }) =>
      constraints.video ? Promise.reject(new Error('no camera')) : Promise.resolve(stream),
    );

    const devices = await openDevices({ getUserMedia });

    expect(devices.stream).toBe(stream);
    expect(devices.notice).toContain('Pas de caméra');
  });

  it('goes on with nothing when both are refused, or when the browser has no access to them', async () => {
    const refused = await openDevices({ getUserMedia: () => Promise.reject(new Error('refused')) });
    expect(refused.stream).toBeNull();
    expect(refused.notice).toContain('Ni micro ni caméra');

    const none = await openDevices(undefined);
    expect(none.stream).toBeNull();
    expect(none.notice).toContain('connexion sécurisée');
  });
});

describe('stateLabel', () => {
  it.each([
    ['connected', 'connecté'],
    ['failed', 'connexion perdue'],
    ['disconnected', 'connexion perdue'],
    ['closed', 'connexion perdue'],
    ['connecting', 'connexion…'],
    ['new', 'connexion…'],
  ] as const)('says %s as "%s"', (state, text) => {
    expect(stateLabel(state)).toBe(text);
  });
});

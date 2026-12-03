import { useCallback, useEffect, useRef, useState } from 'react';
import type { Api } from '../../lib/api';
import {
  loadVisioConfig,
  openDevices,
  VISIO_POLL_MS,
  VisioSession,
  type Connection,
  type LocalTracks,
  type Participant,
  type VisioConfig,
} from '../../lib/visio';

/** What the browser holds of oneself: the microphone and the camera, and the screen when it is shared. */
interface Media {
  stream: MediaStream | null;
  audio: MediaStreamTrack | null;
  camera: MediaStreamTrack | null;
  screen: MediaStreamTrack | null;
}

const newMedia = (): Media => ({ stream: null, audio: null, camera: null, screen: null });

function tracksOf(media: Media): LocalTracks {
  return { audio: media.audio, video: media.screen ?? media.camera };
}

function stopAll(media: Media) {
  for (const track of [media.audio, media.camera, media.screen]) {
    track?.stop();
  }
}

/** Switches a track on or off (a muted microphone, a hidden camera) and says whether it is on now. */
function toggle(track: MediaStreamTrack | null): boolean | null {
  if (!track) {
    return null;
  }
  track.enabled = !track.enabled;
  return track.enabled;
}

/** Who is in the room while we are not: looked at again every few seconds. */
function useOccupants(api: Api, active: boolean, onError: (error: unknown) => void) {
  const [config, setConfig] = useState<VisioConfig | null>(null);
  useEffect(() => {
    if (!active) {
      return undefined;
    }
    const look = () => loadVisioConfig(api).then(setConfig, onError);
    look();
    const again = globalThis.setInterval(look, 5000);
    return () => globalThis.clearInterval(again);
  }, [api, active, onError]);
  return config;
}

export type Phase = 'idle' | 'joining' | 'in';

/** Everything the page of the video room does: joining, the camera and microphone, the screen, leaving. */
export function useVisioRoom(api: Api) {
  const [phase, setPhase] = useState<Phase>('idle');
  const [error, setError] = useState<unknown>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [people, setPeople] = useState<Participant[]>([]);
  const [preview, setPreview] = useState<MediaStream | null>(null);
  const [micOn, setMicOn] = useState(true);
  const [cameraOn, setCameraOn] = useState(true);
  const [sharing, setSharing] = useState(false);
  const [has, setHas] = useState({ microphone: false, camera: false });
  const session = useRef<VisioSession | null>(null);
  const media = useRef<Media>(newMedia());
  /** Counts the entries and the leaves: an entry that ends after a leave must undo itself. */
  const attempt = useRef(0);
  const timer = useRef<ReturnType<typeof setInterval> | null>(null);
  const config = useOccupants(api, phase === 'idle', setError);

  /** Stops everything: the polling, the room, the camera and the microphone. No state is set (also used when the page closes). */
  const teardown = useCallback(() => {
    if (timer.current) {
      globalThis.clearInterval(timer.current);
      timer.current = null;
    }
    session.current?.leave().catch(() => undefined);
    session.current = null;
    stopAll(media.current);
    media.current = newMedia();
    attempt.current += 1;
  }, []);
  useEffect(() => teardown, [teardown]);

  const backToStart = useCallback(
    (message: string | null = null) => {
      teardown();
      setPeople([]);
      setPreview(null);
      setSharing(false);
      setMicOn(true);
      setCameraOn(true);
      setNotice(message);
      setPhase('idle');
    },
    [teardown],
  );

  const join = async () => {
    const mine = attempt.current;
    setPhase('joining');
    setError(null);
    setNotice(null);
    try {
      const current = config ?? (await loadVisioConfig(api));
      const devices = await openDevices(navigator.mediaDevices);
      const stream = devices.stream;
      if (mine !== attempt.current) {
        // Left (or the page closed) while the browser was asking for the camera.
        stream?.getTracks().forEach((track) => track.stop());
        return;
      }
      media.current = {
        stream,
        audio: stream?.getAudioTracks()[0] ?? null,
        camera: stream?.getVideoTracks()[0] ?? null,
        screen: null,
      };
      setNotice(devices.notice);
      setHas({ microphone: media.current.audio !== null, camera: media.current.camera !== null });
      setPreview(stream);
      const room = new VisioSession(api, current, {
        createConnection: (configuration) => new RTCPeerConnection(configuration) as unknown as Connection,
        createStream: () => new MediaStream(),
        onChange: setPeople,
        onExpired: () =>
          backToStart(
            'Vous avez été retiré de la salle (connexion interrompue trop longtemps). Rejoignez-la de nouveau.',
          ),
      });
      session.current = room;
      await room.join(tracksOf(media.current));
      if (mine !== attempt.current) {
        return;
      }
      // A failed look is tried again at the next one.
      timer.current = globalThis.setInterval(() => room.tick().catch(() => undefined), VISIO_POLL_MS);
      setPhase('in');
    } catch (error_) {
      if (mine === attempt.current) {
        backToStart();
        setError(error_);
      }
    }
  };

  const toggleMicrophone = () => {
    const on = toggle(media.current.audio);
    if (on !== null) {
      setMicOn(on);
    }
  };
  const toggleCamera = () => {
    const on = toggle(media.current.camera);
    if (on !== null) {
      setCameraOn(on);
    }
  };

  const stopSharing = useCallback(() => {
    const current = media.current;
    current.screen?.stop();
    current.screen = null;
    setSharing(false);
    setPreview(current.stream);
    session.current?.setTracks(tracksOf(current)).catch(() => undefined);
  }, []);

  const startSharing = async () => {
    try {
      const mine = attempt.current;
      const display = await navigator.mediaDevices.getDisplayMedia({ video: true });
      const screen = display.getVideoTracks()[0];
      if (!screen) {
        return;
      }
      if (mine !== attempt.current) {
        screen.stop();
        return;
      }
      screen.addEventListener('ended', stopSharing);
      media.current.screen = screen;
      setSharing(true);
      setPreview(new MediaStream([screen]));
      await session.current?.setTracks(tracksOf(media.current));
    } catch {
      // Cancelled by the person: nothing changes.
    }
  };

  return {
    phase,
    error,
    notice,
    people,
    preview,
    micOn,
    cameraOn,
    sharing,
    has,
    occupants: config?.occupants ?? [],
    relayUnavailable: config?.relayUnavailable ?? false,
    maxParticipants: config?.maxParticipants ?? 4,
    canShare: typeof navigator.mediaDevices?.getDisplayMedia === 'function',
    join: () => void join(),
    leave: () => backToStart(),
    toggleMicrophone,
    toggleCamera,
    toggleSharing: () => (sharing ? stopSharing() : void startSharing()),
  };
}

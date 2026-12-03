import type { Api } from '../../lib/api';
import { stateLabel } from '../../lib/visio';
import VideoTile from './VideoTile';
import { useVisioRoom } from './useVisioRoom';
import { ErrorMessage, Panel, primaryButton, secondaryButton } from './ui';

type Room = ReturnType<typeof useVisioRoom>;

function Controls({ room }: Readonly<{ room: Room }>) {
  return (
    <div className="flex flex-wrap gap-2">
      <button type="button" className={secondaryButton} disabled={!room.has.microphone} onClick={room.toggleMicrophone}>
        {room.micOn ? 'Couper le micro' : 'Remettre le micro'}
      </button>
      <button type="button" className={secondaryButton} disabled={!room.has.camera} onClick={room.toggleCamera}>
        {room.cameraOn ? 'Couper la caméra' : 'Remettre la caméra'}
      </button>
      {room.canShare ? (
        <button type="button" className={secondaryButton} onClick={room.toggleSharing}>
          {room.sharing ? 'Arrêter le partage' : 'Partager mon écran'}
        </button>
      ) : null}
      <button type="button" className={primaryButton} onClick={room.leave}>
        Quitter
      </button>
    </div>
  );
}

function InRoom({ room }: Readonly<{ room: Room }>) {
  return (
    <>
      <Controls room={room} />
      {room.people.length === 0 ? (
        <p>Vous êtes seul dans la salle. Les autres administrateurs peuvent vous rejoindre depuis la page « Visio ».</p>
      ) : null}
      <div className="grid gap-3 md:grid-cols-2">
        <VideoTile stream={room.preview} label={room.sharing ? 'Vous (écran partagé)' : 'Vous'} mine />
        {room.people.map((person) => (
          <VideoTile
            key={person.peerId}
            stream={person.stream}
            label={`${person.userName} · ${stateLabel(person.state)}`}
          />
        ))}
      </div>
    </>
  );
}

function Lobby({ room }: Readonly<{ room: Room }>) {
  return (
    <>
      <p aria-live="polite">
        {room.occupants.length === 0
          ? 'Personne dans la salle pour l’instant.'
          : `Dans la salle : ${room.occupants.join(', ')}.`}
      </p>
      <button type="button" className={primaryButton} disabled={room.phase === 'joining'} onClick={room.join}>
        {room.phase === 'joining' ? 'Connexion…' : 'Rejoindre la salle'}
      </button>
    </>
  );
}

/** The video room of the administrators (spec §16): image, sound and screen sharing between browsers, nothing recorded. */
export default function VisioPage({ api }: Readonly<{ api: Api }>) {
  const room = useVisioRoom(api);
  return (
    <Panel title="Visio">
      <p className="text-sm text-slate-700">
        Une salle de visio pour les administrateurs, dans le navigateur : image, son et partage d’écran. Rien n’est
        enregistré, et {room.maxParticipants} personnes au plus.
      </p>
      <ErrorMessage error={room.error} />
      {room.notice ? <p className="rounded-lg bg-amber-50 p-3 text-sm text-amber-900">{room.notice}</p> : null}
      {room.relayUnavailable ? (
        <p className="rounded-lg bg-amber-50 p-3 text-sm text-amber-900">
          Le relais TURN est mal réglé (son secret est illisible) : la visio marche, mais pas entre deux réseaux
          stricts. Prévenez la personne qui gère le serveur.
        </p>
      ) : null}
      {room.phase === 'in' ? <InRoom room={room} /> : <Lobby room={room} />}
    </Panel>
  );
}

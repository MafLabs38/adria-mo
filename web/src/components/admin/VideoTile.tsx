import { useEffect, useRef } from 'react';

interface Props {
  stream: MediaStream | null;
  label: string;
  /** The preview of oneself: no sound back (it would echo). */
  mine?: boolean;
}

/** One person's picture, with their name. */
export default function VideoTile({ stream, label, mine = false }: Readonly<Props>) {
  const video = useRef<HTMLVideoElement>(null);
  useEffect(() => {
    if (video.current && video.current.srcObject !== stream) {
      video.current.srcObject = stream;
    }
  }, [stream]);

  return (
    <figure className="relative overflow-hidden rounded-2xl bg-slate-900">
      <video ref={video} autoPlay playsInline muted={mine} className="aspect-video w-full object-contain">
        {/* A live call has no captions to give; the name below says who is speaking. */}
        <track kind="captions" />
      </video>
      <figcaption className="absolute bottom-0 left-0 right-0 bg-black/60 px-3 py-1 text-sm font-semibold text-white">
        {label}
      </figcaption>
    </figure>
  );
}

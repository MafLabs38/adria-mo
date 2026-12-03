import type { MailInfo, MailPreview } from '../../lib/mail';
import { Panel, secondaryButton } from './ui';

function Row({ label, children }: Readonly<{ label: string; children: string }>) {
  return (
    <div className="grid grid-cols-[5rem_1fr] gap-2">
      <dt className="text-slate-600">{label}</dt>
      <dd className="break-words">{children}</dd>
    </div>
  );
}

function photosText({ attachments, photosLeftOut }: MailPreview): string {
  if (attachments.length === 0) {
    return 'aucune pièce jointe';
  }
  const left = photosLeftOut > 0 ? `, ${photosLeftOut} laissée(s) de côté (limite de taille)` : '';
  return `${attachments.length} jointe(s)${left}`;
}

/** The mail as it would leave now: what the administrator reads is what the landlord gets. */
export default function MailPreviewView({
  preview,
  info,
  onClose,
}: Readonly<{ preview: MailPreview; info: MailInfo; onClose: () => void }>) {
  const from = preview.fromName ? `${preview.fromName} <${preview.from}>` : preview.from;
  return (
    <Panel title="Aperçu : le mail tel qu’il partirait maintenant">
      {preview.configured ? null : (
        <p className="rounded-lg bg-amber-50 p-3 text-sm text-amber-900">
          Ce serveur n’a pas de messagerie réglée : voici le mail, mais rien ne partira.
        </p>
      )}
      <dl className="space-y-1 text-sm">
        <Row label="De">{from || '(non réglé)'}</Row>
        <Row label="À">{preview.to.join(', ')}</Row>
        {preview.cc.length > 0 ? <Row label="Cc">{preview.cc.join(', ')}</Row> : null}
        {preview.bcc.length > 0 ? <Row label="Cci">{preview.bcc.join(', ')}</Row> : null}
        <Row label="Objet">{preview.subject}</Row>
        <Row label="Photos">{photosText(preview)}</Row>
      </dl>
      <pre className="whitespace-pre-wrap break-words rounded-lg bg-slate-50 p-3 font-sans text-sm">{preview.body}</pre>
      {info.hasPublicLink ? null : (
        <p className="text-sm text-slate-600">
          Sans adresse publique réglée sur le serveur, le mail ne porte pas de lien vers les fiches.
        </p>
      )}
      <button type="button" className={secondaryButton} onClick={onClose}>
        Fermer l’aperçu
      </button>
    </Panel>
  );
}

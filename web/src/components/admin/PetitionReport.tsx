import { formatDateTime } from '../../lib/labels';
import type { Report } from '../../lib/petition';
import { secondaryButton, primaryButton } from './ui';

/**
 * The list of a petition, to hand over (spec §14): the text, every signature that counts, and the fingerprints that show
 * neither has changed since. It is printed by the browser, which can also save it as a PDF; nothing else is printed.
 */
export default function PetitionReport({
  report,
  timeZone,
  onClose,
}: Readonly<{ report: Report; timeZone: string; onClose: () => void }>) {
  const { petition, signatures } = report;
  return (
    <section className="space-y-4 rounded-2xl bg-white p-6 shadow-sm print:p-0 print:shadow-none">
      <div className="flex flex-wrap gap-2 print:hidden">
        <button type="button" className={primaryButton} onClick={() => globalThis.print()}>
          Imprimer ou enregistrer en PDF
        </button>
        <button type="button" className={secondaryButton} onClick={onClose}>
          Retour
        </button>
      </div>
      <header className="space-y-1">
        <p className="text-sm font-semibold tracking-wide text-slate-600 uppercase">Pétition des habitants</p>
        <h1 className="font-display text-2xl font-extrabold">{petition.title}</h1>
        <p className="text-sm text-slate-700">
          {petition.openedAt ? `Ouverte le ${formatDateTime(petition.openedAt, timeZone)}` : ''}
          {petition.closedAt ? `, terminée le ${formatDateTime(petition.closedAt, timeZone)}` : ''}
        </p>
      </header>
      <div className="whitespace-pre-line">{petition.text}</div>
      <h2 className="font-display text-xl font-bold">
        {signatures.length} signature{signatures.length > 1 ? 's' : ''}
      </h2>
      <table className="w-full border-collapse text-left text-sm">
        <thead>
          <tr className="border-b-2 border-slate-400">
            <th className="py-1 pr-2">Référence</th>
            <th className="py-1 pr-2">Nom</th>
            <th className="py-1 pr-2">Logement</th>
            <th className="py-1 pr-2">Enregistrée</th>
            <th className="py-1">Origine</th>
          </tr>
        </thead>
        <tbody>
          {signatures.map((line) => (
            <tr key={line.id} className="border-b border-slate-200 break-inside-avoid">
              <td className="py-1 pr-2 font-mono">{line.reference}</td>
              <td className="py-1 pr-2">
                {line.lastName.toUpperCase()} {line.firstName}
              </td>
              <td className="py-1 pr-2">{line.place ?? ''}</td>
              <td className="py-1 pr-2">{line.confirmedAt ? formatDateTime(line.confirmedAt, timeZone) : ''}</td>
              <td className="py-1">{line.source === 'paper' ? 'papier' : 'mail confirmé'}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <footer className="space-y-1 border-t-2 border-slate-400 pt-3 text-xs break-inside-avoid">
        <p>
          Liste établie le {formatDateTime(report.generatedAt, timeZone)}. Les signatures « mail confirmé » ont été
          confirmées par la personne elle-même, par un lien envoyé à son adresse mail ; les signatures « papier » sont
          recopiées de feuilles gardées par les administrateurs.
        </p>
        <p>
          Code de contrôle du texte : <span className="font-mono break-all">{petition.fingerprint}</span>
          <br />
          Chaque signataire par mail l’a reçu dans son reçu. Si un seul mot du texte change, ce code change.
        </p>
        <p>
          Code de contrôle de cette liste : <span className="font-mono break-all">{report.listFingerprint}</span>
          <br />
          Si un nom est ajouté, retiré ou modifié, ce code change. Gardez-le : il permet de vérifier plus tard que la
          liste remise n’a pas été modifiée.
        </p>
      </footer>
    </section>
  );
}

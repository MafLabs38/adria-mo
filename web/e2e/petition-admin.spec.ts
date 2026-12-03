import { expect, test } from '@playwright/test';
import { watchErrors } from './helpers';

// The administration of a petition on a sandbox (deploy/sandbox): written, refused when empty, opened, a signature added from
// a paper sheet, the list to hand over, then the signature deleted. The petition stays, since an open one cannot be deleted: the
// title carries the run, and the sandbox is a throwaway stack.
const superAdmin = process.env['E2E_SUPER_ADMIN'] ?? '';
const superAdminPassword = process.env['E2E_SUPER_ADMIN_PASSWORD'] ?? '';
const title = `Pétition d'essai ${Date.now()}`;

test('@stack a petition is written, opened, given a paper signature and listed for handing over', async ({ page }) => {
  const errors = watchErrors(page);
  page.on('dialog', (dialog) => void dialog.accept());

  await page.goto('./admin/');
  await page.getByLabel('Identifiant').fill(superAdmin);
  await page.getByLabel('Mot de passe').fill(superAdminPassword);
  await page.getByRole('button', { name: 'Se connecter' }).click();
  await page.getByRole('link', { name: 'Pétitions' }).click();
  await expect(page.getByRole('heading', { name: 'Pétitions' })).toBeVisible();

  await page.getByRole('button', { name: 'Nouvelle pétition' }).click();
  await page.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(page.getByText('Le titre est obligatoire')).toBeVisible();
  await expect(page.getByText('Le texte est obligatoire')).toBeVisible();

  await page.getByLabel('Titre').fill(title);
  await page.getByLabel('Texte').fill('Nous demandons la réparation de la porte du hall.');
  await page.getByRole('button', { name: 'Enregistrer' }).click();
  const item = page.getByRole('listitem').filter({ hasText: title });
  await expect(item).toContainText('En préparation');
  await item.getByRole('button', { name: 'Ouvrir aux signatures' }).click();
  await expect(item).toContainText('Ouverte');
  await expect(item).toContainText('0 signature');

  await item.getByRole('button', { name: 'Voir les signatures' }).click();
  await item.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await expect(item.getByText('Le prénom et le nom sont obligatoires.')).toBeVisible();
  await item.getByLabel('Prénom').fill('Fatou');
  await item.getByLabel('Nom', { exact: true }).fill('Diallo');
  await item.getByLabel('Cage, étage (facultatif)').fill('cage B, 1er');
  await item.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await expect(item).toContainText('Fatou Diallo (cage B, 1er) · sur papier');
  await expect(item).toContainText('1 signature (dont 1 sur papier)');

  await item.getByRole('button', { name: 'Liste à remettre' }).click();
  await expect(page.getByRole('heading', { name: '1 signature' })).toBeVisible();
  await expect(page.getByRole('cell', { name: 'DIALLO Fatou' })).toBeVisible();
  await expect(page.getByText(/Empreinte de cette liste \(SHA-256\) : [0-9a-f]{64}/)).toBeVisible();
  await page.getByRole('button', { name: 'Retour' }).click();

  await item.getByRole('button', { name: 'Voir les signatures' }).click();
  await item.getByRole('button', { name: 'Supprimer' }).click();
  await expect(item).toContainText('Aucune signature pour l’instant.');
  expect(errors).toEqual([]);
});

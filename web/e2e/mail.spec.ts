import { expect, test } from '@playwright/test';
import { expectNoHorizontalScroll, watchErrors } from './helpers';

// The planned mails on a sandbox (deploy/sandbox), on a phone: a routine is refused with its problems said in French, saved,
// previewed as it would leave, then deleted. Nothing is sent: the send itself is checked by the API tests, against a transport
// that keeps what it is given.
const superAdmin = process.env['E2E_SUPER_ADMIN'] ?? '';
const superAdminPassword = process.env['E2E_SUPER_ADMIN_PASSWORD'] ?? '';
const name = `Point d'essai ${Date.now()}`;

test('@stack a planned mail is checked, saved, previewed and deleted', async ({ page }) => {
  const errors = watchErrors(page);
  page.on('dialog', (dialog) => void dialog.accept());

  await page.goto('./admin/');
  await page.getByLabel('Identifiant').fill(superAdmin);
  await page.getByLabel('Mot de passe').fill(superAdminPassword);
  await page.getByRole('button', { name: 'Se connecter' }).click();
  await page.getByRole('link', { name: 'Mails' }).click();
  await expect(page.getByRole('heading', { name: 'Mails au bailleur' })).toBeVisible();

  // A form with mistakes is refused, field by field, in French.
  await page.getByRole('button', { name: 'Nouvel envoi' }).click();
  await page.getByLabel('Nom (pour vous)').fill(name);
  await page.locator('textarea').first().fill('pas-une-adresse');
  await page.getByLabel(/^Objet/).fill('Le point du {{datte}}');
  await page.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(page.getByText('« pas-une-adresse » n’est pas une adresse valable.')).toBeVisible();
  await expect(page.getByText('« {{datte}} » n’est pas une variable connue')).toBeVisible();

  // Corrected, it is saved and shows when it leaves next.
  await page.locator('textarea').first().fill('bailleur@exemple.test');
  await page.getByLabel(/^Objet/).fill('Parties communes : point du {{date}}');
  await page.getByRole('button', { name: 'Enregistrer' }).click();
  const item = page.getByRole('listitem').filter({ hasText: name });
  await expect(item).toContainText('Chaque lundi à 09 h');
  await expect(item).toContainText('prochain envoi : lundi');
  await expect(item).toContainText('jamais envoyé');

  // The preview is the mail as it would leave now.
  await item.getByRole('button', { name: 'Aperçu' }).click();
  const preview = page.locator('section').filter({ has: page.getByRole('heading', { name: /Aperçu/ }) });
  await expect(preview.getByText('Voici le point sur les parties communes au')).toBeVisible();
  await expect(preview.getByText(/^Parties communes : point du \p{L}+ \d+ \p{L}+ \d{4}$/u)).toBeVisible();
  await expectNoHorizontalScroll(page);

  // Deleted, it is gone from the list.
  await item.getByRole('button', { name: 'Modifier' }).click();
  await page.getByRole('button', { name: 'Supprimer' }).click();
  await expect(page.getByText('L’envoi est supprimé.')).toBeVisible();
  await expect(page.getByRole('listitem').filter({ hasText: name })).toHaveCount(0);
  // The 400 of the refused form is expected; nothing else may go wrong.
  expect(errors).toEqual([]);
});

import { readFileSync } from 'node:fs';
import { expect, test } from '@playwright/test';
import { expectImagesLoaded, expectNoHorizontalScroll, watchErrors } from './helpers';

// The public page reads only the published snapshot: here a simulated one, so the test needs no back end at all.
const photo = readFileSync(new URL('fixtures/porte.jpg', import.meta.url));
const now = new Date();
const daysAgo = (days: number) => new Date(now.getTime() - days * 86_400_000).toISOString();

const snapshot = {
  version: 1,
  publishedAt: now.toISOString(),
  timeZone: 'Europe/Paris',
  petitions: [],
  constats: [
    {
      number: 12,
      title: 'Porte du hall forcée',
      categoryKey: 'portes',
      category: 'Portes et fermetures',
      location: 'Hall B',
      status: 'open',
      firstObservedAt: daysAgo(94),
      updatedAt: daysAgo(1),
      pieces: [
        {
          observedAt: daysAgo(94),
          text: 'Gond arraché',
          photo: { src: 'photos/a.jpg', thumbnail: 'photos/a-t.jpg', width: 1200, height: 900 },
        },
        { observedAt: daysAgo(1), text: 'Toujours cassée', photo: null },
      ],
    },
    {
      number: 7,
      title: 'Ampoule grillée au 3ᵉ',
      categoryKey: 'eclairage',
      category: 'Éclairage',
      location: null,
      status: 'resolved',
      firstObservedAt: daysAgo(0),
      updatedAt: daysAgo(0),
      pieces: [],
    },
  ],
};

test.beforeEach(async ({ page }) => {
  // The page counts the days against the browser's clock: frozen at the instant the snapshot was built from.
  await page.clock.setFixedTime(now);
  await page.route('**/data/constats.json', (route) => route.fulfill({ json: snapshot }));
  await page.route('**/data/photos/*', (route) => route.fulfill({ body: photo, contentType: 'image/jpeg' }));
});

test('@smoke the public page lists the constats of the building on a phone', async ({ page }) => {
  const errors = watchErrors(page);
  await page.goto('./');

  await expect(page).toHaveTitle(/Constats de l'immeuble/);
  await expect(page.getByRole('heading', { level: 1, name: "Constats de l'immeuble" })).toBeVisible();
  const cards = page.getByRole('main').getByRole('listitem');
  await expect(cards).toHaveCount(2);
  await expect(cards.first()).toContainText('Porte du hall forcée');
  await expect(cards.first()).toContainText('Portes et fermetures · Hall B');
  await expect(cards.first()).toContainText('Ouvert');
  await expect(cards.first()).toContainText('ouvert depuis 94 jours');
  await expect(cards.nth(1)).toContainText("ouvert aujourd'hui");
  await expect(page.getByText(/^À jour au /)).toBeVisible();
  await expectImagesLoaded(page, 'main li img');

  // The figures of the building at the top, and the defect that came back.
  await expect(page.getByRole('link', { name: /défauts ouverts/ })).toContainText('94 j');
  await expect(cards.first()).toContainText('constaté 2 fois en 93 jours');

  await page.getByLabel('Trier').selectOption({ label: 'Les plus récents' });
  await expect(cards.first()).toContainText('Ampoule grillée au 3ᵉ');
  await page.getByRole('button', { name: 'Portes et fermetures' }).click();
  await expect(cards).toHaveCount(1);
  await expect(page.getByText('1 constat', { exact: true })).toBeVisible();
  await expect(cards.first()).toContainText('Porte du hall forcée');
  await page.getByRole('button', { name: 'Toutes' }).click();
  await expect(cards).toHaveCount(2);

  await expectNoHorizontalScroll(page);
  expect(errors).toEqual([]);
});

test('@smoke the page of a constat shows its pieces, oldest first', async ({ page }) => {
  const errors = watchErrors(page);
  await page.goto('./');
  await page.getByRole('link', { name: /Porte du hall forcée/ }).click();

  await expect(page).toHaveURL(/constat\/?\?n=12$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Porte du hall forcée' })).toBeVisible();
  await expect(page.getByText('Constat n° 12')).toBeVisible();
  // The history: the first time, then the time it was seen again and how long after.
  await expect(page.getByText('fois constaté')).toBeVisible();
  const days = page.getByRole('main').getByRole('list').first().locator(':scope > li');
  await expect(days).toHaveCount(2);
  await expect(days.first()).toContainText('Premier constat');
  await expect(days.first()).toContainText('Gond arraché');
  await expect(days.nth(1)).toContainText('Constaté de nouveau, 93 jours plus tard');
  await expect(days.nth(1)).toContainText('Toujours cassée');
  await expectImagesLoaded(page, 'article img');
  await expectNoHorizontalScroll(page);

  await page.getByRole('link', { name: '← Tous les constats' }).click();
  await expect(page.getByRole('heading', { level: 1, name: "Constats de l'immeuble" })).toBeVisible();
  expect(errors).toEqual([]);
});

test('@smoke the dashboard gives the figures of the building, charts with their tables', async ({ page }) => {
  const errors = watchErrors(page);
  await page.goto('./');
  await page.getByRole('link', { name: 'Tableau de bord' }).click();

  await expect(page.getByRole('heading', { level: 1, name: 'Tableau de bord' })).toBeVisible();
  await expect(page.getByLabel("L'essentiel")).toContainText('1défauts ouverts');
  await expect(page.getByText('Le plus ancien').locator('..')).toContainText('94 jours');
  const recurring = page.getByRole('region', { name: 'Ce qui revient' });
  await expect(recurring).toContainText('Porte du hall forcée');
  await expect(recurring).toContainText('2 fois en 93 jours');
  await expect(page.getByLabel('Répartition des défauts : 1 au total')).toBeVisible();
  const families = page.getByRole('region', { name: "De quoi il s'agit" });
  await expect(families.getByRole('listitem').filter({ hasText: 'Sécurité et accès' })).toContainText('1');
  // Every chart gives its figures in a table: colors never carry a value alone.
  const months = page.getByRole('region', { name: 'Mois par mois' });
  await months.getByText('Voir les chiffres').click();
  await expect(months.getByRole('table')).toBeVisible();
  await expect(months.getByRole('row')).toHaveCount(7);

  await expectNoHorizontalScroll(page);
  expect(errors).toEqual([]);
});

test('@smoke an unknown constat says it is not published', async ({ page }) => {
  await page.goto('./constat/?n=999');
  await expect(page.getByRole('alert')).toHaveText("Ce constat n'est pas (ou plus) publié.");
});

test('@smoke before any publication the page says there is nothing yet', async ({ page }) => {
  await page.route('**/data/constats.json', (route) => route.fulfill({ status: 404 }));
  await page.goto('./');
  await expect(page.getByText("Aucun constat publié pour l'instant.")).toBeVisible();
});

test('@smoke a broken snapshot shows a message, not a broken page', async ({ page }) => {
  await page.route('**/data/constats.json', (route) => route.fulfill({ json: { version: 99 } }));
  await page.goto('./');
  await expect(page.getByRole('alert')).toContainText('ne peuvent pas être affichés');
});

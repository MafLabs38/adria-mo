import { expect, test, type Page } from '@playwright/test';
import { expectNoHorizontalScroll, watchErrors } from './helpers';

// The petition page reads only the published snapshot, and calls the back end for the three things a signer does. Here both are
// simulated, so the test needs no back end: what it checks is what the signer sees and what the page sends.
const TOKEN = 'abcDEF123_-abcDEF123_-abcDEF12';
const petition = {
  id: 4,
  title: 'Pour un ascenseur qui fonctionne',
  text: 'Depuis des mois, l’ascenseur tombe en panne.\nNous demandons sa réparation.',
  fingerprint: 'a'.repeat(64),
  status: 'open',
  signatures: 7,
  openedAt: '2026-12-01T10:00:00+01:00',
  closedAt: null,
};

// A 1x1 PNG, stretched: the test cares about the gesture, not the picture.
const PIXEL = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==';
const HOLE = 120;

/** The back end's puzzle, simulated: a piece to put at `HOLE` (give or take 6 pixels) by a hand, not a jump. */
async function mockPuzzle(page: Page) {
  let count = 0;
  await page.route('**/api/v1/public/petitions/puzzle', (route) =>
    route.fulfill({
      json: { id: `P${++count}`, background: PIXEL, piece: PIXEL, width: 300, height: 150, pieceWidth: 56 },
    }),
  );
  await page.route('**/api/v1/public/petitions/puzzle/*/answer', async (route) => {
    const answer = route.request().postDataJSON() as { x: number; durationMs: number; moves: number };
    const id = route.request().url().split('/').at(-2);
    // The back end also asks for a hand's pace (350 ms); its own tests cover that, the gesture here is instant.
    const fits = Math.abs(answer.x - HOLE) <= 6 && answer.moves >= 3;
    await (fits
      ? route.fulfill({ json: { ticket: `T-${id}` } })
      : route.fulfill({ status: 400, json: { errors: { '': ['Puzzle'] } } }));
  });
}

/** Slides the piece with the pointer, in small steps, to where the hole is (or to `at`). */
async function slidePiece(page: Page, at = HOLE) {
  const handle = page.getByRole('slider', { name: 'Morceau du puzzle' });
  await expect(handle).toHaveAttribute('aria-disabled', 'false');
  const box = await handle.boundingBox();
  if (!box) {
    throw new Error('The piece of the puzzle is not on the page.');
  }
  const travel = await handle.evaluate(
    (element) => (element.parentElement as HTMLElement).clientWidth - (element as HTMLElement).offsetWidth,
  );
  const goal = (at / 244) * travel;
  const y = box.y + box.height / 2;
  await page.mouse.move(box.x + box.width / 2, y);
  await page.mouse.down();
  await page.mouse.move(box.x + box.width / 2 + goal, y, { steps: 12 });
  await page.mouse.up();
}

function snapshot(petitions: unknown[]) {
  return { version: 1, publishedAt: '2026-12-03T10:00:00+01:00', timeZone: 'Europe/Paris', constats: [], petitions };
}

test('@smoke an open petition is announced on the home page and signed in three plain steps', async ({ page }) => {
  const errors = watchErrors(page);
  const sent: Record<string, unknown>[] = [];
  await page.route('**/data/constats.json', (route) => route.fulfill({ json: snapshot([petition]) }));
  await mockPuzzle(page);
  // The back end checks the form (the page holds no rule of its own): here it answers as it does.
  await page.route('**/api/v1/public/petitions/4/sign', async (route) => {
    const body = route.request().postDataJSON() as Record<string, string>;
    const errors: Record<string, string[]> = {};
    for (const field of ['firstName', 'lastName', 'email']) {
      if (body[field] === '') {
        errors[field] = ['Required'];
      }
    }
    if (body['email'] && !body['email'].includes('@')) {
      errors['email'] = ['Invalid'];
    }
    if (Object.keys(errors).length > 0) {
      await route.fulfill({ status: 400, json: { errors } });
      return;
    }
    if (!body['ticket']) {
      await route.fulfill({ status: 400, json: { errors: { '': ['Puzzle'] } } });
      return;
    }
    sent.push(body);
    await route.fulfill({ status: 202 });
  });

  await page.goto('./');
  const banner = page.getByLabel('Pétition en cours');
  await expect(banner).toContainText('Pour un ascenseur qui fonctionne');
  await expect(banner).toContainText('7 personnes ont signé.');
  await banner.getByRole('link', { name: 'Lire et signer' }).click();

  await expect(page).toHaveURL(/petition\/?\?n=4$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Pour un ascenseur qui fonctionne' })).toBeVisible();
  await expect(page.getByText('Nous demandons sa réparation.')).toBeVisible();

  // Nothing typed: one plain sentence under each field.
  await page.getByRole('button', { name: 'Je signe' }).click();
  await expect(page.getByText('Écrivez votre prénom.')).toBeVisible();
  await expect(page.getByText('Écrivez votre nom.')).toBeVisible();
  await expect(page.getByText('Écrivez votre adresse mail.')).toBeVisible();
  expect(sent).toHaveLength(0);

  // A sentence goes away as soon as the person works on its field, and a wrong address is told how to write one.
  await page.getByLabel('Votre prénom').fill('Marie');
  await expect(page.getByText('Écrivez votre prénom.')).toBeHidden();
  await page.getByLabel('Votre nom').fill('Dupont');
  await page.getByLabel('Votre adresse mail').fill('marie');
  await page.getByRole('button', { name: 'Je signe' }).click();
  await expect(page.getByText('Cette adresse mail ne semble pas correcte.')).toBeVisible();
  expect(sent).toHaveLength(0);

  await page.getByLabel('Votre adresse mail').fill('marie.dupont@exemple.test');
  await page.getByLabel('Votre cage et votre étage (facultatif)').fill('cage A, 3ᵉ');
  await expectNoHorizontalScroll(page);

  // Without the puzzle, a plain sentence says what to do.
  await page.getByRole('button', { name: 'Je signe' }).click();
  await expect(page.getByRole('alert')).toContainText('petit puzzle');
  expect(sent).toHaveLength(0);

  // A piece left too far: a new puzzle comes, and says so.
  await slidePiece(page, 40);
  await expect(page.getByText('Ce n’est pas tout à fait ça.')).toBeVisible();
  await slidePiece(page);
  await expect(page.getByText('✔ Bravo, c’est bien placé.')).toBeVisible();
  await page.getByRole('button', { name: 'Je signe' }).click();

  await expect(page.getByText('Merci. Regardez vos mails.')).toBeVisible();
  await expect(page.getByText('marie.dupont@exemple.test', { exact: true })).toBeVisible();
  await expect(page.getByText('Votre signature ne compte qu’après.')).toBeVisible();
  expect(sent).toEqual([
    {
      firstName: 'Marie',
      lastName: 'Dupont',
      email: 'marie.dupont@exemple.test',
      place: 'cage A, 3ᵉ',
      website: '',
      ticket: expect.stringMatching(/^T-P/),
    },
  ]);
  expect(errors).toEqual([]);
});

test('@smoke the puzzle is asked for when the signer starts on the form, and works with the keyboard alone', async ({
  page,
}) => {
  const asked: string[] = [];
  await page.route('**/data/constats.json', (route) => route.fulfill({ json: snapshot([petition]) }));
  await mockPuzzle(page);
  page.on('request', (request) => {
    if (request.url().endsWith('/public/petitions/puzzle')) {
      asked.push(request.url());
    }
  });
  await page.route('**/api/v1/public/petitions/4/sign', (route) => route.fulfill({ status: 202 }));

  // Reading costs the back end nothing.
  await page.goto('./petition/?n=4');
  await expect(page.getByRole('heading', { name: 'Je signe' })).toBeVisible();
  const handle = page.getByRole('slider', { name: 'Morceau du puzzle' });
  await expect(handle).toHaveAttribute('aria-disabled', 'true');
  expect(asked).toHaveLength(0);

  await page.getByLabel('Votre prénom').fill('Marie');
  await page.getByLabel('Votre nom').fill('Dupont');
  await page.getByLabel('Votre adresse mail').fill('marie.dupont@exemple.test');
  await expect(handle).toHaveAttribute('aria-disabled', 'false');
  expect(asked).toHaveLength(1);

  // Arrow keys move the piece 6 pixels at a time; Enter lets it go. 120 pixels from the start is 20 presses.
  await handle.focus();
  for (let press = 0; press < 20; press++) {
    await page.keyboard.press('ArrowRight');
  }
  await expect(handle).toHaveAttribute('aria-valuenow', '120');
  await page.keyboard.press('Enter');
  await expect(page.getByText('✔ Bravo, c’est bien placé.')).toBeVisible();
  await page.getByRole('button', { name: 'Je signe' }).click();
  await expect(page.getByText('Merci. Regardez vos mails.')).toBeVisible();
});

test('@smoke the link of the mail asks for one press on a button and then says the signature is recorded', async ({
  page,
}) => {
  const errors = watchErrors(page);
  let calls = 0;
  await page.route('**/data/constats.json', (route) => route.fulfill({ json: snapshot([petition]) }));
  await page.route('**/api/v1/public/petitions/confirm', async (route) => {
    calls++;
    expect(route.request().postDataJSON()).toEqual({ token: TOKEN });
    await route.fulfill({
      json: {
        petitionTitle: petition.title,
        firstName: 'Marie',
        lastName: 'Dupont',
        reference: 'P4-0008',
        confirmedAt: '2026-12-03T10:05:00+01:00',
        receiptSent: true,
      },
    });
  });

  await page.goto(`./petition/?n=4#confirmer=${TOKEN}`);
  // Opening the link changes nothing: a mail program that opens links must not sign for anyone.
  await expect(page.getByRole('heading', { name: 'Dernière étape' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Je signe' })).toHaveCount(0);
  expect(calls).toBe(0);

  await page.getByRole('button', { name: 'Je confirme' }).click();

  await expect(page.getByText('Votre signature est enregistrée. Merci Marie.')).toBeVisible();
  await expect(page.getByText('P4-0008')).toBeVisible();
  await expect(page.getByText('Gardez-le : c’est votre preuve.')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Je signe' })).toHaveCount(0);
  expect(calls).toBe(1);
  expect(errors).toEqual([]);
});

test('@smoke a link that no longer works says so and offers to sign again', async ({ page }) => {
  await page.route('**/data/constats.json', (route) => route.fulfill({ json: snapshot([petition]) }));
  await page.route('**/api/v1/public/petitions/confirm', (route) => route.fulfill({ status: 404, json: {} }));

  await page.goto(`./petition/?n=4#confirmer=${TOKEN}`);
  await page.getByRole('button', { name: 'Je confirme' }).click();

  await expect(page.getByText('Ce lien ne marche plus.')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Je signe' })).toBeVisible();
});

test('@smoke the link of the receipt withdraws the signature after one press', async ({ page }) => {
  await page.route('**/data/constats.json', (route) => route.fulfill({ json: snapshot([petition]) }));
  await page.route('**/api/v1/public/petitions/withdraw', (route) =>
    route.fulfill({ json: { petitionTitle: petition.title } }),
  );

  await page.goto(`./petition/?n=4#retirer=${TOKEN}`);
  await expect(page.getByRole('heading', { name: 'Retirer ma signature' })).toBeVisible();
  await page.getByRole('button', { name: 'Je retire ma signature' }).click();

  await expect(page.getByText('Votre signature est retirée.')).toBeVisible();
  await expect(page.getByText('Votre nom et votre adresse sont effacés.')).toBeVisible();
});

test('@smoke a petition that is over cannot be signed, and one that does not exist is said so', async ({ page }) => {
  await page.route('**/data/constats.json', (route) =>
    route.fulfill({ json: snapshot([{ ...petition, status: 'closed', closedAt: '2026-12-02T10:00:00+01:00' }]) }),
  );

  await page.goto('./petition/?n=4');
  await expect(page.getByText('Cette pétition est terminée depuis le 2 décembre 2026.')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Je signe' })).toHaveCount(0);
  await expect(page.getByLabel('Pétition en cours')).toHaveCount(0);

  await page.goto('./petition/?n=99');
  await expect(page.getByText('Il n’y a pas de pétition à cette adresse.')).toBeVisible();
});

test('@smoke the home page shows no petition banner when none is open', async ({ page }) => {
  await page.route('**/data/constats.json', (route) => route.fulfill({ json: snapshot([]) }));

  await page.goto('./');

  await expect(page.getByRole('heading', { level: 1, name: "Constats de l'immeuble" })).toBeVisible();
  await expect(page.getByLabel('Pétition en cours')).toHaveCount(0);
});

test('@smoke when the server does not answer the signer is told nothing was recorded', async ({ page }) => {
  await page.route('**/data/constats.json', (route) => route.fulfill({ json: snapshot([petition]) }));
  await page.route('**/api/v1/public/petitions/4/sign', (route) => route.abort());
  await mockPuzzle(page);

  await page.goto('./petition/?n=4');
  await page.getByLabel('Votre prénom').fill('Marie');
  await page.getByLabel('Votre nom').fill('Dupont');
  await page.getByLabel('Votre adresse mail').fill('marie.dupont@exemple.test');
  await slidePiece(page);
  await page.getByRole('button', { name: 'Je signe' }).click();

  await expect(page.getByRole('alert')).toContainText('Rien n’est enregistré');
});

import { expect, test, type Page } from '@playwright/test';
import { watchErrors } from './helpers';

// The video room with the back end simulated and no camera nor microphone (a CI browser has none): what the administrator sees
// of the lobby, of joining with nothing to share, of someone arriving and leaving, and of leaving. The real call between two
// browsers is checked by hand on a sandbox; here the service worker is blocked, as it would answer the simulated calls itself.
test.use({ serviceWorkers: 'block' });

const me = { userName: 'eric', roles: ['admin'], mustChangePassword: false, timeZone: 'Europe/Paris' };

interface Room {
  others: { peerId: string; userName: string }[];
  occupants: string[];
  left: string[];
}

async function mockBackend(page: Page): Promise<Room> {
  const room: Room = { others: [], occupants: ['marie'], left: [] };
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ json: me }));
  await page.route('**/api/v1/chat/state', (route) => route.fulfill({ json: { unread: 0, lastReadMessageId: 0 } }));
  await page.route('**/api/v1/visio/config', (route) =>
    route.fulfill({ json: { iceServers: [], maxParticipants: 4, occupants: room.occupants, relayUnavailable: false } }),
  );
  await page.route('**/api/v1/visio/peers', (route) => route.fulfill({ json: { peerId: 'moi', peers: [] } }));
  await page.route('**/api/v1/visio/peers/moi?**', (route) =>
    route.fulfill({ json: { peers: room.others, signals: [] } }),
  );
  await page.route('**/api/v1/visio/peers/moi', async (route) => {
    room.left.push(route.request().method());
    await route.fulfill({ status: 204 });
  });
  return room;
}

test('the lobby says who is in the room, and joining without camera says so', async ({ page }) => {
  const errors = watchErrors(page);
  const room = await mockBackend(page);
  await page.goto('./admin/#/visio');

  await expect(page.getByRole('heading', { name: 'Visio' })).toBeVisible();
  await expect(page.getByText('Dans la salle : marie.')).toBeVisible();
  await expect(page.getByText('4 personnes au plus')).toBeVisible();

  await page.getByRole('button', { name: 'Rejoindre la salle' }).click();
  await expect(page.getByRole('button', { name: 'Quitter' })).toBeVisible();
  await expect(page.getByText(/Ni micro ni caméra|connexion sécurisée/)).toBeVisible();
  await expect(page.getByText('Vous êtes seul dans la salle')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Couper le micro' })).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Couper la caméra' })).toBeDisabled();

  // Someone arrives: their tile appears, waiting for the link; then they leave.
  room.others = [{ peerId: 'autre', userName: 'marie' }];
  await expect(page.getByText('marie · connexion…')).toBeVisible({ timeout: 10_000 });
  room.others = [];
  await expect(page.getByText('Vous êtes seul dans la salle')).toBeVisible({ timeout: 10_000 });

  await page.getByRole('button', { name: 'Quitter' }).click();
  await expect(page.getByRole('button', { name: 'Rejoindre la salle' })).toBeVisible();
  await expect.poll(() => room.left).toContain('DELETE');
  expect(errors).toEqual([]);
});

test('a full room is said in French and leaves the lobby as it was', async ({ page }) => {
  await mockBackend(page);
  await page.route('**/api/v1/visio/peers', (route) =>
    route.fulfill({ status: 409, contentType: 'application/json', body: '"Full"' }),
  );
  await page.goto('./admin/#/visio');

  await page.getByRole('button', { name: 'Rejoindre la salle' }).click();

  await expect(page.getByRole('alert')).toContainText('La salle est pleine : quatre personnes au plus.');
  await expect(page.getByRole('button', { name: 'Rejoindre la salle' })).toBeEnabled();
});

test('a relay that is set up wrong is said on the page, and the room stays usable', async ({ page }) => {
  await mockBackend(page);
  await page.route('**/api/v1/visio/config', (route) =>
    route.fulfill({ json: { iceServers: [], maxParticipants: 4, occupants: [], relayUnavailable: true } }),
  );
  await page.goto('./admin/#/visio');

  await expect(page.getByText('Le relais TURN est mal réglé')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Rejoindre la salle' })).toBeEnabled();
});

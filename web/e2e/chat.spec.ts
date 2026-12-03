import { expect, test, type Page } from '@playwright/test';
import { expectNoHorizontalScroll, watchErrors } from './helpers';

// The messaging of the administrators, with the back end simulated: what the administrator sees (the badge, where "new" begins,
// their own message once sent, a message of someone else arriving by itself) and what the page sends. The service worker is
// blocked: it would answer the calls in place of the simulated back end.
test.use({ serviceWorkers: 'block' });

interface Sent {
  read: number[];
  posted: string[];
  settings: unknown[];
}

const me = { userName: 'eric', roles: ['admin'], mustChangePassword: false, timeZone: 'Europe/Paris' };

function message(id: number, author: string, text: string, mine = false) {
  return { id, author, text, createdAt: `2026-12-04T09:0${id}:00+01:00`, mine };
}

/** A thread with two messages of marie, one of which eric has read; marie writes a third while the page is open. */
async function mockBackend(page: Page): Promise<Sent> {
  const sent: Sent = { read: [], posted: [], settings: [] };
  const thread = [
    message(1, 'marie', 'Bonjour, le technicien passe jeudi.'),
    message(2, 'marie', 'Pensez à prévenir la loge.'),
  ];
  let lastRead = 1;
  let settings = {
    reminderMinutes: null as number | null,
    email: null as string | null,
    mailAvailable: true,
    delays: [15, 60, 240],
  };
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ json: me }));
  await page.route('**/api/v1/chat/state', (route) =>
    route.fulfill({
      json: { unread: thread.filter((m) => m.id > lastRead && !m.mine).length, lastReadMessageId: lastRead },
    }),
  );
  await page.route('**/api/v1/chat/messages**', async (route) => {
    const request = route.request();
    if (request.method() === 'POST') {
      const text = (request.postDataJSON() as { text: string }).text;
      sent.posted.push(text);
      const created = message(thread.length + 1, 'eric', text, true);
      thread.push(created);
      await route.fulfill({ status: 201, json: created });
      return;
    }
    const after = Number(new URL(request.url()).searchParams.get('after') ?? 0);
    await route.fulfill({ json: thread.filter((m) => m.id > after) });
  });
  await page.route('**/api/v1/chat/read', async (route) => {
    const upTo = (route.request().postDataJSON() as { upTo: number }).upTo;
    sent.read.push(upTo);
    lastRead = Math.max(lastRead, upTo);
    await route.fulfill({ status: 204 });
  });
  await page.route('**/api/v1/chat/settings', async (route) => {
    if (route.request().method() === 'PUT') {
      const body = route.request().postDataJSON() as { reminderMinutes: number | null; email: string };
      sent.settings.push(body);
      settings = { ...settings, reminderMinutes: body.reminderMinutes, email: body.email || null };
    }
    await route.fulfill({ json: settings });
  });
  // The message that arrives while the page is open.
  (page as Page & { arrive?: () => void }).arrive = () =>
    thread.push(message(thread.length + 1, 'marie', 'Le technicien est là.'));
  return sent;
}

test('the badge counts the unread messages, the page marks them read and shows where the new ones begin', async ({
  page,
}) => {
  const errors = watchErrors(page);
  const sent = await mockBackend(page);

  await page.goto('./admin/');
  const link = page.getByRole('link', { name: 'Messagerie, 1 message non lu' });
  await expect(link).toContainText('1');

  await link.click();
  await expect(page.getByRole('heading', { name: 'Messagerie' })).toBeVisible();
  const thread = page.getByRole('list', { name: 'Messages' });
  await expect(thread).toContainText('Bonjour, le technicien passe jeudi.');
  await expect(thread).toContainText('Pensez à prévenir la loge.');
  await expect(thread.getByLabel('Nouveaux messages')).toBeVisible();
  await expect(thread.getByRole('listitem').nth(1)).toContainText('Nouveaux messages');
  await expect.poll(() => sent.read).toContain(2);
  await expect(page.getByRole('link', { name: 'Messagerie', exact: true })).toBeVisible();
  await expectNoHorizontalScroll(page);
  expect(errors).toEqual([]);
});

test('a message is sent, shown as mine, and one that arrives meanwhile appears by itself', async ({ page }) => {
  const errors = watchErrors(page);
  const sent = await mockBackend(page);
  await page.goto('./admin/#/messagerie');
  await expect(page.getByRole('list', { name: 'Messages' })).toContainText('Pensez à prévenir la loge.');

  const send = page.getByRole('button', { name: 'Envoyer' });
  await expect(send).toBeDisabled();
  await page.getByLabel('Votre message').fill('  Merci, je préviens la loge.  ');
  await send.click();
  const mine = page.getByRole('listitem').filter({ hasText: 'Merci, je préviens la loge.' });
  await expect(mine).toContainText('Vous');
  await expect(page.getByLabel('Votre message')).toHaveValue('');
  expect(sent.posted).toEqual(['  Merci, je préviens la loge.  ']);

  (page as Page & { arrive?: () => void }).arrive?.();
  await expect(page.getByRole('list', { name: 'Messages' })).toContainText('Le technicien est là.', {
    timeout: 15_000,
  });
  expect(errors).toEqual([]);
});

test('the reminder by mail is chosen with an address and saved', async ({ page }) => {
  const errors = watchErrors(page);
  const sent = await mockBackend(page);
  await page.goto('./admin/#/messagerie');

  await expect(page.getByLabel('Me prévenir')).toHaveValue('');
  await page.getByLabel('Me prévenir').selectOption({ label: 'Après 1 heure sans lecture' });
  await page.getByLabel('Mon adresse mail').fill('eric@exemple.test');
  await page.getByRole('button', { name: 'Enregistrer' }).click();

  await expect(page.getByText('Enregistré.')).toBeVisible();
  expect(sent.settings).toEqual([{ reminderMinutes: 60, email: 'eric@exemple.test' }]);
  expect(errors).toEqual([]);
});

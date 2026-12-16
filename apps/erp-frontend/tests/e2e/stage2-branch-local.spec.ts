import { submitLoginForm } from './helpers/session.ts';
import { expect, test } from '@playwright/test';
import { BRANCH_DT_ID } from './helpers/authContext.ts';
import {
  loginStage2User,
  SEEDED_ORDER_DT_DRAFT_NO,
  SEEDED_INVOICE_DT_PAID_NO,
} from './helpers/salesStage2.ts';

test('BranchLocal cashier sees the enrolled branch and receives 403 for another branch order', async ({
  page,
}) => {
  const session = page.waitForResponse(
    (response) => response.url().endsWith('/api/v1/auth/me') && response.ok()
  );
  await loginStage2User(page, 'Cashier', {
    stage: 2,
    runtime_mode: 'BranchLocal',
  });
  expect(await (await session).json()).toMatchObject({
    role: 'Cashier',
    runtime_mode: 'BranchLocal',
    branch_scope: 'ASSIGNED',
    branch_ids: [BRANCH_DT_ID],
  });
  const orders = page.waitForResponse((response) => {
    const url = new URL(response.url());
    return (
      url.pathname === '/api/v1/sales-orders' &&
      url.searchParams.get('branch_id') === BRANCH_DT_ID
    );
  });
  await page.getByRole('link', { name: 'Sales Orders' }).click();
  expect((await orders).status()).toBe(200);
  await expect(
    page.getByRole('link', { name: SEEDED_ORDER_DT_DRAFT_NO })
  ).toBeVisible();
  await expect(page.getByRole('link', { name: /POS-MED-ALX-/ })).toHaveCount(0);
  await expect(
    page.getByRole('combobox', { name: 'Active branch' })
  ).toHaveCount(0);

  await expect(
    page.getByRole('button', { name: 'Terminal Settings' })
  ).toHaveCount(0);
  const foreignOrder = '/sales-orders/22222222-9999-4111-8111-000000000007';
  const denied = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1' + foreignOrder
  );
  await page.goto(foreignOrder);
  const response = await denied;
  expect(response.status()).toBe(403);
  expect(await response.json()).toMatchObject({
    error: { code: 'FORBIDDEN_BRANCH' },
  });
  await expect(page.getByText('Branch access restricted')).toBeVisible();
  await expect(
    page.getByRole('button', { name: 'Proceed to Cash Checkout' })
  ).toHaveCount(0);
});

test('MSW only: unlink, activate, read stock and start a local historical return', async ({
  page,
  baseURL,
}) => {
  test.skip(
    !baseURL?.startsWith('http://127.0.0.1:'),
    'Only run with isolated local MSW'
  );
  await page.addInitScript(() =>
    localStorage.setItem('erp_active_node', 'branchLocal')
  );
  await page.route('**/local-node/reset', (route) => route.abort());
  const forbidden: string[] = [];
  page.on('request', (request) => {
    if (
      request.url().includes('/sync/bootstrap') ||
      request.headers()['x-branch-enrollment-token'] ||
      request.url().includes(':5001/api/')
    )
      forbidden.push(new URL(request.url()).pathname);
  });
  await loginStage2User(page, 'Admin', {
    stage: 2,
    runtime_mode: 'BranchLocal',
  });
  expect(
    await page.evaluate(() =>
      navigator.serviceWorker.controller?.scriptURL.endsWith(
        '/mockServiceWorker.js'
      )
    )
  ).toBe(true);
  const settings = page.getByRole('button', { name: 'Terminal Settings' });
  await settings.click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toBeVisible();
  await page.keyboard.press('Shift+Tab');
  await expect(dialog.getByLabel(/Type branch code/)).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(settings).toBeFocused();
  await settings.click();
  const submit = page.getByRole('button', { name: 'Sync & Unlink Terminal' });
  await expect(submit).toBeDisabled();
  await page.getByLabel(/Type branch code/).fill('MED-DT');
  const paths: string[] = [];
  page.on('framenavigated', (frame) => {
    if (frame === page.mainFrame()) paths.push(new URL(frame.url()).pathname);
  });
  await submit.click();
  await expect(page).toHaveURL(/activate-branch$/);
  expect(paths).not.toContain('/login');
  await page.getByLabel('Enrollment token').fill('msw-one-use-enrollment');
  await page.getByRole('button', { name: 'Activate & Start Sync' }).click();
  await expect(page.getByText('Stock balances', { exact: true })).toBeVisible();
  await expect(page.getByText('Sales invoices', { exact: true })).toBeVisible();
  await page.getByRole('link', { name: 'Continue to sign in' }).click();
  await submitLoginForm(page, { username: 'sarah.pharm@medcare.test' });
  const stock = page.waitForResponse(
    (r) => r.url().includes('/inventory/balances') && r.ok()
  );
  await page.getByRole('link', { name: 'Inventory', exact: true }).click();
  expect((await stock).fromServiceWorker()).toBe(true);
  await page.getByRole('link', { name: 'Sales Invoices' }).click();
  await page
    .getByRole('link', { name: 'View invoice ' + SEEDED_INVOICE_DT_PAID_NO })
    .click();
  await page.getByRole('link', { name: 'Create Return' }).click();
  await expect(
    page.getByRole('heading', { name: 'Create Sales Return' })
  ).toBeVisible();
  expect(forbidden).toEqual([]);
});

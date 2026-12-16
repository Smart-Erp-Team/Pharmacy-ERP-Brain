import { expect, test } from '@playwright/test';
import { BRANCH_ALX_ID, BRANCH_DT_ID } from './helpers/authContext.ts';
import { loginStage2User } from './helpers/salesStage2.ts';
import { loginAsWorkspaceUser } from './helpers/session.ts';

test('branch controls agree and every balance request uses a location from its own branch', async ({
  page,
}) => {
  await loginAsWorkspaceUser(page, '/inventory');
  const urls: URL[] = [];
  page.on('request', (req) => {
    const url = new URL(req.url());
    if (url.pathname.endsWith('/inventory/balances')) urls.push(url);
  });
  const top = page.getByLabel('Active branch', { exact: true });
  const local = page.getByLabel('Branch', { exact: true });
  const location = page.getByLabel('Storage location', { exact: true });
  const alxLoc = '11111111-9999-4111-8111-000000000006';
  const dtLoc = '11111111-9999-4111-8111-000000000003';

  await expect(top).toHaveCount(0);
  await local.selectOption(BRANCH_ALX_ID);
  await location.selectOption(alxLoc);
  await expect
    .poll(() => urls.some((u) => u.searchParams.get('location_id') === alxLoc))
    .toBe(true);

  const go = async (name: string) =>
    page.getByRole('link', { name, exact: true }).click();
  await go('Overview');
  await expect(top).toHaveValue(BRANCH_ALX_ID);
  await top.selectOption(BRANCH_DT_ID);
  await go('Inventory');
  await expect(local).toHaveValue(BRANCH_DT_ID);
  await expect(location).toHaveValue('');
  await location.selectOption(dtLoc);
  await expect
    .poll(() => urls.some((u) => u.searchParams.get('location_id') === dtLoc))
    .toBe(true);

  await local.selectOption(BRANCH_ALX_ID);
  await expect(local).toHaveValue(BRANCH_ALX_ID);
  await expect(location).toHaveValue('');
  for (const url of urls) {
    const branch = url.searchParams.get('branch_id');
    expect([null, branch === BRANCH_ALX_ID ? alxLoc : dtLoc]).toContain(
      url.searchParams.get('location_id')
    );
  }

  const ledger = page.waitForRequest((req) =>
    new URL(req.url()).pathname.endsWith('/inventory/transactions')
  );
  await page.getByRole('tab', { name: 'Inventory Ledger History' }).click();
  expect(new URL((await ledger).url()).searchParams.get('branch_id')).toBe(
    BRANCH_ALX_ID
  );
});

test('Stage 2 overview scopes alerts to the selected branch and opens each balance filter', async ({
  page,
}) => {
  await page.clock.setFixedTime(new Date('2026-12-01T12:00:00Z'));
  const errors = await loginStage2User(
    page,
    'Admin',
    { stage: 2, runtime_mode: 'Cloud' },
    '/inventory'
  );
  const branch = page.getByLabel('Branch', { exact: true });
  const overview = page.getByRole('tab', { name: 'Stock Overview' });
  const lot = page.getByText('MEDCARE-LOT-EXP');
  await branch.selectOption(BRANCH_DT_ID);
  await overview.click();
  await expect(lot).toBeVisible();
  await branch.selectOption(BRANCH_ALX_ID);
  await expect(page.getByText('No flags in this view')).toBeVisible();
  await expect(lot).toBeHidden();
  await branch.selectOption(BRANCH_DT_ID);
  for (const [label, status] of [
    ['low stock', 'LOW_STOCK'],
    ['out of stock', 'OUT_OF_STOCK'],
    ['near expiry', 'NEAR_EXPIRY'],
    ['expired batches', 'EXPIRED'],
  ] as const) {
    await overview.click();
    await expect(lot).toBeVisible();
    await page
      .getByRole('button', { name: 'View ' + label + ' balances' })
      .press('Enter');
    await expect(page.getByLabel('Stock Status')).toHaveValue(status);
    await expect(page).toHaveURL(new RegExp('stock_status=' + status));
    await expect(branch).toHaveValue(BRANCH_DT_ID);
  }
  await page.reload();
  await expect(page.getByLabel('Stock Status')).toHaveValue('EXPIRED');
  await expect(page.getByRole('row', { name: /MED-AUG-1000/ })).toBeVisible();
  await expect(page.getByRole('row', { name: /MED-PAN-500/ })).toBeHidden();
  expect(errors).toEqual([]);
});

test('BranchLocal refreshes the session, status and dashboard once without reloading', async ({
  page,
}) => {
  await page.addInitScript(() =>
    localStorage.setItem('erp_active_node', 'branchLocal')
  );
  const errors = await loginStage2User(page, 'Admin', {
    stage: 2,
    runtime_mode: 'BranchLocal',
  });
  const controls = page.getByRole('button', { name: 'Sync Now' });
  await expect(controls).toHaveCount(2);
  expect(
    await page.evaluate(() =>
      navigator.serviceWorker.controller?.scriptURL.endsWith(
        '/mockServiceWorker.js'
      )
    )
  ).toBe(true);
  const paths: string[] = [];
  let navigated = false;
  page.on('request', (request) => {
    paths.push(request.method() + ' ' + new URL(request.url()).pathname);
  });
  page.on('framenavigated', (frame) => {
    if (frame === page.mainFrame()) navigated = true;
  });
  await page
    .getByRole('main')
    .getByRole('button', { name: 'Sync Now' })
    .press('Enter');
  await expect(page.getByText(/Synced .*operation/)).toBeVisible();
  for (const path of [
    'POST /api/v1/local-node/sync-now',
    'GET /api/v1/auth/me',
    'GET /api/v1/local-node/status',
    'GET /api/v1/dashboard/overview',
  ]) {
    expect(paths.filter((p) => p === path)).toHaveLength(1);
  }
  await expect(page.getByText('Pending Sync: 0')).toBeVisible();
  await expect(page.getByText('Up to date')).toBeVisible();
  expect(navigated).toBe(false);
  expect(errors).toEqual([]);
});

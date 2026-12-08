import { expect, test } from '@playwright/test';
import { BRANCH_ALX_ID, BRANCH_DT_ID } from './helpers/authContext.ts';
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

  await local.selectOption(BRANCH_ALX_ID);
  await expect(top).toHaveValue(BRANCH_ALX_ID);
  await location.selectOption(alxLoc);
  await expect
    .poll(() => urls.some((u) => u.searchParams.get('location_id') === alxLoc))
    .toBe(true);

  await top.selectOption(BRANCH_DT_ID);
  await expect(local).toHaveValue(BRANCH_DT_ID);
  await expect(location).toHaveValue('');
  await location.selectOption(dtLoc);
  await expect
    .poll(() => urls.some((u) => u.searchParams.get('location_id') === dtLoc))
    .toBe(true);

  await local.selectOption(BRANCH_ALX_ID);
  await expect(top).toHaveValue(BRANCH_ALX_ID);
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

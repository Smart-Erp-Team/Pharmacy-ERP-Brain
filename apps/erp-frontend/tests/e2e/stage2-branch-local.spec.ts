import { expect, test } from '@playwright/test';
import { BRANCH_DT_ID } from './helpers/authContext.ts';
import {
  loginStage2User,
  SEEDED_ORDER_DT_DRAFT_NO,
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

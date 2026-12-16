import { expect, test, type Page } from '@playwright/test';
import {
  BRANCH_ALX_ID,
  BRANCH_DT_ID,
  mockAuthMe,
} from './helpers/authContext.ts';
import {
  AUGMENTIN_BOX_UOM_ID,
  AUGMENTIN_NAME,
  SEEDED_INVOICE_DT_PAID_NO,
  SEEDED_ORDER_DT_DRAFT_NO,
  STAGE2_USERS,
  addCatalogLineInPos,
  loginStage2User,
} from './helpers/salesStage2.ts';

const S2_CLOUD = { stage: 2, runtime_mode: 'Cloud' } as const;
const S2_LOCAL = { stage: 2, runtime_mode: 'BranchLocal' } as const;

async function loginLocal(page: Page, role: 'Cashier' | 'Pharmacist') {
  await page.addInitScript(() =>
    localStorage.setItem('erp_active_node', 'branchLocal')
  );
  const errors = await loginStage2User(page, role, S2_LOCAL);
  await expect(
    page.getByRole('button', { name: 'Switch to Cloud', exact: true })
  ).toBeVisible();
  return errors;
}

test.describe('Stage 2 Capabilities, RBAC & Runtime Matrix', () => {
  test('@smoke Stage 1 hides sales nav links and renders StageGate unavailable (not 403) on /sales-orders', async ({
    page,
  }) => {
    const errors = await loginStage2User(page, 'Admin', {
      stage: 1,
      runtime_mode: 'Cloud',
    });
    const nav = page.getByRole('navigation');
    for (const label of ['Sales Orders', 'Sales Invoices', 'Sales Returns']) {
      await expect(nav.getByRole('link', { name: label })).toBeHidden();
    }
    await page.goto('/sales-orders');
    await expect(page.getByTestId('stage-gate-unavailable')).toBeVisible();
    await expect(page.getByText('Stage 2 unavailable')).toBeVisible();
    await expect(page.getByTestId('role-gate-forbidden')).toBeHidden();
    expect(errors).toEqual([]);
  });

  test('Stage 2 Cloud renders read-only Orders, Invoices, and Returns without write controls', async ({
    page,
  }) => {
    const errors = await loginStage2User(page, 'Admin', S2_CLOUD);
    const btn = (name: string) => page.getByRole('button', { name });
    const lnk = (name: string) => page.getByRole('link', { name });
    await lnk('Sales Orders').click();
    await expect(page.getByText('Read-only sales orders')).toBeVisible();
    await expect(btn('New Draft')).toBeHidden();
    await lnk(SEEDED_ORDER_DT_DRAFT_NO).click();
    await expect(page.getByText('Draft is read-only')).toBeVisible();
    await expect(btn('Proceed to Cash Checkout')).toBeHidden();
    await lnk('Sales Invoices').click();
    await lnk(`View invoice ${SEEDED_INVOICE_DT_PAID_NO}`).click();
    await expect(lnk('Back to invoices')).toBeVisible();
    await expect(lnk('Create Return')).toBeHidden();
    await lnk('Sales Returns').click();
    await expect(page.getByText('Read-only mode')).toBeVisible();
    await expect(btn('New sales return')).toBeHidden();
    expect(errors).toEqual([]);
  });

  test('BranchLocal Pharmacist has POS Orders write parity and Create Return while staying blocked on /employees', async ({
    page,
  }) => {
    const errors = await loginLocal(page, 'Pharmacist');
    const btn = (name: string) => page.getByRole('button', { name });
    const lnk = (name: string) => page.getByRole('link', { name });
    await lnk('Sales Orders').click();
    await expect(page.getByText('Read-only sales orders')).toBeHidden();
    await expect(btn('New Draft')).toBeVisible();
    await expect(
      page.getByRole('tab', { name: 'New Draft / POS Cart' })
    ).toBeVisible();
    await lnk(SEEDED_ORDER_DT_DRAFT_NO).click();
    await expect(page.getByText('Draft is read-only')).toBeHidden();
    await expect(btn('Proceed to Cash Checkout')).toBeVisible();
    await expect(btn('Save Line Changes')).toBeVisible();
    await expect(btn('Cancel Draft')).toBeVisible();
    await lnk('Sales Invoices').click();
    await lnk(`View invoice ${SEEDED_INVOICE_DT_PAID_NO}`).click();
    await expect(lnk('Create Return')).toBeVisible();
    await page.goto('/employees');
    await expect(page.getByTestId('role-gate-forbidden')).toBeVisible();
    expect(errors).toEqual([]);
  });

  test('a simulated multi-branch UI clears the cart on switch and respects the cashier session', async ({
    page,
  }) => {
    await mockAuthMe(page, {
      username: STAGE2_USERS.Cashier,
      role: 'Cashier',
      runtime_mode: 'BranchLocal',
      branch_scope: 'ASSIGNED',
      branch_ids: [BRANCH_DT_ID, BRANCH_ALX_ID],
      scopes: [
        'inventory:read',
        'sales:read',
        'sales:write',
        'return:read',
        'return:write',
      ],
    });
    const errors = await loginLocal(page, 'Cashier');
    const lnk = (name: string) => page.getByRole('link', { name });
    await lnk('Sales Orders').click();
    await expect(lnk('POS-MED-DT-0001')).toBeVisible();
    await expect(lnk('POS-MED-ALX-0001')).toBeHidden();
    await page.getByRole('tab', { name: 'New Draft / POS Cart' }).click();
    await addCatalogLineInPos(page, {
      searchTerm: 'Augmentin',
      productName: AUGMENTIN_NAME,
      uomId: AUGMENTIN_BOX_UOM_ID,
      quantity: '1',
    });
    await expect(page.getByRole('row', { name: AUGMENTIN_NAME })).toBeVisible();
    const branchSelect = page.getByLabel('Active branch');
    await expect(branchSelect).toHaveCount(0);
    await lnk('Overview').click();
    await branchSelect.selectOption(BRANCH_ALX_ID);
    await lnk('Sales Orders').click();
    await page.getByRole('tab', { name: 'New Draft / POS Cart' }).click();
    await expect(page.getByText('POS cart is empty')).toBeVisible();
    await page.getByRole('tab', { name: 'Orders History' }).click();
    await expect(page.getByText('Branch access restricted')).toBeVisible();
    await expect(lnk('POS-MED-ALX-0001')).toBeHidden();
    await expect(lnk('POS-MED-DT-0001')).toBeHidden();
    await lnk('Overview').click();
    await branchSelect.selectOption(BRANCH_DT_ID);
    await lnk('Sales Orders').click();
    await page.getByRole('tab', { name: 'New Draft / POS Cart' }).click();
    await expect(page.getByText('POS cart is empty')).toBeVisible();
    expect(errors).toEqual([]);
  });
});

import { expect, test, type Page } from '@playwright/test';
import {
  BRANCH_DT_ID,
  BRANCH_ALX_ID,
  currentUserFixture,
} from './helpers/authContext.ts';
import { mockApiResponse } from './helpers/mswBridge.ts';
import {
  loginStage2User,
  addCatalogLineInPos,
  AUGMENTIN_BOX_UOM_ID,
  AUGMENTIN_NAME,
} from './helpers/salesStage2.ts';

async function signal(page: Page, online: boolean) {
  // Change the browser hint without disconnecting the local API.
  await page.evaluate((value) => {
    Object.defineProperty(navigator, 'onLine', { configurable: true, value });
    window.dispatchEvent(new Event(value ? 'online' : 'offline'));
  }, online);
}

test('Cloud keyboard navigation and offline status', async ({ page }) => {
  await page.setViewportSize({ width: 1180, height: 600 });
  const errors = await loginStage2User(page, 'Admin', {
    stage: 2,
    runtime_mode: 'Cloud',
  });
  const bar = page.getByRole('banner');
  const rail = page.getByRole('complementary');
  const branch = bar.getByLabel('Active branch');
  await branch.focus();
  await page.keyboard.press('Control+b');
  await expect(rail).toHaveCSS('width', '248px');
  await branch.press('End');
  await expect(branch).toHaveValue(BRANCH_ALX_ID);
  const toggle = bar.getByRole('button', { name: 'Collapse sidebar' });
  await toggle.focus();
  await page.keyboard.press('Control+b');
  await expect(rail).toHaveCSS('width', '68px');
  const column = page.getByRole('main').locator('..');
  await expect(column).toHaveCSS('margin-left', '68px');
  const inventory = rail.getByRole('link', { name: 'Inventory' });
  await expect(inventory).toHaveAttribute('title', 'Inventory');
  await page.reload();
  await expect(
    bar.getByRole('button', { name: 'Expand sidebar' })
  ).toBeVisible();
  await expect(rail).toHaveCSS('width', '68px');
  await page.evaluate(() => window.scrollTo(0, 300));
  await expect
    .poll(() => page.evaluate(() => window.scrollY))
    .toBeGreaterThan(0);
  await expect(bar).toHaveCSS('top', '0px');
  await rail.getByRole('link', { name: 'Products' }).press('Enter');
  await expect(branch).toHaveCount(0);
  await expect.poll(() => page.evaluate(() => window.scrollY)).toBe(0);
  await signal(page, false);
  await expect(bar.getByText('Offline · Check Connection')).toBeVisible();
  await signal(page, true);
  await expect(bar.getByText(/Offline/)).toHaveCount(0);
  expect(errors).toEqual([]);
});

async function localLogin(page: Page, role: 'Cashier' | 'Admin', stage: 2 | 3) {
  await page.addInitScript(() =>
    localStorage.setItem('erp_active_node', 'branchLocal')
  );
  return loginStage2User(page, role, { stage, runtime_mode: 'BranchLocal' });
}

test('BranchLocal terminal and sync at 1180px', async ({ page }) => {
  await page.setViewportSize({ width: 1180, height: 800 });
  const name = 'Downtown Flagship Pharmacy '.repeat(6).trim();
  await mockApiResponse(page, {
    method: 'GET',
    path: '/api/v1/local-node/status',
    status: 200,
    body: {
      runtime_mode: 'BranchLocal',
      is_enrolled: true,
      organization_id: currentUserFixture.organization_id,
      branch_id: BRANCH_DT_ID,
      branch_code: 'MED-DT',
      branch_name: name,
      cloud_base_url: 'http://localhost:5001',
      last_bootstrap_at: null,
      pending_outbox_count: 7,
    },
  });
  const errors = await localLogin(page, 'Admin', 3);
  const bar = page.getByRole('banner');
  await expect(bar.getByText('Stage 3')).toBeVisible();
  await signal(page, false);
  await expect(bar.getByText('Offline · Local POS Active')).toBeVisible();
  await expect(bar.getByText('Pending Sync: 7')).toBeVisible();
  const label = bar.getByText('BranchLocal: MED-DT - ' + name, { exact: true });
  await expect(bar.getByTitle('BranchLocal: MED-DT - ' + name)).toBeVisible();
  await expect(label).toBeVisible();
  expect(
    await label.evaluate(
      (el) => el.scrollWidth > el.clientWidth && el.clientWidth <= 200
    )
  ).toBe(true);
  expect(await bar.evaluate((el) => el.scrollWidth <= el.clientWidth)).toBe(
    true
  );
  await expect(bar.getByRole('button', { name: 'Sync Now' })).toBeEnabled();
  await expect(
    bar.getByRole('button', { name: 'Switch to Cloud' })
  ).toBeVisible();
  const settings = bar.getByRole('button', { name: 'Terminal Settings' });
  await settings.press('Enter');
  const dialog = page.getByRole('dialog');
  await expect(dialog).toBeVisible();
  expect(
    await dialog.evaluate((el) => el.getBoundingClientRect().height)
  ).toBeGreaterThan(64);
  await page.keyboard.press('Escape');
  await expect(settings).toBeFocused();
  await signal(page, true);
  await expect(bar.getByText(/Offline/)).toHaveCount(0);
  await expect(bar.getByText('Pending Sync: 7')).toBeVisible();
  expect(errors).toEqual([]);
});

test('BranchLocal offline draft', async ({ page }) => {
  const errors = await localLogin(page, 'Cashier', 2);
  await signal(page, false);
  await expect(page.getByText('Offline · Local POS Active')).toBeVisible();
  await page.getByRole('link', { name: 'Sales Orders' }).click();
  await page.getByRole('button', { name: 'New Draft' }).click();
  await addCatalogLineInPos(page, {
    searchTerm: 'Augmentin',
    productName: AUGMENTIN_NAME,
    uomId: AUGMENTIN_BOX_UOM_ID,
    quantity: '1',
  });
  await page.getByRole('button', { name: 'Save Draft' }).click();
  await expect(
    page.getByRole('heading', { name: /POS-MED-DT-/ })
  ).toBeVisible();
  expect(errors).toEqual([]);
});

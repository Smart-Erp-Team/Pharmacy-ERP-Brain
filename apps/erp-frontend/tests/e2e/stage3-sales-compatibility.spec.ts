import { expect, test } from '@playwright/test';
import {
  loginStage2User,
  openCashCheckoutDialog,
  openSeededDraftOrder,
} from './helpers/salesStage2.ts';

test('Stage 3 Cloud keeps sales read-only without adding purchasing routes to navigation', async ({
  page,
}) => {
  const errors = await loginStage2User(page, 'Admin', {
    stage: 3,
    runtime_mode: 'Cloud',
  });
  await expect(page.getByText('Stage 3', { exact: true })).toBeVisible();
  const nav = page.getByRole('navigation');
  await expect(
    nav.getByRole('link', { name: /purchase orders|suppliers/i })
  ).toHaveCount(0);
  await nav.getByRole('link', { name: 'Sales Orders' }).click();
  await expect(page.getByText('Read-only sales orders')).toBeVisible();
  await expect(page.getByRole('button', { name: 'New Draft' })).toHaveCount(0);
  expect(errors).toEqual([]);
});

test('Stage 3 local cashier can scan, complete a draft, reload a historical invoice and search historical returns', async ({
  page,
}) => {
  await page.addInitScript(() =>
    localStorage.setItem('erp_active_node', 'branchLocal')
  );
  const errors = await loginStage2User(page, 'Cashier', {
    stage: 3,
    runtime_mode: 'BranchLocal',
  });
  await page.getByRole('link', { name: 'Sales Orders' }).click();
  await page.getByRole('button', { name: 'New Draft' }).click();
  const input = page.getByLabel('Search catalog');
  await input.fill(']q301062210010000191720010110TestLot');
  await input.press('Enter');
  await expect(page.getByText(/Expired pack.*Exp 2020-01-01/)).toBeVisible();
  await page.getByRole('button', { name: 'Clear', exact: true }).click();
  await page.getByRole('tab', { name: 'Orders History' }).click();
  await openSeededDraftOrder(page);
  const dlg = await openCashCheckoutDialog(page);
  await dlg.getByLabel('Cash Tendered (Paid Amount)').fill('500');
  await dlg.getByRole('button', { name: 'Complete Cash Checkout' }).click();
  await dlg.getByRole('link', { name: 'View Invoice' }).click();
  await expect(
    page.getByRole('heading', { name: /INV-MED-DT-/ })
  ).toBeVisible();
  await expect(page.getByText(/Downtown Flagship.*Currency/)).toBeVisible();
  await expect(page.getByRole('link', { name: 'Create Return' })).toBeVisible();
  await page.getByRole('link', { name: 'Sales Returns', exact: true }).click();
  await page.getByRole('button', { name: 'New sales return' }).click();
  const picker = page.getByRole('region', { name: 'Branch invoices' });
  await picker.getByLabel('Invoice number').fill('DT-0003');
  await expect(
    picker.getByText('No invoices found for this branch')
  ).toBeVisible();
  await picker.getByRole('switch', { name: /Last 14 days/ }).press('Space');
  await expect(
    picker.getByText('Outside 14-day return window', { exact: true })
  ).toBeVisible();
  await picker.getByRole('link', { name: 'INV-MED-DT-0003' }).click();
  await expect(
    page.getByText('Outside 14-day return window', { exact: true })
  ).toBeVisible();
  // MSW resets in-memory writes on reload. Use a persisted seed for a cold link.
  await page.reload();
  await expect(
    page.getByRole('heading', { name: 'INV-MED-DT-0003' })
  ).toBeVisible();
  await expect(page.getByText(/Downtown Flagship.*Currency/)).toBeVisible();
  await expect(
    page.getByText('Outside 14-day return window', { exact: true })
  ).toBeVisible();
  await expect(page.getByRole('link', { name: 'Create Return' })).toBeVisible();
  expect(errors).toEqual([]);
});

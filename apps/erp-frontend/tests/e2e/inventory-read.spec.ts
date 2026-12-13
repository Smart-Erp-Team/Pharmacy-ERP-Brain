import { expect, test } from '@playwright/test';
import { BRANCH_DT_ID } from './helpers/authContext.ts';
import { loginWithUserContext } from './helpers/session.ts';

test('Admin on Cloud inspects MEDCARE FEFO batches, filters Stock Status & locations, sees Cloud adjustments banner, and views ledger modal', async ({
  page,
}) => {
  await page.clock.setFixedTime(new Date('2026-12-01T12:00:00Z'));
  const errors = await loginWithUserContext(page, {
    role: 'Admin',
    runtime_mode: 'Cloud',
    branch_scope: 'ALL',
  });
  const details: string[] = [];
  page.on('request', (request) => {
    const path = new URL(request.url()).pathname;
    if (/\/api\/v1\/products\/[a-f0-9-]{36}$/i.test(path)) details.push(path);
  });
  const row = (name: RegExp) => page.getByRole('row', { name });
  const cell = (name: string) => page.getByRole('cell', { name, exact: true });
  const tab = (name: string) => page.getByRole('tab', { name });

  await page.getByRole('link', { name: 'Inventory' }).click();
  await expect(
    page.getByRole('heading', { name: 'Inventory', level: 1 })
  ).toBeVisible();

  const augRow = row(/MED-AUG-1000/);
  await expect(augRow.getByText('400')).toBeVisible();
  await expect(augRow.getByText('350')).toBeVisible();
  expect(details).toHaveLength(0);
  await page
    .getByRole('button', {
      name: 'Toggle batch breakdown for Augmentin 1g Film-Coated Tablets',
    })
    .click();
  await expect(page.getByText('MEDCARE-LOT-EXP')).toBeVisible();
  await expect(
    row(/MEDCARE-LOT-EXP/).getByText('Expired', { exact: true })
  ).toBeVisible();
  await expect(page.getByText('MEDCARE-LOT-2602')).toBeVisible();
  await expect(page.getByText('MEDCARE-LOT-2601')).toBeVisible();

  await expect.poll(() => details.length).toBe(1);
  const statusFilter = page.getByLabel('Stock Status');
  await statusFilter.selectOption('EXPIRED');
  await expect(row(/MED-AUG-1000/)).toBeVisible();
  await expect(row(/MED-PAN-500/)).toBeHidden();
  await statusFilter.selectOption('');
  await expect(row(/MED-PAN-500/)).toBeVisible();

  const storageFilter = page.getByLabel('Storage location');
  await storageFilter.selectOption('11111111-9999-4111-8111-000000000003');
  await expect(row(/MED-AUG-1000/)).toBeVisible();
  await expect(row(/MED-PAN-500/)).toBeHidden();
  await storageFilter.selectOption('');
  await expect(row(/MED-PAN-500/)).toBeVisible();

  await tab('Stock Overview').click();
  await expect(page.getByText('Brain Telemetry — Unavailable')).toBeVisible();

  await expect(page.getByText('MEDCARE-LOT-EXP')).toBeVisible();
  expect(details).toHaveLength(1);
  await tab('Storage Locations').click();
  for (const code of ['MAIN-SELLABLE', 'QUAR-01', 'DMG-01']) {
    await expect(cell(code)).toBeVisible();
  }
  const sellableFilter = page.getByLabel('Sellable filter');
  await sellableFilter.selectOption('SELLABLE');
  await expect(cell('MAIN-SELLABLE')).toBeVisible();
  await expect(cell('QUAR-01')).toBeHidden();
  await sellableFilter.selectOption('NON_SELLABLE');
  await expect(cell('DMG-01')).toBeVisible();
  await expect(cell('MAIN-SELLABLE')).toBeHidden();
  await sellableFilter.selectOption('ALL');

  await page.getByRole('button', { name: 'Add Location' }).click();
  const dlg = page.getByRole('dialog', { name: 'Add storage location' });
  await dlg.getByLabel('Location code').fill('DMG-E2E-02');
  await dlg.getByLabel('Location name').fill('E2E Damaged Return Bay');
  await dlg.getByLabel('Location type').selectOption('DAMAGED');
  const sellSwitch = dlg.getByRole('switch', { name: 'Sellable location' });
  await expect(sellSwitch).toBeDisabled();
  await expect(sellSwitch).toHaveAttribute('aria-checked', 'false');
  await dlg.getByRole('button', { name: 'Create location' }).click();
  await expect(cell('DMG-E2E-02')).toBeVisible();
  await page.getByRole('switch', { name: 'Toggle DMG-E2E-02 active' }).click();
  await expect(cell('DMG-E2E-02')).toBeHidden();

  await tab('Stock Adjustments & Opening Balance').click();
  await expect(page.getByText('BranchLocal runtime required')).toBeVisible();
  await expect(
    page.getByText(
      'Stock adjustments & opening balances can only be posted on a BranchLocal node.'
    )
  ).toBeVisible();
  await expect(
    page
      .getByRole('main')
      .getByRole('button', { name: 'Switch to BranchLocal' })
  ).toBeVisible();

  await tab('Inventory Ledger History').click();
  await row(/TXN-2026-000001/)
    .getByRole('button', { name: 'View details' })
    .click();
  const detailModal = page.getByRole('dialog', { name: 'TXN-2026-000001' });
  await expect(detailModal.getByText('Immutable posted record')).toBeVisible();
  await expect(detailModal.getByText('MEDCARE-LOT-2601')).toBeVisible();
  await expect(
    detailModal.getByRole('button', { name: 'Reverse transaction' })
  ).toBeHidden();
  await detailModal.getByRole('button', { name: 'Close', exact: true }).click();
  expect(errors).toEqual([]);
});

test('Cashier on BranchLocal sees 3 tabs with read-only locations while write and ledger tabs remain hidden', async ({
  page,
}) => {
  const errors = await loginWithUserContext(page, {
    role: 'Cashier',
    runtime_mode: 'BranchLocal',
    branch_scope: 'ASSIGNED',
    branch_ids: [BRANCH_DT_ID],
  });
  await page.getByRole('link', { name: 'Inventory' }).click();
  for (const visible of [
    'Stock Overview',
    'Stock Balances & Batches',
    'Storage Locations',
  ]) {
    await expect(page.getByRole('tab', { name: visible })).toBeVisible();
  }
  for (const hidden of [
    'Stock Adjustments & Opening Balance',
    'Inventory Ledger History',
  ]) {
    await expect(page.getByRole('tab', { name: hidden })).toBeHidden();
  }
  await page.getByRole('tab', { name: 'Storage Locations' }).click();
  await expect(page.getByText('Read-only access')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Add Location' })).toBeHidden();
  expect(errors).toEqual([]);
});

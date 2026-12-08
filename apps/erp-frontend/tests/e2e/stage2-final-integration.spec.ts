import { expect, test } from '@playwright/test';
import {
  AUGMENTIN_BOX_UOM_ID,
  AUGMENTIN_NAME,
  loginStage2User,
} from './helpers/salesStage2.ts';

const S2_CLOUD = { stage: 2, runtime_mode: 'Cloud' } as const;
const S2_LOCAL = { stage: 2, runtime_mode: 'BranchLocal' } as const;
const PANADOL_NAME = 'Panadol Extra 500mg';
const PANADOL_BOX_UOM_ID = '11111111-7777-4111-8111-000000000002';
const PANADOL_GS1_CODE =
  '(01)06221001000026(17)280200(10)MEDCARE-PAN-01(21)SN-LEAP';

test.describe('Stage 2 Final Integration (Phases 5–6)', () => {
  test('@smoke Overview live KPI deep-link opens Inventory filtered to LOW_STOCK', async ({
    page,
  }) => {
    const errors = await loginStage2User(page, 'Admin', S2_CLOUD);

    await expect(
      page.getByRole('heading', { name: 'Overview', level: 1 })
    ).toBeVisible();
    await expect(
      page.getByRole('heading', { name: 'Stock Alerts' })
    ).toBeVisible();
    await expect(page.getByText('Awaiting connected data')).toHaveCount(0);

    await page.getByRole('link', { name: /Low Stock/ }).click();
    await expect(page).toHaveURL(/\/inventory\?stock_status=LOW_STOCK$/);
    await expect(
      page.getByRole('tab', { name: 'Stock Balances & Batches' })
    ).toHaveAttribute('aria-selected', 'true');
    await expect(page.getByLabel('Stock Status')).toHaveValue('LOW_STOCK');
    expect(errors).toEqual([]);
  });

  test('@smoke BranchLocal POS stages multi-select + GS1 barcode lookup with BOX defaults and commits via Add All to Order', async ({
    page,
  }) => {
    const errors = await loginStage2User(page, 'Cashier', S2_LOCAL);

    await page.getByRole('link', { name: 'Sales Orders' }).click();
    await page.getByRole('button', { name: 'New Draft' }).click();

    const searchInput = page.getByLabel('Search catalog');
    await searchInput.fill('Augmentin');
    const catalogList = page.getByRole('list', { name: 'Catalog products' });
    const augItem = catalogList
      .getByRole('listitem')
      .filter({ hasText: AUGMENTIN_NAME });
    await expect(augItem).toBeVisible();
    await augItem.getByRole('button', { name: 'Select' }).click();

    await expect(searchInput).toHaveValue('');
    const queue = page.getByRole('region', { name: 'Selected Drugs Queue' });
    await expect(queue).toBeVisible();
    await expect(
      queue.getByLabel(`Sellable unit for ${AUGMENTIN_NAME}`)
    ).toHaveValue(AUGMENTIN_BOX_UOM_ID);

    const resolveDone = page.waitForResponse(
      (res) =>
        res.url().includes('/api/v1/products/resolve-barcode') &&
        res.status() === 200
    );
    await searchInput.fill(PANADOL_GS1_CODE);
    await page.getByRole('button', { name: 'Search', exact: true }).click();
    await resolveDone;

    await expect(searchInput).toHaveValue('');
    const panadolStaged = queue
      .getByRole('listitem')
      .filter({ hasText: PANADOL_NAME });
    await expect(panadolStaged).toBeVisible();
    await expect(
      panadolStaged.getByText('GS1 · Lot MEDCARE-PAN-01 · Exp 2027-03-31')
    ).toBeVisible();
    await expect(
      panadolStaged.getByLabel(`Sellable unit for ${PANADOL_NAME}`)
    ).toHaveValue(PANADOL_BOX_UOM_ID);

    await queue.getByRole('button', { name: 'Add All to Order' }).click();
    await expect(queue).toBeHidden();
    await expect(
      page.getByRole('row', { name: new RegExp(`${AUGMENTIN_NAME}.*BOX`) })
    ).toBeVisible();
    await expect(
      page.getByRole('row', { name: new RegExp(`${PANADOL_NAME}.*BOX`) })
    ).toBeVisible();
    expect(errors).toEqual([]);
  });

  test('Cloud Create Product defaults to BOX preset and toggles sub-units hierarchy ON/OFF', async ({
    page,
  }) => {
    const errors = await loginStage2User(page, 'Admin', S2_CLOUD, '/products');

    await page.getByRole('button', { name: 'Add product' }).click();
    const dialog = page.getByRole('dialog', { name: 'Add product' });
    const subUnitsSwitch = dialog.getByRole('switch', {
      name: /Sold in smaller sub-units/,
    });

    await expect(dialog.getByLabel('Base UOM code')).toHaveValue('BOX');
    await expect(
      dialog.getByLabel('Display name', { exact: true })
    ).toHaveValue('Box');
    await expect(subUnitsSwitch).toHaveAttribute('aria-checked', 'false');
    await expect(dialog.getByText('Top-level box unit')).toBeHidden();

    await subUnitsSwitch.click();
    await expect(subUnitsSwitch).toHaveAttribute('aria-checked', 'true');
    await expect(dialog.getByLabel('Base UOM code')).toHaveValue('TAB');
    await expect(
      dialog.getByLabel('Display name', { exact: true })
    ).toHaveValue('Tablet');
    await expect(dialog.getByText('Top-level box unit')).toBeVisible();
    await expect(dialog.getByLabel('Box UOM code')).toHaveValue('BOX');
    await expect(dialog.getByLabel('Total base units per box')).toBeVisible();

    const stripSwitch = dialog.getByRole('switch', {
      name: 'Include middle strip unit?',
    });
    await stripSwitch.click();
    await expect(
      dialog.getByText('Middle strip unit', { exact: true })
    ).toBeVisible();
    await expect(dialog.getByLabel('Strip UOM code')).toHaveValue('STRIP');
    await expect(dialog.getByLabel('Base units per strip')).toBeVisible();

    await subUnitsSwitch.click();
    await expect(subUnitsSwitch).toHaveAttribute('aria-checked', 'false');
    await expect(dialog.getByLabel('Base UOM code')).toHaveValue('BOX');
    await expect(
      dialog.getByLabel('Display name', { exact: true })
    ).toHaveValue('Box');
    await expect(dialog.getByText('Top-level box unit')).toBeHidden();
    await expect(
      dialog.getByText('Middle strip unit', { exact: true })
    ).toBeHidden();
    expect(errors).toEqual([]);
  });
});

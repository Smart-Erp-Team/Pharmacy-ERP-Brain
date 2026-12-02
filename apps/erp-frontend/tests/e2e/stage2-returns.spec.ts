import { expect, test } from '@playwright/test';
import {
  SEEDED_INVOICE_DT_PAID_NO,
  loginStage2User,
} from './helpers/salesStage2.ts';

const BRANCH_LOCAL_S2 = { stage: 2, runtime_mode: 'BranchLocal' } as const;

test.describe('Stage 2 Sales Returns (Pharmacist on BranchLocal)', () => {
  test('@smoke Pharmacist creates partial RESTOCK + SCRAP return with cash refund and verifies movements and refund', async ({
    page,
  }) => {
    const errors = await loginStage2User(page, 'Pharmacist', BRANCH_LOCAL_S2);

    await page.getByRole('link', { name: 'Sales Invoices' }).click();
    await expect(
      page.getByRole('row', { name: new RegExp(SEEDED_INVOICE_DT_PAID_NO) })
    ).toBeVisible();
    await page
      .getByRole('link', { name: `View invoice ${SEEDED_INVOICE_DT_PAID_NO}` })
      .click();

    await expect(
      page.getByRole('heading', { name: SEEDED_INVOICE_DT_PAID_NO })
    ).toBeVisible();
    await page.getByRole('link', { name: 'Create Return' }).click();

    await expect(
      page.getByRole('heading', { name: 'Create Sales Return' })
    ).toBeVisible();
    await page.getByLabel('Reason code').fill('DAMAGED_AND_RESTOCK');

    const line1 = page.getByRole('group', { name: 'Return line 1' });
    await line1.getByLabel('Quantity (base units)').fill('7');
    await line1.getByLabel('Disposition').selectOption('RESTOCK');

    await page.getByRole('button', { name: 'Add return line' }).click();
    const line2 = page.getByRole('group', { name: 'Return line 2' });
    await line2.getByLabel('Quantity (base units)').fill('1');
    await line2.getByLabel('Disposition').selectOption('SCRAP');

    await page.getByRole('button', { name: 'Post sales return' }).click();
    await expect(page).toHaveURL(/\/sales-returns\/[^/]+$/);
    await expect(
      page.getByRole('heading', { name: /RET-MED-DT-/ })
    ).toBeVisible();

    await expect(page.getByText('Dual scrap ledger posting')).toBeVisible();
    await expect(
      page.getByRole('row', { name: /SALES_RETURN_IN/ })
    ).toBeVisible();
    await expect(page.getByRole('row', { name: /SCRAP_OUT/ })).toBeVisible();

    await expect(page.getByRole('row', { name: /CASH/ })).toBeVisible();
    await expect(page.getByText('No cash refund issued')).toBeHidden();
    expect(errors).toEqual([]);
  });

  test('Pharmacist posts partial QUARANTINE return with issue_cash_refund disabled and sees NOT_REFUNDED', async ({
    page,
  }) => {
    const errors = await loginStage2User(page, 'Pharmacist', BRANCH_LOCAL_S2);

    await page.getByRole('link', { name: 'Sales Invoices' }).click();
    await page
      .getByRole('link', { name: `View invoice ${SEEDED_INVOICE_DT_PAID_NO}` })
      .click();
    await page.getByRole('link', { name: 'Create Return' }).click();

    await page.getByLabel('Reason code').fill('SUSPECT_STORAGE');
    const refundSwitch = page.getByRole('switch', {
      name: 'Issue cash refund',
    });
    await refundSwitch.click();
    await expect(refundSwitch).toHaveAttribute('aria-checked', 'false');
    await expect(
      page.getByText('No cash refund will be issued', { exact: true })
    ).toBeVisible();

    const line1 = page.getByRole('group', { name: 'Return line 1' });
    await line1.getByLabel('Quantity (base units)').fill('14');
    await line1.getByLabel('Disposition').selectOption('QUARANTINE');

    await page.getByRole('button', { name: 'Post sales return' }).click();
    await expect(page).toHaveURL(/\/sales-returns\/[^/]+$/);

    await expect(page.getByRole('row', { name: /QUARANTINE/ })).toBeVisible();
    await expect(
      page.getByRole('row', { name: /SALES_RETURN_IN/ })
    ).toBeVisible();
    await expect(page.getByRole('row', { name: /SCRAP_OUT/ })).toHaveCount(0);
    await expect(page.getByText('No cash refund issued')).toBeVisible();
    await expect(page.getByText('NOT_REFUNDED').first()).toBeVisible();
    expect(errors).toEqual([]);
  });
});

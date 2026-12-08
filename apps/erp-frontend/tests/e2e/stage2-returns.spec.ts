import { expect, test } from '@playwright/test';
import {
  AUGMENTIN_BOX_UOM_ID,
  SEEDED_INVOICE_DT_PAID_NO,
  loginStage2User,
} from './helpers/salesStage2.ts';

const BRANCH_LOCAL_S2 = { stage: 2, runtime_mode: 'BranchLocal' } as const;

test.describe('Stage 2 Sales Returns (Pharmacist on BranchLocal)', () => {
  test('@smoke Pharmacist creates partial RESTOCK + SCRAP return with approver and cash refund', async ({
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

    await page.getByLabel('Return reason').selectOption('DAMAGED_PACKAGING');
    const approverInput = page.getByRole('combobox', {
      name: 'Approved by (optional)',
    });
    await approverInput.click();
    await page.getByRole('option', { name: /Omar Khaled/ }).click();

    const selectAll = page.getByRole('checkbox', { name: /Deselect all/i });
    await expect(selectAll).toBeChecked();

    const line1 = page.getByRole('group', { name: 'Return line 1' });
    await expect(line1.getByLabel('Return unit')).toHaveValue(
      AUGMENTIN_BOX_UOM_ID
    );
    await line1.getByLabel('Return quantity').fill('1');
    await line1.getByLabel('Disposition').selectOption('RESTOCK');

    const line2 = page.getByRole('group', { name: 'Return line 2' });
    await line2.getByLabel('Return quantity').fill('1');
    await line2.getByLabel('Disposition').selectOption('SCRAP');

    await page.getByRole('button', { name: 'Post sales return' }).click();
    await expect(page).toHaveURL(/\/sales-returns\/[^/]+$/);
    await expect(
      page.getByRole('heading', { name: /RET-MED-DT-/ })
    ).toBeVisible();

    await expect(page.getByText('Omar Khaled')).toBeVisible();
    await expect(page.getByText('Dual scrap ledger posting')).toBeVisible();
    await expect(
      page.getByRole('row', { name: /SALES_RETURN_IN/ })
    ).toBeVisible();
    await expect(page.getByRole('row', { name: /SCRAP_OUT/ })).toBeVisible();
    await expect(page.getByRole('row', { name: /CASH/ })).toBeVisible();
    await expect(page.getByText('No cash refund issued')).toBeHidden();
    expect(errors).toEqual([]);
  });

  test('Pharmacist posts QUARANTINE return without refund, then settles deferred cash refund', async ({
    page,
  }) => {
    const errors = await loginStage2User(page, 'Pharmacist', BRANCH_LOCAL_S2);

    await page.getByRole('link', { name: 'Sales Invoices' }).click();
    await page
      .getByRole('link', { name: `View invoice ${SEEDED_INVOICE_DT_PAID_NO}` })
      .click();
    await page.getByRole('link', { name: 'Create Return' }).click();

    await page.getByLabel('Return reason').selectOption('EXPIRY_CONCERN');
    const refundSwitch = page.getByRole('switch', {
      name: 'Issue cash refund',
    });
    await refundSwitch.click();
    await expect(refundSwitch).toHaveAttribute('aria-checked', 'false');
    await expect(
      page.getByText('No cash refund will be issued', { exact: true })
    ).toBeVisible();

    const line1 = page.getByRole('group', { name: 'Return line 1' });
    const line2 = page.getByRole('group', { name: 'Return line 2' });
    await line2.getByRole('checkbox').uncheck();
    await expect(line1.getByLabel('Return unit')).toHaveValue(
      AUGMENTIN_BOX_UOM_ID
    );
    await line1.getByLabel('Return quantity').fill('1');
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

    await page
      .getByRole('button', { name: 'Settle Cash Refund' })
      .first()
      .click();
    const settleDlg = page.getByRole('dialog', { name: 'Settle Cash Refund' });
    await settleDlg
      .getByLabel('Settlement note (optional)')
      .fill('Settled at counter');
    await settleDlg
      .getByRole('button', { name: 'Confirm Cash Refund' })
      .click();
    await expect(settleDlg).toBeHidden();
    await expect(page.getByText('REFUNDED').first()).toBeVisible();
    await expect(page.getByRole('row', { name: /CASH/ })).toBeVisible();
    await expect(page.getByText('No cash refund issued')).toBeHidden();
    expect(errors).toEqual([]);
  });
});

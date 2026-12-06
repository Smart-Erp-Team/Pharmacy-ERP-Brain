import { expect, test } from '@playwright/test';
import {
  AUGMENTIN_BOX_UOM_ID,
  AUGMENTIN_NAME,
  SEEDED_ORDER_DT_DRAFT_ID,
  addCatalogLineInPos,
  loginStage2User,
  mockTransientApiError,
  openCashCheckoutDialog,
  openSeededDraftOrder,
  trackCompleteIdempotencyKeys,
} from './helpers/salesStage2.ts';

const S2_LOCAL = { stage: 2, runtime_mode: 'BranchLocal' } as const;
const PAID_LABEL = 'Cash Tendered (Paid Amount)';
const COMPLETE_BTN = 'Complete Cash Checkout';
const PENDING_MSG = 'Pending checkout attempt detected';
const RECEIPT_PARTS = [
  /INV-MED-DT-/,
  '276.00 EGP',
  '300.00 EGP',
  '24.00 EGP',
  /TXN-2026-/,
] as const;

test.describe('Stage 2 POS Checkout (Cashier on BranchLocal)', () => {
  test('@smoke Cashier creates draft, completes full cash checkout, clears cart, and opens invoice', async ({
    page,
  }) => {
    const errors = await loginStage2User(page, 'Cashier', S2_LOCAL);
    const btn = (name: string) => page.getByRole('button', { name });
    const lnk = (name: string) => page.getByRole('link', { name });
    const hdg = (name: RegExp) => page.getByRole('heading', { name });

    await lnk('Sales Orders').click();
    await btn('New Draft').click();
    await addCatalogLineInPos(page, {
      searchTerm: 'Augmentin',
      productName: AUGMENTIN_NAME,
      uomId: AUGMENTIN_BOX_UOM_ID,
      quantity: '2',
    });
    await expect(page.getByRole('row', { name: AUGMENTIN_NAME })).toBeVisible();

    await btn('Save Draft').click();
    await expect(page).toHaveURL(/\/sales-orders\/[^/]+$/);
    await expect(hdg(/POS-MED-DT-/)).toBeVisible();

    const dlg = await openCashCheckoutDialog(page);
    await dlg.getByLabel(PAID_LABEL).fill('300');
    const preview = dlg.getByTestId('checkout-change-preview');
    await expect(preview).toContainText('Change Due (Preview)');
    await expect(preview).toContainText('24.00 EGP');

    await dlg.getByRole('button', { name: COMPLETE_BTN }).click();
    const receipt = page.getByTestId('checkout-receipt-view');
    await expect(receipt).toBeVisible();
    for (const part of RECEIPT_PARTS) {
      await expect(receipt).toContainText(part);
    }

    await dlg.getByRole('link', { name: 'View Invoice' }).click();
    await expect(page).toHaveURL(/\/sales-invoices\/[^/]+$/);
    await expect(hdg(/INV-MED-DT-/)).toBeVisible();

    await lnk('Sales Orders').click();
    await btn('New Draft').click();
    await expect(page.getByText('POS cart is empty')).toBeVisible();
    expect(errors).toEqual([]);
  });

  test('validates underpayment and decimals and surfaces 409 OUT_OF_STOCK preserving draft', async ({
    page,
  }) => {
    const errors = await loginStage2User(page, 'Cashier', S2_LOCAL);
    const btn = (name: string) => page.getByRole('button', { name });
    const checkoutBtn = btn('Proceed to Cash Checkout');

    await openSeededDraftOrder(page);
    const dlg = await openCashCheckoutDialog(page);
    const paidInput = dlg.getByLabel(PAID_LABEL);
    const submitBtn = dlg.getByRole('button', { name: COMPLETE_BTN });

    await paidInput.fill('200');
    await submitBtn.click();
    await expect(dlg.getByText(/must be at least 274\.80/i)).toBeVisible();

    await paidInput.fill('300.125');
    await submitBtn.click();
    await expect(dlg.getByText(/at most 2 decimal places/i)).toBeVisible();
    await dlg.getByRole('button', { name: 'Cancel' }).click();

    await page.getByLabel(`Quantity for ${AUGMENTIN_NAME}`).fill('100');
    await btn('Save Line Changes').click();
    await expect(checkoutBtn).toBeEnabled();

    const oosDlg = await openCashCheckoutDialog(page);
    await oosDlg.getByRole('button', { name: /Exact Amount/i }).click();
    await oosDlg.getByRole('button', { name: COMPLETE_BTN }).click();

    await expect(oosDlg).toBeHidden();
    await expect(
      page.getByText('Insufficient sellable stock', { exact: true })
    ).toBeVisible();
    const shortage = page.getByTestId('order-line-shortage-0');
    await expect(shortage).toContainText('MED-AUG-1000');
    await expect(checkoutBtn).toBeVisible();
    expect(errors).toEqual([]);
  });

  test('recovers interrupted checkout across refresh via Resume Cash Checkout without duplicate invoices', async ({
    page,
  }) => {
    const errors = await loginStage2User(page, 'Cashier', S2_LOCAL);
    const completePath = `/api/v1/sales-orders/${SEEDED_ORDER_DT_DRAFT_ID}/complete`;
    const seenKeys = trackCompleteIdempotencyKeys(page, completePath);

    await openSeededDraftOrder(page);
    await mockTransientApiError(page, {
      method: 'POST',
      path: completePath,
      status: 503,
      code: 'INTERNAL_SERVER_ERROR',
      message: 'Transient gateway interruption during checkout.',
    });

    const firstDlg = await openCashCheckoutDialog(page);
    await firstDlg.getByLabel(PAID_LABEL).fill('300');
    await firstDlg.getByRole('button', { name: COMPLETE_BTN }).click();
    await expect(firstDlg.getByText(PENDING_MSG)).toBeVisible();

    await page.reload();
    await expect(page.getByText(PENDING_MSG)).toBeVisible();
    const retryDlg = await openCashCheckoutDialog(page, 'Resume Cash Checkout');
    await expect(retryDlg.getByLabel(PAID_LABEL)).toHaveValue('300.00');
    await retryDlg.getByRole('button', { name: COMPLETE_BTN }).click();

    const receipt = page.getByTestId('checkout-receipt-view');
    await expect(receipt).toContainText('25.20 EGP');
    expect(seenKeys).toEqual([seenKeys[0], seenKeys[0]]);
    expect(seenKeys[0]).toBeTruthy();

    await retryDlg.getByRole('link', { name: 'View Invoice' }).click();
    const heading = page.getByRole('heading', { name: /INV-MED-DT-/ });
    const invoiceNo = (await heading.textContent())?.trim() ?? '';
    await page.getByRole('link', { name: 'Sales Invoices' }).click();
    await expect(page.getByRole('row', { name: invoiceNo })).toHaveCount(1);
    expect(errors).toEqual([]);
  });
});

import { expect } from '@playwright/test';
import { isPlainRecord } from '../../src/lib/api/normalizers.ts';
import { BRANCH_DT_ID } from './helpers/authContext.ts';
import { test } from './helpers/checkoutMock.ts';
import { submitLoginForm } from './helpers/session.ts';
import {
  SEEDED_ORDER_DT_DRAFT_ID,
  SEEDED_ORDER_DT_DRAFT_NO,
  STAGE2_USERS,
  openCashCheckoutDialog,
  trackCompleteIdempotencyKeys,
} from './helpers/salesStage2.ts';

function totalCount(page: unknown) {
  if (!isPlainRecord(page) || typeof page.total_count !== 'number') {
    throw new Error('Expected a paged mock response');
  }
  return page.total_count;
}

test('replays a committed cash payment after a lost receipt and a browser reload', async ({
  page,
  checkoutMock,
}) => {
  test.slow();
  const { origin, read, receipts } = checkoutMock;
  await page.goto(origin + '/login');
  await submitLoginForm(page, { username: STAGE2_USERS.Cashier });
  await expect(page.getByRole('button', { name: 'Logout' })).toBeVisible();
  await page.goto(origin + '/sales-orders/' + SEEDED_ORDER_DT_DRAFT_ID);
  await expect(
    page.getByRole('heading', { name: SEEDED_ORDER_DT_DRAFT_NO })
  ).toBeVisible();
  const keys = trackCompleteIdempotencyKeys(
    page,
    '/api/v1/sales-orders/' + SEEDED_ORDER_DT_DRAFT_ID + '/complete'
  );
  const branch = '?branch_id=' + BRANCH_DT_ID;
  const invoices = '/sales-invoices' + branch;
  const balances = '/inventory/balances' + branch;
  const issues = '/inventory/transactions' + branch + '&type=SALE_ISSUE';
  const invoicesBefore = totalCount(await read(invoices));
  const issuesBefore = totalCount(await read(issues));
  const stockBefore = await read(balances);

  const first = await openCashCheckoutDialog(page);
  await first.getByLabel('Cash Tendered (Paid Amount)').fill('300');
  await first.getByLabel(/Payment Note/).fill('Original note');
  await first.getByRole('button', { name: 'Complete Cash Checkout' }).click();
  await expect(
    first.getByText('Pending checkout attempt detected')
  ).toBeVisible();
  expect(receipts).toHaveLength(1);
  const [committed] = receipts;
  expect(totalCount(await read(invoices))).toBe(invoicesBefore + 1);
  const issuedLedger = await read(issues);
  expect(totalCount(issuedLedger)).toBe(issuesBefore + 1);
  expect(issuedLedger).toMatchObject({
    items: expect.arrayContaining([
      expect.objectContaining({ inventory_txn_id: committed.inventory_txn_id }),
    ]),
  });
  const postedStock = await read(balances);
  expect(postedStock).not.toEqual(stockBefore);
  const invoicePath = '/sales-invoices/' + committed.invoice_id;
  const paidInvoice = await read(invoicePath);
  expect(paidInvoice).toMatchObject({
    payments: [
      expect.objectContaining({ payment_id: committed.payment.payment_id }),
    ],
  });

  await page.reload();
  const retry = await openCashCheckoutDialog(page, 'Resume Cash Checkout');
  await expect(retry.getByLabel('Cash Tendered (Paid Amount)')).toHaveValue(
    '300.00'
  );
  const note = retry.getByLabel(/Payment Note/);
  await expect(note).toHaveValue('Original note');
  await retry.getByRole('button', { name: 'EGP 280.00' }).click();
  await note.fill('Changed');
  await retry.getByRole('button', { name: 'Complete Cash Checkout' }).click();
  await expect(retry.getByText('Pending payment changed')).toBeVisible();
  expect(keys).toHaveLength(1);
  await retry.getByRole('button', { name: /Restore Pending Amount/ }).click();
  await expect(note).toHaveValue('Original note');
  await expect(retry.getByLabel(/Cash Tendered/)).toHaveValue('300.00');
  await retry.getByRole('button', { name: 'Complete Cash Checkout' }).click();
  await expect(page.getByTestId('checkout-receipt-view')).toContainText(
    committed.invoice_no
  );
  expect(keys).toHaveLength(2);
  expect(keys[0]).toBeTruthy();
  expect(keys[1]).toBe(keys[0]);
  expect(receipts).toEqual([committed, committed]);
  expect(totalCount(await read(invoices))).toBe(invoicesBefore + 1);
  expect(await read(invoicePath)).toEqual(paidInvoice);
  expect(await read(issues)).toEqual(issuedLedger);
  expect(await read(balances)).toEqual(postedStock);
  await retry.getByRole('link', { name: 'View Invoice' }).click();
  await expect(
    page.getByRole('heading', { name: committed.invoice_no })
  ).toBeVisible();
});

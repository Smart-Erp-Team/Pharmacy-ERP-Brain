import { expect, test, type Page } from '@playwright/test';
import {
  AUGMENTIN_NAME,
  loginStage2User,
  openSeededDraftOrder,
  SEEDED_ORDER_DT_DRAFT_NO,
} from './helpers/salesStage2.ts';

const local = { stage: 2, runtime_mode: 'BranchLocal' } as const;

async function checkPrintLayout(
  page: Page,
  name: string,
  title: string,
  total: string
) {
  const print = page.getByRole('button', { name: 'Print ' + name });
  await expect(print).toBeVisible();
  await page.emulateMedia({ media: 'print' });
  try {
    const doc = page.locator('.sales-document');
    await expect(
      doc.getByRole('heading', { name: title, exact: true })
    ).toBeVisible();
    await expect(
      doc.getByText(AUGMENTIN_NAME, { exact: true }).first()
    ).toBeVisible();
    await expect(doc.getByText(total, { exact: true }).first()).toBeVisible();
    await expect(
      page.locator('aside:visible, button:visible, .no-print:visible')
    ).toHaveCount(0);
    if (name === 'Receipt') {
      await expect(page.locator('h1')).toBeHidden();
      await expect(doc.getByText(SEEDED_ORDER_DT_DRAFT_NO)).toBeVisible();
      await expect(doc.getByText('Tax EGP 16.80')).toBeVisible();
      await expect(doc.getByRole('listitem')).toHaveCount(2);
    }
    await page.setViewportSize({ width: 302, height: 900 });
    await expect
      .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
      .toBeLessThanOrEqual(302);
    if (name !== 'Receipt') {
      const cell = doc.locator('tbody td').first();
      await expect(cell).toHaveAttribute('data-print-label', 'Product');
      expect(
        await cell.evaluate(
          (node) => getComputedStyle(node, '::before').content
        )
      ).toContain('Product');
    }
  } finally {
    await page.emulateMedia({ media: 'screen' });
    await page.setViewportSize({ width: 1280, height: 800 });
  }
  await expect(print).toBeVisible();
}

test('F2 focuses cash, suggestions preview change and Enter settles the exact amount before receipt and invoice printing', async ({
  page,
}) => {
  const errors = await loginStage2User(page, 'Cashier', local);
  await openSeededDraftOrder(page);
  await page.keyboard.press('F2');
  const dialog = page.getByRole('dialog', { name: 'Cash Checkout' });
  const paid = dialog.getByLabel('Cash Tendered (Paid Amount)');
  await expect(paid).toBeFocused();
  await dialog.getByRole('button', { name: 'EGP 280.00' }).click();
  await expect(dialog.getByTestId('checkout-change-preview')).toContainText(
    'EGP 5.20'
  );
  await dialog.getByRole('button', { name: /Exact Amount/ }).click();
  await expect(paid).toHaveValue('274.80');
  await paid.press('Enter');
  const receipt = page.getByTestId('checkout-receipt-view');
  await expect(
    receipt.getByRole('heading', { name: 'Sales Receipt' })
  ).toBeFocused();
  await expect(receipt.getByText('EGP 0.00')).toBeVisible();
  const number = await receipt.getByText(/^INV-MED-DT-/).innerText();
  await checkPrintLayout(page, 'Receipt', 'Sales Receipt', 'EGP 274.80');
  await dialog.getByRole('link', { name: 'View Invoice' }).click();
  await checkPrintLayout(page, 'Invoice', number, 'EGP 274.80');
  expect(errors).toEqual([]);
});

test('a historical return prints its reference, lines and total without navigation', async ({
  page,
}) => {
  const errors = await loginStage2User(
    page,
    'Pharmacist',
    local,
    '/sales-returns'
  );
  const number = 'RET-MED-DT-0001';
  await page.getByRole('link', { name: number, exact: true }).click();
  await checkPrintLayout(page, 'Return', number, '138.00');
  expect(errors).toEqual([]);
});

test('a cashier can cancel a draft using a trimmed custom reason only', async ({
  page,
}) => {
  const errors = await loginStage2User(page, 'Cashier', local);
  await openSeededDraftOrder(page);
  await page.getByRole('button', { name: 'Cancel Draft' }).click();
  const dialog = page.getByRole('dialog');
  await dialog
    .getByLabel('Cancellation reason (optional)')
    .selectOption('OTHER');
  const input = dialog.getByLabel('Specify cancellation reason');
  await input.fill('   ');
  const confirm = dialog.getByRole('button', { name: 'Confirm Cancellation' });
  await confirm.click();
  await expect(
    dialog.getByText('Please enter a cancellation reason.')
  ).toBeVisible();
  await input.fill('  Wrong branch  ');
  const request = page.waitForRequest(
    (req) => req.method() === 'POST' && req.url().endsWith('/cancel')
  );
  await confirm.click();
  expect((await request).postDataJSON()).toEqual({ reason: 'Wrong branch' });
  await expect(dialog).toBeHidden();
  await expect(
    page.getByText('Cancelled', { exact: true }).first()
  ).toBeVisible();
  expect(errors).toEqual([]);
});

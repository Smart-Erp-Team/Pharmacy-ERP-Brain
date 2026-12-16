import { expect, test } from '@playwright/test';
import { loginStage2User } from './helpers/salesStage2.ts';

test('BranchLocal loads Inter from the application origin', async ({
  page,
}) => {
  await page.addInitScript(() =>
    localStorage.setItem('erp_active_node', 'branchLocal')
  );
  const fonts: string[] = [];
  page.on('request', (request) => {
    if (request.resourceType() === 'font') fonts.push(request.url());
  });
  const errors = await loginStage2User(page, 'Cashier', {
    stage: 3,
    runtime_mode: 'BranchLocal',
  });
  const family = await page.evaluate(async () => {
    await document.fonts.ready;
    const matches = await document.fonts.load(
      '600 13px "Inter Variable"',
      'ForgeERP'
    );
    return {
      count: matches.length,
      body: getComputedStyle(document.body).fontFamily,
    };
  });
  expect(family.body).toContain('Inter Variable');
  expect(family.count).toBeGreaterThan(0);
  expect(fonts.length).toBeGreaterThan(0);
  for (const url of fonts)
    expect(new URL(url).origin).toBe(new URL(page.url()).origin);
  expect(errors).toEqual([]);
});

test('catalog actions, search and details remain accessible across desktop sizes', async ({
  page,
}) => {
  const errors = await loginStage2User(page, 'Admin', {
    stage: 3,
    runtime_mode: 'Cloud',
  });
  await page.getByRole('link', { name: 'Products', exact: true }).click();
  await expect(page).toHaveTitle('Products · ForgeERP');
  const search = page.getByLabel('Search products');
  const row = page.getByRole('row', { name: /MED-AUG-1000/ });
  const edit = row.getByRole('button', { name: 'Edit' });
  const view = row.getByRole('button', { name: 'View' });
  for (const width of [1180, 1250, 1600]) {
    await page.setViewportSize({ width, height: 900 });
    // The table scrolls inside its card at narrow desktop widths.
    await edit.scrollIntoViewIfNeeded();
    await expect(view).toBeInViewport({ ratio: 1 });
    await expect(edit).toBeInViewport({ ratio: 1 });
    const viewRect = await view.boundingBox();
    const editRect = await edit.boundingBox();
    expect(viewRect?.y).toEqual(editRect?.y);
    expect(
      await search.evaluate((element) => element.clientWidth)
    ).toBeGreaterThan(200);
    const metrics = await page.evaluate(() => ({
      width: document.documentElement.scrollWidth,
      padding: getComputedStyle(document.getElementsByTagName('main')[0])
        .paddingInlineStart,
      size: getComputedStyle(document.documentElement)
        .getPropertyValue('--text-metric')
        .trim(),
    }));
    expect(metrics).toEqual({
      width,
      padding: width <= 1250 ? '22px' : '32px',
      size: width <= 1250 ? '20px' : '23px',
    });
  }
  await page.keyboard.press('/');
  await expect(search).toBeFocused();
  await search.fill('MED-AUG');
  await page.getByRole('button', { name: 'Clear search', exact: true }).click();
  await expect(search).toHaveValue('');
  await expect(search).toBeFocused();
  await view.click();
  await expect(page).toHaveTitle('Product Details · ForgeERP');
  await expect(page.getByRole('button', { name: 'Copy SKU' })).toBeVisible();
  await page.getByRole('button', { name: 'Back to products' }).click();
  await expect(page).toHaveTitle('Products · ForgeERP');
  expect(errors).toEqual([]);
});
test('keyboard toggles password visibility without submitting or changing the password', async ({
  page,
}) => {
  await page.goto('/login');
  const field = page.getByLabel('Password', { exact: true });
  await field.fill('example-value');
  await field.press('Tab');
  const show = page.getByRole('button', { name: 'Show password' });
  await expect(show).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(field).toHaveAttribute('type', 'text');
  await page.keyboard.press('Space');
  await expect(field).toHaveAttribute('type', 'password');
  await expect(field).toHaveValue('example-value');
  await expect(page).toHaveTitle('Sign in · ForgeERP');
});

test('keyboard moves between inventory tabs without activating a tab until Enter', async ({
  page,
}) => {
  const errors = await loginStage2User(page, 'Admin', {
    stage: 3,
    runtime_mode: 'Cloud',
  });
  await page.getByRole('link', { name: 'Inventory', exact: true }).click();
  const first = page.getByRole('tab', { name: 'Stock Overview' });
  const last = page.getByRole('tab', { name: 'Inventory Ledger History' });
  await first.click();
  await page.keyboard.press('ArrowLeft');
  await expect(last).toBeFocused();
  await expect(first).toHaveAttribute('aria-selected', 'true');
  await page.keyboard.press('Enter');
  await expect(last).toHaveAttribute('aria-selected', 'true');
  const details = page
    .getByRole('row', { name: /TXN-2026-000001/ })
    .getByRole('button', { name: 'View details' });
  await details.click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toHaveCSS('max-width', '896px');
  await page.keyboard.press('Escape');
  await expect(details).toBeFocused();
  expect(errors).toEqual([]);
});

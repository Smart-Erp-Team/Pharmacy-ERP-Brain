import { expect, test } from '@playwright/test';
import { BRANCH_DT_ID, mockAuthMe } from './helpers/authContext.ts';
import { mockApiError, mockApiResponse } from './helpers/mswBridge.ts';
import {
  submitLoginForm,
  trackUncaughtErrors,
  waitForMswReady,
} from './helpers/session.ts';

const PROHIBITED = [
  '/api/v1/auth/me',
  '/api/v1/dashboard/overview',
  '/api/v1/branches',
  '/api/v1/local-node/status',
];
const HERO = 'Run every pharmacy branch smoothly — online or offline.';
const ENROLLED = {
  runtime_mode: 'BranchLocal',
  is_enrolled: true,
  organization_id: '11111111-1111-4111-8111-111111111101',
  branch_id: BRANCH_DT_ID,
  branch_code: 'MED-DT',
  branch_name: 'MedCare - Downtown Flagship',
  cloud_base_url: 'http://localhost:5001',
  last_bootstrap_at: '2026-12-07T18:00:00+00:00',
  pending_outbox_count: 0,
};

test.describe('@smoke Wave 10 Public Landing & Auth Entry Flow', () => {
  test('renders Cloud landing with zero prohibited calls, modal, anchors, and responsive viewports', async ({
    page,
  }) => {
    const errors = trackUncaughtErrors(page);
    const hits: string[] = [];
    page.on('request', (req) => {
      const p = new URL(req.url()).pathname;
      if (PROHIBITED.some((s) => p.endsWith(s))) hits.push(p);
    });

    await page.goto('/');
    const h1 = page.getByRole('heading', { level: 1, name: HERO });
    await expect(h1).toBeVisible();
    await expect(page).toHaveTitle('Pharmacy Operations · ForgeERP');
    await expect(
      page.getByRole('navigation', { name: 'Workspace navigation' })
    ).toHaveCount(0);

    await page.reload();
    await expect(h1).toBeVisible();

    const primaryNav = page.getByRole('navigation', { name: 'Primary' });
    for (const [label, id] of [
      ['Getting Started', 'getting-started'],
      ['Product Tour', 'tour'],
      ['Capabilities', 'capabilities'],
      ['Offline POS', 'offline-pos'],
      ['AI Readiness', 'ai-readiness'],
    ] as const) {
      await primaryNav.getByRole('link', { name: label }).click();
      await expect(page).toHaveURL(new RegExp(`#${id}$`));
      await expect(page.locator(`#${id}`)).toBeVisible();
    }

    await page.getByRole('tab', { name: 'Branch PC (Offline POS)' }).click();
    await expect(
      page.getByRole('heading', {
        name: 'Connect a branch counter computer to sell offline',
      })
    ).toBeVisible();

    await page.getByRole('tab', { name: 'FEFO Inventory' }).click();
    const enlargeBtn = page.getByRole('button', {
      name: 'Click to enlarge FEFO Inventory screenshot',
    });
    const tourImg = enlargeBtn.getByRole('img');
    await expect(tourImg).toBeVisible();
    expect(
      await tourImg.evaluate((el) => (el as HTMLImageElement).naturalWidth > 0)
    ).toBe(true);
    await enlargeBtn.click();
    const lightbox = page.getByRole('dialog', {
      name: 'Sell the earliest-expiring batch first with zero guesswork',
    });
    await expect(lightbox).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(lightbox).toHaveCount(0);
    await expect(enlargeBtn).toBeFocused();

    const trigger = page.getByRole('button', {
      name: 'Get Started / New Organization',
    });
    await trigger.click();
    const dialog = page.getByRole('dialog', {
      name: 'Get Started with ForgeERP',
    });
    await expect(dialog).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(dialog).toHaveCount(0);
    await expect(trigger).toBeFocused();

    for (const width of [375, 768, 1280, 1440]) {
      await page.setViewportSize({ width, height: 800 });
      const overflowInfo = await page.evaluate(() => ({
        overflow: document.documentElement.scrollWidth > window.innerWidth,
        scrollWidth: document.documentElement.scrollWidth,
        innerWidth: window.innerWidth,
      }));
      expect(
        overflowInfo,
        `Horizontal overflow detected at ${width}px`
      ).toEqual({
        overflow: false,
        scrollWidth: overflowInfo.scrollWidth,
        innerWidth: overflowInfo.innerWidth,
      });
    }

    await page.setViewportSize({ width: 1280, height: 800 });
    await page
      .getByRole('link', { name: 'Sign in', exact: true })
      .first()
      .click();
    await expect(page).toHaveURL(/\/login$/);
    await page.getByRole('link', { name: 'Back to home' }).click();
    await expect(page).toHaveURL(/\/$/);
    await expect(h1).toBeVisible();
    expect(hits).toEqual([]);
    expect(errors).toEqual([]);
  });

  test('preserves protected deep link across login and shows Dashboard at / when signed in', async ({
    page,
  }) => {
    const errors = trackUncaughtErrors(page);
    await mockAuthMe(page);

    await page.goto('/inventory?stock_status=LOW_STOCK#alerts');
    await expect(page).toHaveURL(/\/login$/);
    await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
    await waitForMswReady(page);

    await submitLoginForm(page);
    await expect(page).toHaveURL(/\/inventory\?stock_status=LOW_STOCK#alerts$/);
    await expect(page.getByRole('heading', { name: 'Inventory' })).toBeVisible({
      timeout: 15_000,
    });

    await page.goto('/');
    await expect(page.getByRole('heading', { name: 'Overview' })).toBeVisible();
    await expect(page).toHaveTitle('Overview · ForgeERP');
    await expect(
      page.getByText('Multi-Branch Pharmacy ERP · Cloud + Offline POS')
    ).toHaveCount(0);
    expect(errors).toEqual([]);
  });

  test('activates BranchLocal from Cloud landing and bypasses landing on BranchLocal', async ({
    page,
  }) => {
    const errors = trackUncaughtErrors(page);
    await page.goto('/');
    await waitForMswReady(page);
    await page.getByRole('button', { name: 'Activate Terminal' }).click();
    await expect(page).toHaveURL(/\/activate-branch$/);
    await expect(
      page.getByRole('heading', { name: 'Activate Branch Terminal' })
    ).toBeVisible();

    await mockApiResponse(page, {
      method: 'GET',
      path: '/api/v1/local-node/status',
      status: 200,
      body: ENROLLED,
    });
    await page.goto('/');
    await expect(page).toHaveURL(/\/login$/);
    await expect(page.getByRole('link', { name: 'Back to home' })).toHaveCount(
      0
    );

    await mockApiError(page, {
      method: 'GET',
      path: '/api/v1/local-node/status',
      status: 503,
      code: 'INTERNAL_SERVER_ERROR',
      message: 'BranchLocal unreachable',
    });
    await page.goto('/');
    await expect(
      page.getByText('Cannot reach BranchLocal service')
    ).toBeVisible();
    await expect(
      page.getByRole('button', { name: 'Switch to Cloud Hub' })
    ).toBeVisible();
    expect(errors).toEqual([]);
  });
});

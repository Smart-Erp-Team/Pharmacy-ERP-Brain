import { expect, test } from '@playwright/test';
import { currentUserFixture, mockAuthMe } from './helpers/authContext.ts';
import { mockApiError, mockApiResponse } from './helpers/mswBridge.ts';
import {
  loginAsWorkspaceUser,
  submitLoginForm,
  trackUncaughtErrors,
  waitForMswReady,
} from './helpers/session.ts';

const expiredMessage = 'Your session has expired. Please sign in again.';

test('@smoke attempts refresh on 401 and redirects to login with expiry notice when refresh fails', async ({
  page,
}) => {
  const pageErrors = trackUncaughtErrors(page);
  await mockAuthMe(page);
  await loginAsWorkspaceUser(page);

  await mockApiError(page, {
    method: 'GET',
    path: '/api/v1/branches',
    status: 401,
    code: 'UNAUTHORIZED',
    message: 'Access token expired.',
    traceId: 'e2e-trace-401-branches',
  });
  await mockApiError(page, {
    method: 'POST',
    path: '/api/v1/auth/refresh',
    status: 401,
    code: 'UNAUTHORIZED',
    message: 'Refresh token is invalid or has already been consumed.',
    traceId: 'e2e-trace-401-refresh',
  });

  const refreshSeen = page.waitForResponse(
    (res) => res.url().includes('/api/v1/auth/refresh') && res.status() === 401
  );
  await page.getByRole('link', { name: 'Branches' }).click();
  await refreshSeen;

  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  await expect(page.getByText(expiredMessage)).toBeVisible();
  expect(pageErrors).toEqual([]);
});

test('retries the first session hydration without sending credentials again', async ({
  page,
}) => {
  await page.setViewportSize({ width: 360, height: 780 });
  await mockApiError(page, {
    method: 'GET',
    path: '/api/v1/auth/me',
    status: 503,
    code: 'INTERNAL_SERVER_ERROR',
    message: 'Temporarily offline ' + 'x'.repeat(83),
    traceId: 'trace-retry-503',
  });
  let logins = 0;
  page.on('request', (req) => {
    if (
      req.method() === 'POST' &&
      new URL(req.url()).pathname.endsWith('/auth/login')
    )
      logins++;
  });
  await page.goto('/products');
  await waitForMswReady(page);
  await submitLoginForm(page);
  await expect(page.getByRole('button', { name: 'Retry' })).toBeVisible();
  await expect(page.getByText('Temporarily offline')).toHaveCount(1);
  await expect(page.getByText('Support ref: trace-retry-503')).toBeVisible();
  expect(
    await page.evaluate(() => document.body.scrollWidth <= window.innerWidth)
  ).toBe(true);
  await expect(page.getByRole('heading', { name: 'Products' })).toBeHidden();
  await mockApiResponse(page, {
    method: 'GET',
    path: '/api/v1/auth/me',
    status: 200,
    body: currentUserFixture,
  });
  await page.getByRole('button', { name: 'Retry' }).click();
  await expect(page.getByRole('heading', { name: 'Products' })).toBeVisible();
  await expect(page.getByText(/Support ref:/)).toHaveCount(0);
  expect(logins).toBe(1);
});

test('copies the full server reference from a single short login notification', async ({
  page,
}) => {
  const traceId = '00-e60b3f410123456789abcdef01234567-1234567890abcdef-01';
  const errors = trackUncaughtErrors(page);
  await mockApiError(page, {
    method: 'POST',
    path: '/api/v1/auth/login',
    status: 500,
    code: 'INTERNAL_SERVER_ERROR',
    message: 'Login service unavailable.',
    traceId,
  });
  await page.goto('/login');
  await waitForMswReady(page);
  // Capture the browser's copy request without overwriting the system clipboard.
  await page.evaluate(() => {
    Object.defineProperty(navigator, 'clipboard', {
      value: {
        writeText: async (value: string) => {
          document.body.dataset.copied = value;
        },
      },
    });
  });
  await submitLoginForm(page);
  await expect(page.getByText('Login service unavailable.')).toHaveCount(1);
  await expect(page.getByText('Support ref: e60b3f41')).toBeVisible();
  await expect(page.getByText(traceId)).toHaveCount(0);
  await page.getByRole('button', { name: 'Copy ref' }).click();
  await expect(page.locator('body')).toHaveAttribute('data-copied', traceId);
  expect(errors).toEqual([]);
});

test('expires failed initial hydration once without blaming accepted credentials', async ({
  page,
}) => {
  for (const [method, path] of [
    ['GET', '/api/v1/auth/me'],
    ['POST', '/api/v1/auth/refresh'],
  ] satisfies ['GET' | 'POST', string][]) {
    await mockApiError(page, {
      method,
      path,
      status: 401,
      code: 'UNAUTHORIZED',
      message: 'Expired.',
      traceId: 'trace-expired',
    });
  }
  await page.goto('/login');
  await waitForMswReady(page);
  await submitLoginForm(page);
  await expect(page.getByText(expiredMessage)).toBeVisible();
  await expect(page.locator('[data-sonner-toast]')).toHaveCount(1);
  const incorrect =
    /Invalid organization code|Update your credentials|Support ref:/;
  await expect(page.getByText(incorrect)).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Sign in' })).toBeEnabled();
});

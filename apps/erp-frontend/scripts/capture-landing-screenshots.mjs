/**
 * Repeatable Playwright capture script for Task 12 Landing Page screenshots.
 *
 * Launches a local Vite dev server with MSW Stage 2 enabled, captures 6 crisp
 * 16:10 views (1440x900 desktop viewport resized cleanly to 1280x800 WebP,
 * target ~45-110 KB) with realistic seeded pharmacy data under
 * `src/assets/landing/`.
 *
 * Usage:
 *   node scripts/capture-landing-screenshots.mjs
 */

import { spawn, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, statSync } from 'node:fs';
import path from 'node:path';
import process from 'node:process';
import { chromium } from '@playwright/test';

const APP_ROOT = path.resolve(import.meta.dirname, '..');
const OUT_DIR = path.join(APP_ROOT, 'src', 'assets', 'landing');
const TMP_DIR = path.join(APP_ROOT, 'node_modules', '.cache', 'landing-shots');
const PORT = 5176;
const BASE_URL = `http://127.0.0.1:${PORT}`;
// Exact 16:10 ratio so tables fit comfortably without clipping before 1280x800 export.
const VIEWPORT = { width: 1440, height: 900 };

async function waitForServer(url, timeoutMs = 45_000) {
  const start = Date.now();
  while (Date.now() - start < timeoutMs) {
    try {
      const res = await fetch(url);
      if (res.ok) return;
    } catch {
      // Server still booting.
    }
    await new Promise((r) => setTimeout(r, 400));
  }
  throw new Error(`Timed out waiting for Vite server at ${url}`);
}

function stopServer(child) {
  if (!child || !child.pid) return;
  if (process.platform === 'win32') {
    spawnSync('taskkill', ['/pid', String(child.pid), '/T', '/F'], {
      stdio: 'ignore',
    });
  } else {
    child.kill('SIGTERM');
  }
}

async function launchBrowser() {
  try {
    return await chromium.launch({ headless: true });
  } catch {
    return await chromium.launch({ channel: 'chrome', headless: true });
  }
}

async function waitForMsw(page) {
  await page.waitForFunction(async () => {
    if (!('serviceWorker' in navigator)) return false;
    const reg = await navigator.serviceWorker.getRegistration();
    return Boolean(reg?.active);
  });
}

async function configureMockContext(
  page,
  { node, isEnrolled, pendingOutboxCount = 0 }
) {
  const runtimeMode = node === 'branchLocal' ? 'BranchLocal' : 'Cloud';
  await page.addInitScript(
    ({ targetNode, targetRuntime, enrolled, pending }) => {
      // Let browserDevSeed populate realistic pharmacy records.
      Object.defineProperty(navigator, 'webdriver', { get: () => false });
      window.sessionStorage.setItem('erp_active_node', targetNode);
      window.localStorage.setItem('erp_active_node', targetNode);
      window.sessionStorage.setItem(
        'erp.msw.capabilities',
        JSON.stringify({ stage: 2, runtime_mode: targetRuntime })
      );
      window.__ERP_E2E_MOCKS__ = {
        responses: [
          {
            method: 'GET',
            path: '/api/v1/local-node/status',
            status: 200,
            body: {
              runtime_mode: 'BranchLocal',
              is_enrolled: enrolled,
              organization_id: '11111111-1111-4111-8111-111111111101',
              branch_id: '11111111-2222-4111-8111-000000000001',
              branch_code: 'MED-DT',
              branch_name: 'MedCare - Downtown Flagship',
              cloud_base_url: 'http://localhost:5001',
              last_bootstrap_at: enrolled ? '2026-12-22T09:30:00+00:00' : null,
              pending_outbox_count: pending,
            },
          },
        ],
        gates: {},
      };
    },
    {
      targetNode: node,
      targetRuntime: runtimeMode,
      enrolled: isEnrolled,
      pending: pendingOutboxCount,
    }
  );
}

async function dismissToasts(page) {
  await page.evaluate(() => {
    const id = 'capture-hide-toasts';
    if (!document.getElementById(id)) {
      const style = document.createElement('style');
      style.id = id;
      style.textContent =
        '[data-sonner-toaster], [data-sonner-toast] { display: none !important; }';
      document.head.appendChild(style);
    }
  });
}

async function login(page, username, password) {
  await page.goto(`${BASE_URL}/login`, { waitUntil: 'domcontentloaded' });
  await waitForMsw(page);
  await page.getByLabel('Organization code').fill('MEDCARE');
  await page.getByLabel('Username').fill(username);
  await page.getByLabel('Password', { exact: true }).fill(password);
  await page.getByRole('button', { name: /sign in/i }).click();
  await page
    .getByRole('button', { name: 'Logout' })
    .waitFor({ state: 'visible', timeout: 20_000 });
}

async function settle(page, extraMs = 700) {
  await page.evaluate(() => document.fonts.ready);
  await page.waitForTimeout(extraMs);
}

function encodeWebpWithPillow(pngPath, webpPath) {
  const py = `
import os, sys
from PIL import Image
src, dst = sys.argv[1], sys.argv[2]
im = Image.open(src).convert("RGB").resize((1280, 800), Image.Resampling.LANCZOS)
best_q = 78
for q in (84, 78, 72, 66, 60, 54, 48):
    im.save(dst, "WEBP", quality=q, method=6)
    size_kb = os.path.getsize(dst) / 1024
    best_q = q
    if size_kb <= 105:
        break
print(f"{os.path.basename(dst)}: {os.path.getsize(dst)/1024:.1f} KB (q={best_q})")
`.trim();
  const res = spawnSync('python', ['-c', py, pngPath, webpPath], {
    stdio: 'inherit',
  });
  if (res.status !== 0) {
    throw new Error(`Failed to encode ${webpPath} with Pillow`);
  }
}

async function capture(page, name) {
  await dismissToasts(page);
  await page.waitForTimeout(150);
  const pngPath = path.join(TMP_DIR, `${name}.png`);
  const webpPath = path.join(OUT_DIR, `${name}.webp`);
  await page.screenshot({
    path: pngPath,
    fullPage: false,
    animations: 'disabled',
  });
  encodeWebpWithPillow(pngPath, webpPath);
  const kb = statSync(webpPath).size / 1024;
  if (kb < 15) {
    throw new Error(
      `Captured image ${name}.webp looks unexpectedly small (${kb.toFixed(1)} KB)`
    );
  }
}

async function main() {
  mkdirSync(OUT_DIR, { recursive: true });
  mkdirSync(TMP_DIR, { recursive: true });

  const vite = spawn(
    process.platform === 'win32' ? 'cmd.exe' : 'npm',
    process.platform === 'win32'
      ? [
          '/c',
          'npm',
          'run',
          'dev',
          '--',
          '--host',
          '127.0.0.1',
          '--port',
          String(PORT),
          '--strictPort',
        ]
      : [
          'run',
          'dev',
          '--',
          '--host',
          '127.0.0.1',
          '--port',
          String(PORT),
          '--strictPort',
        ],
    {
      cwd: APP_ROOT,
      env: {
        ...process.env,
        VITE_ENABLE_MSW: 'true',
        VITE_API_BASE_URL: '/api/v1',
        VITE_MSW_STAGE: '2',
      },
      stdio: 'pipe',
    }
  );

  let browser;
  try {
    await waitForServer(BASE_URL);
    browser = await launchBrowser();

    // 1. BranchLocal Activation screen (unenrolled)
    const activationCtx = await browser.newContext({
      viewport: { width: 1280, height: 800 },
      deviceScaleFactor: 2,
    });
    const activationPage = await activationCtx.newPage();
    await configureMockContext(activationPage, {
      node: 'branchLocal',
      isEnrolled: false,
    });
    await activationPage.goto(`${BASE_URL}/activate-branch`, {
      waitUntil: 'domcontentloaded',
    });
    await waitForMsw(activationPage);
    await activationPage
      .getByRole('heading', { name: 'Activate Branch Terminal' })
      .waitFor({ state: 'visible', timeout: 20_000 });
    await activationPage
      .getByLabel(/enrollment token/i)
      .fill('ENRL-MED-DT-8F4K-92QX');
    await settle(activationPage, 600);
    await capture(activationPage, 'branch-activation');
    await activationCtx.close();

    // 2. Cloud Admin: Dashboard, Products, Inventory FEFO
    const cloudCtx = await browser.newContext({
      viewport: VIEWPORT,
      deviceScaleFactor: 2,
    });
    const cloudPage = await cloudCtx.newPage();
    await configureMockContext(cloudPage, { node: 'cloud', isEnrolled: true });
    await login(cloudPage, 'admin', 'MedCareAdmin!2026');
    await cloudPage
      .getByRole('heading', { name: 'Overview' })
      .waitFor({ state: 'visible', timeout: 20_000 });
    await settle(cloudPage, 1000);
    await capture(cloudPage, 'dashboard-overview');

    await cloudPage
      .getByRole('link', { name: 'Products', exact: true })
      .click();
    await cloudPage
      .getByRole('heading', { name: 'Products' })
      .waitFor({ state: 'visible', timeout: 20_000 });
    await cloudPage
      .getByText('Augmentin 1g Film-Coated Tablets')
      .first()
      .waitFor({ state: 'visible', timeout: 20_000 });
    await settle(cloudPage, 800);
    await capture(cloudPage, 'products-catalog');

    await cloudPage
      .getByRole('link', { name: 'Inventory', exact: true })
      .click();
    await cloudPage
      .getByRole('heading', { name: 'Inventory' })
      .waitFor({ state: 'visible', timeout: 20_000 });
    await settle(cloudPage, 900);
    const firstExpand = cloudPage
      .locator('button[aria-expanded="false"]')
      .first();
    if (await firstExpand.isVisible().catch(() => false)) {
      await firstExpand.click();
      await settle(cloudPage, 900);
      await cloudPage.evaluate(() => window.scrollBy(0, 180));
      await settle(cloudPage, 300);
    }
    await capture(cloudPage, 'inventory-fefo');
    await cloudCtx.close();

    // 3. BranchLocal: POS Checkout & Sales Returns
    const localCtx = await browser.newContext({
      viewport: VIEWPORT,
      deviceScaleFactor: 2,
    });
    const localPage = await localCtx.newPage();
    await configureMockContext(localPage, {
      node: 'branchLocal',
      isEnrolled: true,
      pendingOutboxCount: 2,
    });
    await login(localPage, 'admin', 'MedCareAdmin!2026');
    await localPage.goto(`${BASE_URL}/sales-orders`, {
      waitUntil: 'domcontentloaded',
    });
    await localPage
      .getByRole('heading', { name: /Sales Orders|POS/i })
      .first()
      .waitFor({ state: 'visible', timeout: 20_000 });
    await settle(localPage, 1000);

    // Switch to the split-screen New Draft / POS Cart tab and stage 2 items.
    const posCartTab = localPage.getByRole('tab', {
      name: /New Draft \/ POS Cart/i,
    });
    if (await posCartTab.isVisible().catch(() => false)) {
      await posCartTab.click();
      await settle(localPage, 800);
    }
    const selectButtons = localPage.getByRole('button', { name: /^Select$/i });
    const selectCount = await selectButtons.count();
    if (selectCount > 0) {
      await selectButtons.nth(0).click();
      await settle(localPage, 400);
      if (selectCount > 1) {
        await selectButtons.nth(1).click();
        await settle(localPage, 400);
      }
      const addAllBtn = localPage.getByRole('button', { name: /Add all/i });
      if (await addAllBtn.isVisible().catch(() => false)) {
        await addAllBtn.click();
        await settle(localPage, 700);
      }
    }
    await localPage.evaluate(() => window.scrollTo(0, 0));
    await settle(localPage, 300);
    await capture(localPage, 'pos-checkout');

    await localPage.goto(`${BASE_URL}/sales-returns`, {
      waitUntil: 'domcontentloaded',
    });
    await localPage
      .getByRole('heading', { name: /Sales Returns/i })
      .first()
      .waitFor({ state: 'visible', timeout: 20_000 });
    await settle(localPage, 1000);
    await capture(localPage, 'sales-returns');
    await localCtx.close();

    console.log(
      'Successfully captured all 6 landing screenshots to src/assets/landing/'
    );
  } finally {
    if (browser) await browser.close();
    stopServer(vite);
    if (existsSync(TMP_DIR)) {
      rmSync(TMP_DIR, { recursive: true, force: true });
    }
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});

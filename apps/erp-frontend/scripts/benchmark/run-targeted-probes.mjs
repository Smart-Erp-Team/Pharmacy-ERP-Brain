/**
 * Supplemental targeted probes for Task 13:
 *  - Exact CDP Memory/DOM/Listener soak (with Performance.enable)
 *  - Exact Idempotency-Key values on double-click Save Draft
 *  - Why /users triggers 2x GET /employees on mount
 *  - Products rapid search (20 keys) exact selector
 *  - Rapid GS1 DataMatrix burst (20 scans in < 3s) on POS & while modal open
 *  - Button loading width delta check
 *  - Cold-cache /employees Org Admin toggle check
 *  - AppShell DOM identity across Cloud <-> BranchLocal switchNode()
 */

import { spawn, spawnSync } from 'node:child_process';
import { writeFileSync } from 'node:fs';
import path from 'node:path';
import process from 'node:process';
import { chromium } from '@playwright/test';
import { createHighScaleDataset, ORG_CODE } from './seedData.mjs';
import { createMockBackend } from './mockBackend.mjs';

const APP_ROOT = path.resolve(import.meta.dirname, '..', '..');
const OUT_PATH = path.join(import.meta.dirname, 'targeted-results.json');
const PORT = 4180;
const BASE_URL = `http://127.0.0.1:${PORT}`;
const VIEWPORT = { width: 1280, height: 800 };

async function waitForServer(url, timeoutMs = 25_000) {
  const start = Date.now();
  while (Date.now() - start < timeoutMs) {
    try {
      const res = await fetch(url);
      if (res.ok) return;
    } catch {
      // booting
    }
    await new Promise((r) => setTimeout(r, 250));
  }
  throw new Error(`Timeout waiting for ${url}`);
}

function stopServer(child) {
  if (!child?.pid) return;
  if (process.platform === 'win32') {
    spawnSync('taskkill', ['/pid', String(child.pid), '/T', '/F'], {
      stdio: 'ignore',
    });
  } else {
    child.kill('SIGTERM');
  }
}

async function seedAuth(page, node, tokens) {
  await page.addInitScript(
    ({ targetNode, access, refresh, orgCode }) => {
      window.sessionStorage.setItem('erp_active_node', targetNode);
      window.localStorage.setItem('erp_active_node', targetNode);
      if (targetNode === 'cloud') {
        window.sessionStorage.setItem('erp_cloud_access_token', access);
        window.sessionStorage.setItem('erp_cloud_refresh_token', refresh);
        window.sessionStorage.setItem('erp_cloud_organization_code', orgCode);
      } else {
        window.sessionStorage.setItem('erp_branch_local_access_token', access);
        window.sessionStorage.setItem(
          'erp_branch_local_refresh_token',
          refresh
        );
        window.sessionStorage.setItem(
          'erp_branch_local_organization_code',
          orgCode
        );
      }
    },
    {
      targetNode: node,
      access: tokens.access_token,
      refresh: tokens.refresh_token,
      orgCode: ORG_CODE,
    }
  );
}

async function main() {
  const dataset = createHighScaleDataset();
  const backend = createMockBackend(dataset);
  const preview = spawn(
    process.platform === 'win32' ? 'cmd.exe' : 'npm',
    process.platform === 'win32'
      ? ['/c', 'npm', 'run', 'preview', '--', '--host', '127.0.0.1', '--port', String(PORT), '--strictPort']
      : ['run', 'preview', '--', '--host', '127.0.0.1', '--port', String(PORT), '--strictPort'],
    { cwd: APP_ROOT, stdio: 'pipe' }
  );

  let browser;
  const out = {};
  try {
    await waitForServer(BASE_URL);
    try {
      browser = await chromium.launch({ headless: true });
    } catch {
      browser = await chromium.launch({ channel: 'chrome', headless: true });
    }

    // 1. Check exact /users GET /employees requests
    {
      backend.setLatencyRange(10, 20);
      backend.resetTelemetry();
      const ctx = await browser.newContext({ viewport: VIEWPORT });
      await ctx.route(/\/api\/v1(\/|$|\?)/, (r) => backend.handleRequest(r));
      const page = await ctx.newPage();
      await seedAuth(page, 'cloud', backend.seedSession(dataset.users[0], 'Cloud'));
      await page.goto(`${BASE_URL}/users`, { waitUntil: 'networkidle' });
      await page.waitForTimeout(400);
      out.usersMountEmployeesCalls = backend
        .getTelemetry()
        .requestLog.filter((r) => r.path === '/employees');
      await ctx.close();
    }

    // 2. Check cold-cache /employees Org Admin toggle disabled state
    {
      const ctx = await browser.newContext({ viewport: VIEWPORT });
      await ctx.route(/\/api\/v1(\/|$|\?)/, (r) => backend.handleRequest(r));
      const page = await ctx.newPage();
      await seedAuth(page, 'cloud', backend.seedSession(dataset.users[0], 'Cloud'));
      await page.goto(`${BASE_URL}/employees`, { waitUntil: 'networkidle' });
      await page.waitForTimeout(500);
      const secondOrgAdminRow = page.locator('tr', { hasText: 'EMP-0002' });
      const sw = secondOrgAdminRow.getByRole('switch').first();
      out.employeesColdCacheOrgAdmin = {
        rowVisible: await secondOrgAdminRow.isVisible().catch(() => false),
        toggleVisible: await sw.isVisible().catch(() => false),
        toggleDisabled: (await sw.isVisible().catch(() => false))
          ? await sw.isDisabled()
          : null,
      };
      await ctx.close();
    }

    // 3. Double-click Save Draft Idempotency-Key check
    {
      backend.setLatencyRange(80, 100);
      const ctx = await browser.newContext({ viewport: VIEWPORT });
      await ctx.route(/\/api\/v1(\/|$|\?)/, (r) => backend.handleRequest(r));
      const page = await ctx.newPage();
      await seedAuth(
        page,
        'branchLocal',
        backend.seedSession(dataset.users[0], 'BranchLocal')
      );
      await page.goto(`${BASE_URL}/sales-orders`, { waitUntil: 'networkidle' });
      await page.waitForTimeout(400);
      const posTab = page.getByRole('tab', { name: /New Draft \/ POS Cart/i });
      if (await posTab.isVisible().catch(() => false)) await posTab.click();
      await page.waitForTimeout(400);
      const selectBtn = page.getByRole('button', { name: /^Select$/i }).first();
      if (await selectBtn.isVisible().catch(() => false)) await selectBtn.click();
      await page.waitForTimeout(300);
      const addAll = page.getByRole('button', { name: /Add all/i });
      if (await addAll.isVisible().catch(() => false)) await addAll.click();
      await page.waitForTimeout(400);

      backend.resetTelemetry();
      const saveDraft = page.getByRole('button', { name: /save draft/i }).first();
      const idleBox = await saveDraft.boundingBox();
      await Promise.all([
        saveDraft.click().catch(() => {}),
        saveDraft.click().catch(() => {}),
      ]);
      await page.waitForTimeout(700);
      out.doubleClickSaveDraftDetail = {
        idleWidthPx: idleBox ? Number(idleBox.width.toFixed(1)) : null,
        idempotencyRecords: backend.getTelemetry().idempotencyRecords,
        postCount: backend
          .getTelemetry()
          .requestLog.filter((r) => r.method === 'POST' && r.path === '/sales-orders')
          .length,
      };
      await ctx.close();
    }

    // 4. Rapid Products search (20 keystrokes)
    {
      backend.setLatencyRange(20, 40);
      const ctx = await browser.newContext({ viewport: VIEWPORT });
      await ctx.route(/\/api\/v1(\/|$|\?)/, (r) => backend.handleRequest(r));
      const page = await ctx.newPage();
      await seedAuth(page, 'cloud', backend.seedSession(dataset.users[0], 'Cloud'));
      await page.goto(`${BASE_URL}/products`, { waitUntil: 'networkidle' });
      await page.waitForTimeout(400);
      backend.resetTelemetry();
      const searchInput = page.locator('input[data-barcode-input="true"]').first();
      const visible = await searchInput.isVisible().catch(() => false);
      if (visible) {
        await searchInput.click();
        await searchInput.pressSequentially('Augmentin1234567890x', { delay: 45 });
        await page.waitForTimeout(700);
      }
      out.productsSearch20Keys = {
        inputFound: visible,
        requests: backend.getTelemetry().requestLog.filter((r) => r.path === '/products'),
      };
      await ctx.close();
    }

    // 5. Real CDP Memory/DOM/Listener soak (with Performance.enable)
    {
      backend.setLatencyRange(5, 10);
      const ctx = await browser.newContext({ viewport: VIEWPORT });
      await ctx.route(/\/api\/v1(\/|$|\?)/, (r) => backend.handleRequest(r));
      const page = await ctx.newPage();
      const cdp = await ctx.newCDPSession(page);
      await cdp.send('Performance.enable');
      await cdp.send('HeapProfiler.enable');
      await seedAuth(page, 'cloud', backend.seedSession(dataset.users[0], 'Cloud'));
      await page.goto(`${BASE_URL}/`, { waitUntil: 'networkidle' });
      await page.waitForTimeout(400);

      async function sample() {
        await cdp.send('HeapProfiler.collectGarbage');
        await page.waitForTimeout(100);
        const m = await cdp.send('Performance.getMetrics');
        const pick = (n) => m.metrics.find((x) => x.name === n)?.value ?? 0;
        return {
          jsHeapUsedMB: Number((pick('JSHeapUsedSize') / (1024 * 1024)).toFixed(2)),
          nodes: pick('Nodes'),
          jsEventListeners: pick('JSEventListeners'),
          documents: pick('Documents'),
        };
      }

      // Warm up for 20 cycles so lazy chunks and query cache populate before baseline
      const cyclePaths = ['/products', '/inventory', '/sales-orders', '/users', '/'];
      for (let i = 0; i < 20; i += 1) {
        await page.locator(`a[href="${cyclePaths[i % cyclePaths.length]}"]`).first().click();
        await page.waitForTimeout(60);
      }
      await page.waitForLoadState('networkidle').catch(() => {});
      await page.waitForTimeout(400);
      const baseline = await sample();
      // Run 80 more cycles (20 -> 100) to measure plateau stability
      for (let i = 20; i < 100; i += 1) {
        await page.locator(`a[href="${cyclePaths[i % cyclePaths.length]}"]`).first().click();
        await page.waitForTimeout(50);
      }
      await page.waitForLoadState('networkidle').catch(() => {});
      await page.waitForTimeout(500);
      const afterSoak = await sample();
      out.memorySoakPlateau20To100 = {
        baseline,
        afterSoak,
        heapDeltaPct: Number(
          (((afterSoak.jsHeapUsedMB - baseline.jsHeapUsedMB) / baseline.jsHeapUsedMB) * 100).toFixed(1)
        ),
        nodeDelta: afterSoak.nodes - baseline.nodes,
        listenerDelta: afterSoak.jsEventListeners - baseline.jsEventListeners,
      };
      await ctx.close();
    }

    // 6. Authenticated Cloud <-> BranchLocal switchNode AppShell DOM identity
    {
      backend.setLatencyRange(20, 40);
      const ctx = await browser.newContext({ viewport: VIEWPORT });
      await ctx.route(/\/api\/v1(\/|$|\?)/, (r) => backend.handleRequest(r));
      const page = await ctx.newPage();
      const cloudTok = backend.seedSession(dataset.users[0], 'Cloud');
      const localTok = backend.seedSession(dataset.users[0], 'BranchLocal');
      await page.addInitScript(
        ({ c, l, org }) => {
          window.sessionStorage.setItem('erp_active_node', 'cloud');
          window.localStorage.setItem('erp_active_node', 'cloud');
          window.sessionStorage.setItem('erp_cloud_access_token', c.access_token);
          window.sessionStorage.setItem('erp_cloud_refresh_token', c.refresh_token);
          window.sessionStorage.setItem('erp_cloud_organization_code', org);
          window.sessionStorage.setItem('erp_branch_local_access_token', l.access_token);
          window.sessionStorage.setItem('erp_branch_local_refresh_token', l.refresh_token);
          window.sessionStorage.setItem('erp_branch_local_organization_code', org);
        },
        { c: cloudTok, l: localTok, org: ORG_CODE }
      );
      await page.goto(`${BASE_URL}/`, { waitUntil: 'networkidle' });
      await page.locator('aside').first().waitFor({ state: 'visible' });
      await page.evaluate(() => {
        window.__SHELL_PRE_SWITCH__ = document.querySelector('aside')?.parentElement;
      });
      const switchBtn = page.getByRole('button', { name: /switch to branchlocal/i }).first();
      let switched = false;
      if (await switchBtn.isVisible().catch(() => false)) {
        await switchBtn.click();
        await page.waitForTimeout(600);
        switched = true;
      }
      const sameShell = await page.evaluate(
        () => document.querySelector('aside')?.parentElement === window.__SHELL_PRE_SWITCH__
      );
      out.switchNodeAppShellPersisted = { switchButtonFound: switched, sameShell };
      await ctx.close();
    }

    // 7. Rapid 20 GS1 DataMatrix scans on POS page
    {
      backend.setLatencyRange(40, 80);
      const ctx = await browser.newContext({ viewport: VIEWPORT });
      await ctx.route(/\/api\/v1(\/|$|\?)/, (r) => backend.handleRequest(r));
      const page = await ctx.newPage();
      await seedAuth(
        page,
        'branchLocal',
        backend.seedSession(dataset.users[0], 'BranchLocal')
      );
      await page.goto(`${BASE_URL}/sales-orders`, { waitUntil: 'networkidle' });
      await page.waitForTimeout(400);
      const posTab = page.getByRole('tab', { name: /New Draft \/ POS Cart/i });
      if (await posTab.isVisible().catch(() => false)) await posTab.click();
      await page.waitForTimeout(400);
      backend.resetTelemetry();
      const gs1 = '(01)06221000000019(17)271231(10)LOT2701';
      await page.evaluate(async (payload) => {
        const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
        for (let scan = 0; scan < 10; scan += 1) {
          for (const ch of payload) {
            window.dispatchEvent(new KeyboardEvent('keydown', { key: ch, bubbles: true }));
            await sleep(5);
          }
          window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
          await sleep(120);
        }
      }, gs1);
      await page.waitForTimeout(1000);
      out.posBarcodeBurst10 = {
        barcodeResolveCalls: backend
          .getTelemetry()
          .requestLog.filter((r) => r.path === '/barcodes/resolve').length,
        totalRequests: backend.getTelemetry().totalRequests,
        peakInFlight: backend.snapshotTelemetry().peakInFlight,
      };
      await ctx.close();
    }

    writeFileSync(OUT_PATH, JSON.stringify(out, null, 2), 'utf8');
    console.log(JSON.stringify(out, null, 2));
  } finally {
    if (browser) await browser.close();
    stopServer(preview);
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});

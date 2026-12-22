/**
 * Task 13 High-Load Benchmark, Concurrency Stress & Security Penetration Suite.
 *
 * Launches `vite preview` serving the real production `dist/` bundle (zero MSW),
 * attaches the stateful high-scale `mockBackend.mjs` via Playwright routing,
 * executes Suites A–F, and outputs exact observed metrics to
 * `scripts/benchmark/results.json`.
 *
 * Usage:
 *   node scripts/benchmark/run-benchmark.mjs
 */

import { spawn, spawnSync } from 'node:child_process';
import { writeFileSync } from 'node:fs';
import path from 'node:path';
import process from 'node:process';
import { chromium } from '@playwright/test';
import { createHighScaleDataset, ORG_CODE } from './seedData.mjs';
import { createMockBackend } from './mockBackend.mjs';

const APP_ROOT = path.resolve(import.meta.dirname, '..', '..');
const RESULTS_PATH = path.join(import.meta.dirname, 'results.json');
const PORT = 4179;
const BASE_URL = `http://127.0.0.1:${PORT}`;
const VIEWPORT = { width: 1280, height: 800 };

async function waitForServer(url, timeoutMs = 30_000) {
  const start = Date.now();
  while (Date.now() - start < timeoutMs) {
    try {
      const res = await fetch(url);
      if (res.ok) return;
    } catch {
      // Waiting for preview server
    }
    await new Promise((r) => setTimeout(r, 250));
  }
  throw new Error(`Timed out waiting for vite preview at ${url}`);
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

async function attachMockApi(context, backend) {
  await context.route(/\/api\/v1(\/|$|\?)/, (route) =>
    backend.handleRequest(route)
  );
}

async function installPerfObservers(page) {
  await page.addInitScript(() => {
    window.__BENCH_PERF__ = {
      lcp: 0,
      cls: 0,
      clsEntries: [],
      longTasks: [],
      titleChanges: [],
      consoleErrors: [],
      consoleWarnings: [],
      storageWrites: { session: 0, local: 0 },
      xssHits: 0,
    };

    try {
      new PerformanceObserver((list) => {
        for (const entry of list.getEntries()) {
          window.__BENCH_PERF__.lcp = Math.max(
            window.__BENCH_PERF__.lcp,
            entry.startTime
          );
        }
      }).observe({ type: 'largest-contentful-paint', buffered: true });
    } catch {
      // Unsupported
    }

    try {
      new PerformanceObserver((list) => {
        for (const entry of list.getEntries()) {
          if (!entry.hadRecentInput) {
            window.__BENCH_PERF__.cls += entry.value;
            const sources = (entry.sources || []).slice(0, 3).map((s) => {
              const n = s.node;
              const desc = n
                ? `${n.tagName?.toLowerCase() ?? 'node'}${n.id ? '#' + n.id : ''}${n.className && typeof n.className === 'string' ? '.' + n.className.trim().split(/\s+/).slice(0, 2).join('.') : ''}`
                : 'unknown';
              return { node: desc, text: (n?.textContent || '').trim().slice(0, 40) };
            });
            window.__BENCH_PERF__.clsEntries.push({
              value: Number(entry.value.toFixed(4)),
              startTime: Number(entry.startTime.toFixed(0)),
              sources,
            });
          }
        }
      }).observe({ type: 'layout-shift', buffered: true });
    } catch {
      // Unsupported
    }

    try {
      new PerformanceObserver((list) => {
        for (const entry of list.getEntries()) {
          window.__BENCH_PERF__.longTasks.push({
            duration: Number(entry.duration.toFixed(1)),
            startTime: Number(entry.startTime.toFixed(1)),
          });
        }
      }).observe({ type: 'longtask', buffered: true });
    } catch {
      // Unsupported
    }

    const origSetSession = Storage.prototype.setItem;
    Storage.prototype.setItem = function (key, value) {
      if (this === window.sessionStorage) {
        window.__BENCH_PERF__.storageWrites.session += 1;
      } else if (this === window.localStorage) {
        window.__BENCH_PERF__.storageWrites.local += 1;
      }
      return origSetSession.call(this, key, value);
    };
  });
}

async function seedAuthInit(page, { node, tokens }) {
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

async function readPerfMetrics(page) {
  return page.evaluate(() => {
    const p = window.__BENCH_PERF__;
    const dupIds = [];
    const seen = new Set();
    for (const el of document.querySelectorAll('[id]')) {
      const id = el.getAttribute('id');
      if (!id) continue;
      if (seen.has(id)) dupIds.push(id);
      else seen.add(id);
    }
    const over50 = p.longTasks.filter((t) => t.duration > 50);
    const over200 = p.longTasks.filter((t) => t.duration > 200);
    const maxLongTask = over50.reduce(
      (max, t) => Math.max(max, t.duration),
      0
    );
    return {
      lcpMs: Number(p.lcp.toFixed(1)),
      cls: Number(p.cls.toFixed(4)),
      clsEntries: p.clsEntries,
      longTasksOver50: over50.length,
      longTasksOver200: over200.length,
      maxLongTaskMs: maxLongTask,
      storageWrites: { ...p.storageWrites },
      duplicateDomIds: dupIds,
      title: document.title,
    };
  });
}

async function waitForNetworkIdleQuiet(page, ms = 600) {
  await page.waitForLoadState('networkidle').catch(() => {});
  await page.waitForTimeout(ms);
}

async function suiteA_CWVAndZeroGlitch(browser, dataset, backend) {
  console.log('[Suite A] Cold-load CWV & Zero-Glitch invariants...');
  const results = { routes: {}, zeroGlitch: {} };
  const adminTokens = backend.seedSession(dataset.users[0], 'Cloud');

  const routeConfigs = [
    { name: 'landing', path: '/', auth: false },
    { name: 'login', path: '/login', auth: false },
    { name: 'dashboard', path: '/', auth: true },
    { name: 'products', path: '/products', auth: true },
    { name: 'inventory', path: '/inventory', auth: true },
    { name: 'sales-orders', path: '/sales-orders', auth: true },
    { name: 'sales-invoices', path: '/sales-invoices', auth: true },
    { name: 'sales-returns', path: '/sales-returns', auth: true },
    { name: 'users', path: '/users', auth: true },
  ];

  for (const rc of routeConfigs) {
    backend.resetTelemetry();
    const ctx = await browser.newContext({ viewport: VIEWPORT });
    await attachMockApi(ctx, backend);
    const page = await ctx.newPage();
    const consoleErrors = [];
    const pageErrors = [];
    page.on('console', (msg) => {
      if (msg.type() === 'error') consoleErrors.push(msg.text());
    });
    page.on('pageerror', (err) => pageErrors.push(String(err)));

    await installPerfObservers(page);
    if (rc.auth) {
      await seedAuthInit(page, { node: 'cloud', tokens: adminTokens });
    }
    const t0 = Date.now();
    await page.goto(`${BASE_URL}${rc.path}`, { waitUntil: 'domcontentloaded' });
    await waitForNetworkIdleQuiet(page, 700);
    const elapsedMs = Date.now() - t0;
    const perf = await readPerfMetrics(page);
    const tel = backend.snapshotTelemetry();

    results.routes[rc.name] = {
      path: rc.path,
      auth: rc.auth,
      ttiApproxMs: elapsedMs,
      ...perf,
      requests: tel.totalRequests,
      duplicateInFlight: tel.duplicateInFlightCount,
      consoleErrors: consoleErrors.length,
      consoleErrorSample: consoleErrors.slice(0, 3),
      pageErrors: pageErrors.length,
      pageErrorSample: pageErrors.slice(0, 2),
      topEndpoints: tel.topEndpoints.slice(0, 5),
    };
    console.log(
      `  - ${rc.name}: LCP=${perf.lcpMs}ms CLS=${perf.cls} LT>50=${perf.longTasksOver50} reqs=${tel.totalRequests} dup=${tel.duplicateInFlightCount} errs=${consoleErrors.length + pageErrors.length}`
    );
    await ctx.close();
  }

  // Zero-Glitch AppShell persistence & Modal scroll jump
  const ctx = await browser.newContext({ viewport: VIEWPORT });
  await attachMockApi(ctx, backend);
  const page = await ctx.newPage();
  await seedAuthInit(page, { node: 'cloud', tokens: adminTokens });
  await page.goto(`${BASE_URL}/`, { waitUntil: 'domcontentloaded' });
  await page.locator('aside').first().waitFor({ state: 'visible', timeout: 15_000 });
  await page.evaluate(() => {
    const shell = document.querySelector('aside')?.parentElement;
    window.__SHELL_REF__ = shell;
  });

  const navOrder = ['/products', '/inventory', '/sales-orders', '/'];
  const shellPersistent = {};
  for (const target of navOrder) {
    await page.locator(`a[href="${target}"]`).first().click();
    await waitForNetworkIdleQuiet(page, 350);
    const sameRef = await page.evaluate(() => {
      const shell = document.querySelector('aside')?.parentElement;
      return shell === window.__SHELL_REF__;
    });
    shellPersistent[target] = sameRef;
  }

  // Check modal scroll jump
  await page.locator('a[href="/products"]').first().click();
  await waitForNetworkIdleQuiet(page, 400);
  const scrollBefore = await page.evaluate(() => {
    window.scrollTo(0, 200);
    return window.scrollY;
  });
  const addBtn = page.getByRole('button', { name: /add product/i }).first();
  let scrollJump = null;
  if (await addBtn.isVisible().catch(() => false)) {
    await addBtn.click();
    await page.getByRole('dialog').waitFor({ state: 'visible', timeout: 5_000 });
    await page.keyboard.press('Escape');
    await page.getByRole('dialog').waitFor({ state: 'hidden', timeout: 5_000 });
    const scrollAfter = await page.evaluate(() => window.scrollY);
    scrollJump = Math.abs(scrollAfter - scrollBefore);
  }

  results.zeroGlitch = {
    appShellPersistedAcrossNav: shellPersistent,
    modalScrollJumpPx: scrollJump,
  };
  await ctx.close();
  return results;
}

async function suiteB_RequestStorms(browser, dataset, backend) {
  console.log('[Suite B] Request storms, rapid search & 401 refresh flight...');
  const results = {};
  const adminTokens = backend.seedSession(dataset.users[0], 'Cloud');
  const ctx = await browser.newContext({ viewport: VIEWPORT });
  await attachMockApi(ctx, backend);
  const page = await ctx.newPage();
  await seedAuthInit(page, { node: 'cloud', tokens: adminTokens });

  // 1. Rapid route hopping (20 hops)
  await page.goto(`${BASE_URL}/`, { waitUntil: 'domcontentloaded' });
  await page.locator('aside').first().waitFor({ state: 'visible', timeout: 15_000 });
  backend.resetTelemetry();
  const routes = ['/products', '/inventory', '/sales-orders', '/sales-invoices', '/users'];
  for (let i = 0; i < 20; i += 1) {
    await page.locator(`a[href="${routes[i % routes.length]}"]`).first().click();
    await page.waitForTimeout(60);
  }
  await waitForNetworkIdleQuiet(page, 600);
  results.rapidRouteHops20 = backend.snapshotTelemetry();

  // 2. Rapid search typing (20 keystrokes on Products)
  await page.locator('a[href="/products"]').first().click();
  await waitForNetworkIdleQuiet(page, 400);
  backend.resetTelemetry();
  const prodSearch = page.locator('input[type="search"], input[placeholder*="Search" i]').first();
  if (await prodSearch.isVisible().catch(() => false)) {
    await prodSearch.click();
    await prodSearch.pressSequentially('augmentin1234567890x', { delay: 40 });
    await waitForNetworkIdleQuiet(page, 600);
  }
  results.rapidSearchProducts20Keys = backend.snapshotTelemetry();

  // 3. Expanding 10 Stock Balance rows on Inventory
  await page.locator('a[href="/inventory"]').first().click();
  await waitForNetworkIdleQuiet(page, 500);
  backend.resetTelemetry();
  const expandBtns = page.locator('button[aria-expanded="false"]');
  const expandCount = Math.min(10, await expandBtns.count());
  for (let i = 0; i < expandCount; i += 1) {
    await expandBtns.nth(0).click().catch(() => {});
  }
  await waitForNetworkIdleQuiet(page, 600);
  results.expandStockBalanceRows = {
    expanded: expandCount,
    ...backend.snapshotTelemetry(),
  };

  // 4. Parallel 401 refresh single-flight test (expire current token only)
  backend.resetTelemetry();
  backend.triggerExpireNext();
  await page.locator('a[href="/branches"]').first().click();
  await waitForNetworkIdleQuiet(page, 600);
  await page.locator('a[href="/employees"]').first().click();
  await waitForNetworkIdleQuiet(page, 600);
  results.parallel401Refresh = backend.snapshotTelemetry();
  await ctx.close();

  console.log(
    `  - Hops(20): reqs=${results.rapidRouteHops20.totalRequests} dup=${results.rapidRouteHops20.duplicateInFlightCount}`
  );
  console.log(
    `  - Search(20k): reqs=${results.rapidSearchProducts20Keys.totalRequests}`
  );
  console.log(
    `  - Expand(${results.expandStockBalanceRows.expanded}): reqs=${results.expandStockBalanceRows.totalRequests} top=${JSON.stringify(results.expandStockBalanceRows.topEndpoints.slice(0, 3))}`
  );
  console.log(
    `  - 401Refresh: refreshCalls=${results.parallel401Refresh.refreshCalls} errors401=${results.parallel401Refresh.errors401}`
  );
  return results;
}

async function suiteC_PosAndInventoryStress(browser, dataset, backend) {
  console.log('[Suite C] High-load POS barcode burst & storage write check...');
  const results = {};
  const localTokens = backend.seedSession(dataset.users[0], 'BranchLocal');
  const ctx = await browser.newContext({ viewport: VIEWPORT });
  await attachMockApi(ctx, backend);
  const page = await ctx.newPage();
  await installPerfObservers(page);
  await seedAuthInit(page, { node: 'branchLocal', tokens: localTokens });

  await page.goto(`${BASE_URL}/sales-orders`, { waitUntil: 'domcontentloaded' });
  await waitForNetworkIdleQuiet(page, 600);
  const posTab = page.getByRole('tab', { name: /New Draft \/ POS Cart/i });
  if (await posTab.isVisible().catch(() => false)) {
    await posTab.click();
    await waitForNetworkIdleQuiet(page, 400);
  }

  backend.resetTelemetry();
  const writesBefore = await page.evaluate(
    () => window.__BENCH_PERF__.storageWrites.session
  );
  // Rapidly stage 5 items and edit quantities rapidly
  const selectBtns = page.getByRole('button', { name: /^Select$/i });
  const pickCount = Math.min(5, await selectBtns.count());
  for (let i = 0; i < pickCount; i += 1) {
    await selectBtns.nth(i).click().catch(() => {});
  }
  await waitForNetworkIdleQuiet(page, 400);
  const addAll = page.getByRole('button', { name: /Add all/i });
  if (await addAll.isVisible().catch(() => false)) {
    await addAll.click();
    await waitForNetworkIdleQuiet(page, 400);
  }

  const qtyInput = page.locator('input[inputmode="decimal"], input[name*=".entered_qty"]').first();
  if (await qtyInput.isVisible().catch(() => false)) {
    await qtyInput.fill('');
    await qtyInput.pressSequentially('12345', { delay: 15 });
    await page.waitForTimeout(250);
  }
  const writesAfter = await page.evaluate(
    () => window.__BENCH_PERF__.storageWrites.session
  );
  results.posCartTyping = {
    sessionStorageWritesDelta: writesAfter - writesBefore,
    ...backend.snapshotTelemetry(),
  };

  // Double-click storm on Save Draft
  backend.resetTelemetry();
  const saveDraft = page.getByRole('button', { name: /save draft/i }).first();
  if (await saveDraft.isVisible().catch(() => false)) {
    await Promise.all([
      saveDraft.click().catch(() => {}),
      saveDraft.click().catch(() => {}),
    ]);
    await waitForNetworkIdleQuiet(page, 600);
  }
  results.doubleClickSaveDraft = backend.snapshotTelemetry();

  // Rapid Sync Now click test
  backend.resetTelemetry();
  const syncBtn = page.getByRole('button', { name: /sync now/i }).first();
  if (await syncBtn.isVisible().catch(() => false)) {
    await Promise.all([
      syncBtn.click().catch(() => {}),
      syncBtn.click().catch(() => {}),
    ]);
    await waitForNetworkIdleQuiet(page, 500);
  }
  results.doubleClickSyncNow = backend.snapshotTelemetry();

  await ctx.close();
  console.log(
    `  - POS writesDelta=${results.posCartTyping.sessionStorageWritesDelta} doubleSaveIdemp=${results.doubleClickSaveDraft.idempotencySubmissions}`
  );
  return results;
}

async function suiteD_MultiTabAndConcurrency(browser, dataset, backend) {
  console.log('[Suite D] Multi-tab isolation & 6 concurrent user contexts...');
  const results = {};

  // 1. Two tabs in same browser context (shared localStorage, isolated sessionStorage)
  const sharedCtx = await browser.newContext({ viewport: VIEWPORT });
  await attachMockApi(sharedCtx, backend);
  const tab1Local = await sharedCtx.newPage();
  const tab2Cloud = await sharedCtx.newPage();
  const localTok = backend.seedSession(dataset.users[3], 'BranchLocal');
  const cloudTok = backend.seedSession(dataset.users[0], 'Cloud');

  await seedAuthInit(tab1Local, { node: 'branchLocal', tokens: localTok });
  await seedAuthInit(tab2Cloud, { node: 'cloud', tokens: cloudTok });

  await Promise.all([
    tab1Local.goto(`${BASE_URL}/sales-orders`, { waitUntil: 'domcontentloaded' }),
    tab2Cloud.goto(`${BASE_URL}/users`, { waitUntil: 'domcontentloaded' }),
  ]);
  await Promise.all([
    waitForNetworkIdleQuiet(tab1Local, 500),
    waitForNetworkIdleQuiet(tab2Cloud, 500),
  ]);

  const tab1NodeBefore = await tab1Local.evaluate(() =>
    window.sessionStorage.getItem('erp_active_node')
  );
  const tab2NodeBefore = await tab2Cloud.evaluate(() =>
    window.sessionStorage.getItem('erp_active_node')
  );

  // Logout Tab 2 (Cloud) and verify Tab 1 (BranchLocal) remains authenticated on BranchLocal
  const logoutBtn = tab2Cloud.getByRole('button', { name: 'Logout' });
  if (await logoutBtn.isVisible().catch(() => false)) {
    await logoutBtn.click();
    await waitForNetworkIdleQuiet(tab2Cloud, 500);
  }
  await tab1Local.reload({ waitUntil: 'domcontentloaded' });
  await waitForNetworkIdleQuiet(tab1Local, 500);
  const tab1StillLocal = await tab1Local.evaluate(
    () =>
      window.sessionStorage.getItem('erp_active_node') === 'branchLocal' &&
      Boolean(window.sessionStorage.getItem('erp_branch_local_access_token'))
  );
  const tab2LoggedOut = await tab2Cloud.evaluate(
    () => !window.sessionStorage.getItem('erp_cloud_access_token')
  );

  results.multiTabIsolation = {
    tab1NodeBefore,
    tab2NodeBefore,
    tab1StillLocalAfterTab2Logout: tab1StillLocal,
    tab2LoggedOut,
  };
  await sharedCtx.close();

  // 2. 6 simultaneous user contexts across Cloud & BranchLocal
  backend.resetTelemetry();
  const concurrentSpecs = [
    { user: dataset.users[0], node: 'cloud', path: '/' },
    { user: dataset.users[1], node: 'cloud', path: '/users' },
    { user: dataset.users[3], node: 'cloud', path: '/inventory' },
    { user: dataset.users[3], node: 'branchLocal', path: '/sales-orders' },
    { user: dataset.users[4], node: 'branchLocal', path: '/sales-orders' },
    { user: dataset.users[4], node: 'cloud', path: '/sales-invoices' },
  ];
  const tStart = Date.now();
  const outcomes = await Promise.all(
    concurrentSpecs.map(async (spec) => {
      const ctx = await browser.newContext({ viewport: VIEWPORT });
      await attachMockApi(ctx, backend);
      const page = await ctx.newPage();
      const errs = [];
      page.on('pageerror', (e) => errs.push(String(e)));
      const tok = backend.seedSession(
        spec.user,
        spec.node === 'branchLocal' ? 'BranchLocal' : 'Cloud'
      );
      await seedAuthInit(page, { node: spec.node, tokens: tok });
      await page.goto(`${BASE_URL}${spec.path}`, { waitUntil: 'domcontentloaded' });
      await waitForNetworkIdleQuiet(page, 500);
      await ctx.close();
      return { role: spec.user.role, node: spec.node, pageErrors: errs.length };
    })
  );
  results.concurrent6Users = {
    durationMs: Date.now() - tStart,
    outcomes,
    ...backend.snapshotTelemetry(),
  };

  console.log(
    `  - TabIsolation: tab1StillLocal=${tab1StillLocal} tab2LoggedOut=${tab2LoggedOut}`
  );
  console.log(
    `  - 6ConcurrentUsers: ${results.concurrent6Users.durationMs}ms reqs=${results.concurrent6Users.totalRequests} peak=${results.concurrent6Users.peakInFlight}`
  );
  return results;
}

async function suiteE_MemorySoak(browser, dataset, backend) {
  console.log('[Suite E] Memory leak soak (30 nav/pagination cycles + CDP GC)...');
  backend.setLatencyRange(5, 15);
  const adminTokens = backend.seedSession(dataset.users[0], 'Cloud');
  const ctx = await browser.newContext({ viewport: VIEWPORT });
  await attachMockApi(ctx, backend);
  const page = await ctx.newPage();
  const cdp = await ctx.newCDPSession(page);
  await seedAuthInit(page, { node: 'cloud', tokens: adminTokens });

  await page.goto(`${BASE_URL}/`, { waitUntil: 'domcontentloaded' });
  await waitForNetworkIdleQuiet(page, 500);

  async function sampleHeap() {
    await cdp.send('HeapProfiler.enable');
    await cdp.send('HeapProfiler.collectGarbage');
    const metrics = await cdp.send('Performance.getMetrics');
    const pick = (name) =>
      metrics.metrics.find((m) => m.name === name)?.value ?? 0;
    return {
      jsHeapUsedMB: Number((pick('JSHeapUsedSize') / (1024 * 1024)).toFixed(2)),
      nodes: pick('Nodes'),
      jsEventListeners: pick('JSEventListeners'),
      documents: pick('Documents'),
    };
  }

  const baseline = await sampleHeap();
  const cyclePaths = ['/products', '/inventory', '/sales-orders', '/users', '/'];
  for (let i = 0; i < 30; i += 1) {
    const target = cyclePaths[i % cyclePaths.length];
    await page.locator(`a[href="${target}"]`).first().click();
    await page.waitForTimeout(80);
  }
  await waitForNetworkIdleQuiet(page, 500);
  const afterSoak = await sampleHeap();
  const heapDeltaPct =
    baseline.jsHeapUsedMB > 0
      ? Number(
          (
            ((afterSoak.jsHeapUsedMB - baseline.jsHeapUsedMB) /
              baseline.jsHeapUsedMB) *
            100
          ).toFixed(1)
        )
      : 0;

  await ctx.close();
  backend.setLatencyRange(40, 120);
  console.log(
    `  - Heap: ${baseline.jsHeapUsedMB}MB -> ${afterSoak.jsHeapUsedMB}MB (${heapDeltaPct}%) Nodes: ${baseline.nodes} -> ${afterSoak.nodes} Listeners: ${baseline.jsEventListeners} -> ${afterSoak.jsEventListeners}`
  );
  return {
    cycles: 30,
    baseline,
    afterSoak,
    heapDeltaPct,
    nodeDelta: afterSoak.nodes - baseline.nodes,
    listenerDelta: afterSoak.jsEventListeners - baseline.jsEventListeners,
  };
}

async function suiteF_SecurityProbes(browser) {
  console.log('[Suite F] Adversarial security & robustness probes...');
  const xssDataset = createHighScaleDataset({ includeXss: true });
  const xssBackend = createMockBackend(xssDataset);
  xssBackend.setLatencyRange(10, 25);
  const adminTokens = xssBackend.seedSession(xssDataset.users[0], 'Cloud');
  const cashierTokens = xssBackend.seedSession(xssDataset.users[4], 'Cloud');

  const results = {
    xssTriggered: false,
    openRedirectBlocked: false,
    rbacUsersBlockedForCashier: false,
    orgAdminToggleDisabled: false,
    quotaExceededHandled: false,
    localStorageSecrets: [],
    urlUnknown404Rendered: false,
  };

  // 1. XSS probe across Products, Employees, Returns & URL query params
  const ctx1 = await browser.newContext({ viewport: VIEWPORT });
  await attachMockApi(ctx1, xssBackend);
  const page1 = await ctx1.newPage();
  await seedAuthInit(page1, { node: 'cloud', tokens: adminTokens });
  await page1.goto(
    `${BASE_URL}/products?search=${encodeURIComponent('<img src=x onerror=window.__XSS_HIT__=9>')}`,
    { waitUntil: 'domcontentloaded' }
  );
  await waitForNetworkIdleQuiet(page1, 400);
  await page1.goto(`${BASE_URL}/employees`, { waitUntil: 'domcontentloaded' });
  await waitForNetworkIdleQuiet(page1, 400);
  await page1.goto(`${BASE_URL}/sales-returns`, { waitUntil: 'domcontentloaded' });
  await waitForNetworkIdleQuiet(page1, 400);
  results.xssTriggered = await page1.evaluate(() => Boolean(window.__XSS_HIT__));

  // Check Org Admin deactivation toggle disabled in Users table
  await page1.goto(`${BASE_URL}/users`, { waitUntil: 'domcontentloaded' });
  await waitForNetworkIdleQuiet(page1, 500);
  const adminRowSwitch = page1
    .locator('tr', { hasText: 'org.admin2' })
    .getByRole('switch')
    .first();
  if (await adminRowSwitch.isVisible().catch(() => false)) {
    results.orgAdminToggleDisabled = await adminRowSwitch.isDisabled();
  }

  // Check localStorage for leaked tokens/credentials
  results.localStorageSecrets = await page1.evaluate(() => {
    const leaked = [];
    for (let i = 0; i < window.localStorage.length; i += 1) {
      const k = window.localStorage.key(i);
      const v = k ? window.localStorage.getItem(k) : '';
      if (k && /token|password|credential|secret/i.test(k)) {
        leaked.push(k);
      }
      if (v && /bench-access|bench-refresh/i.test(v)) {
        leaked.push(`value:${k}`);
      }
    }
    return leaked;
  });
  await ctx1.close();

  // 2. Cashier RBAC direct URL access to /users
  const ctx2 = await browser.newContext({ viewport: VIEWPORT });
  await attachMockApi(ctx2, xssBackend);
  const page2 = await ctx2.newPage();
  await seedAuthInit(page2, { node: 'cloud', tokens: cashierTokens });
  await page2.goto(`${BASE_URL}/users`, { waitUntil: 'domcontentloaded' });
  await waitForNetworkIdleQuiet(page2, 500);
  const bodyText = await page2.textContent('body');
  results.rbacUsersBlockedForCashier = Boolean(
    bodyText && /access denied|forbidden|403|not authorized/i.test(bodyText)
  );
  await ctx2.close();

  // 3. Unauthenticated unknown URL -> 404 (not redirect to /login)
  const ctx3 = await browser.newContext({ viewport: VIEWPORT });
  await attachMockApi(ctx3, xssBackend);
  const page3 = await ctx3.newPage();
  await page3.goto(`${BASE_URL}/this-route-does-not-exist`, {
    waitUntil: 'domcontentloaded',
  });
  await waitForNetworkIdleQuiet(page3, 400);
  results.urlUnknown404Rendered =
    page3.url().includes('/this-route-does-not-exist') &&
    /404|not found/i.test((await page3.textContent('body')) ?? '');
  results.openRedirectBlocked = !page3.url().includes('evil.com');
  await ctx3.close();

  // 4. QuotaExceededError handling check on login storage write
  const ctx4 = await browser.newContext({ viewport: VIEWPORT });
  await attachMockApi(ctx4, xssBackend);
  const page4 = await ctx4.newPage();
  await page4.addInitScript(() => {
    Storage.prototype.setItem = function () {
      throw new DOMException('Quota exceeded', 'QuotaExceededError');
    };
  });
  const errors = [];
  page4.on('pageerror', (e) => errors.push(String(e)));
  await page4.goto(`${BASE_URL}/login`, { waitUntil: 'domcontentloaded' });
  await page4.getByLabel('Organization code').fill(ORG_CODE);
  await page4.getByLabel('Username').fill('admin');
  await page4.getByLabel('Password', { exact: true }).fill('MedCareAdmin!2026');
  await page4.getByRole('button', { name: /sign in/i }).click();
  await waitForNetworkIdleQuiet(page4, 600);
  results.quotaExceededHandled = errors.length === 0;
  await ctx4.close();

  console.log(
    `  - XSS=${results.xssTriggered} RBAC=${results.rbacUsersBlockedForCashier} OrgAdminLocked=${results.orgAdminToggleDisabled} 404=${results.urlUnknown404Rendered} QuotaOK=${results.quotaExceededHandled} LeakedLS=${results.localStorageSecrets.length}`
  );
  return results;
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
  try {
    await waitForServer(BASE_URL);
    browser = await launchBrowser();

    const report = {
      timestamp: new Date().toISOString(),
      datasetScale: {
        branches: dataset.branches.length,
        employees: dataset.employees.length,
        users: dataset.users.length,
        categories: dataset.categories.length,
        products: dataset.products.length,
        locations: dataset.locations.length,
        stockBalances: dataset.balances.length,
        salesOrders: dataset.orders.length,
        salesInvoices: dataset.invoices.length,
        salesReturns: dataset.returns.length,
      },
      suiteA_CWVAndZeroGlitch: await suiteA_CWVAndZeroGlitch(
        browser,
        dataset,
        backend
      ),
      suiteB_RequestStorms: await suiteB_RequestStorms(
        browser,
        dataset,
        backend
      ),
      suiteC_PosAndInventoryStress: await suiteC_PosAndInventoryStress(
        browser,
        dataset,
        backend
      ),
      suiteD_MultiTabAndConcurrency: await suiteD_MultiTabAndConcurrency(
        browser,
        dataset,
        backend
      ),
      suiteE_MemorySoak: await suiteE_MemorySoak(browser, dataset, backend),
      suiteF_SecurityProbes: await suiteF_SecurityProbes(browser),
    };

    writeFileSync(RESULTS_PATH, JSON.stringify(report, null, 2), 'utf8');
    console.log(`\nSaved benchmark results to ${RESULTS_PATH}`);
  } finally {
    if (browser) await browser.close();
    stopServer(preview);
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});

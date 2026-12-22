/**
 * Stateful High-Scale Playwright Route Mock Backend for Task 13 Benchmarks.
 *
 * Intercepts `/api/v1/**` requests directly against the production `dist/`
 * bundle (zero MSW worker needed in production). Tracks exact telemetry:
 *  - totalRequests, perEndpoint counts, in-flight peak, duplicate in-flight
 *  - idempotency keys & replays
 *  - refresh token calls & 401 expiry fault injection
 *  - offline / 503 fault injection & configurable latency jitter
 */

import { ORG_CODE, ORG_ID, NOW_ISO, TODAY_DAY, makeUuid } from './seedData.mjs';

const CORS_HEADERS = {
  'access-control-allow-origin': '*',
  'access-control-allow-methods': 'GET,POST,PUT,PATCH,DELETE,OPTIONS',
  'access-control-allow-headers':
    'authorization,content-type,idempotency-key,x-requested-with',
  'access-control-expose-headers': 'x-trace-id,retry-after',
};

function paginate(items, searchParams) {
  const rawPage = Number(searchParams.get('page') ?? '1');
  const rawSize = Number(searchParams.get('page_size') ?? '25');
  const page = Number.isFinite(rawPage) && rawPage > 0 ? Math.floor(rawPage) : 1;
  const pageSize =
    Number.isFinite(rawSize) && rawSize > 0
      ? Math.min(200, Math.floor(rawSize))
      : 25;
  const start = (page - 1) * pageSize;
  const slice = items.slice(start, start + pageSize);
  const nextCursor =
    start + slice.length < items.length ? String(page + 1) : null;
  return {
    items: slice,
    page,
    page_size: pageSize,
    total_count: items.length,
    next_cursor: nextCursor,
  };
}

function getScopesForRole(role, runtimeMode) {
  const base =
    role === 'Admin'
      ? [
          'user:admin',
          'inventory:read',
          'inventory:write',
          'sales:read',
          'sales:write',
          'return:read',
          'return:write',
        ]
      : role === 'Pharmacist'
        ? [
            'inventory:read',
            'inventory:write',
            'sales:read',
            'sales:write',
            'return:read',
            'return:write',
          ]
        : ['sales:read', 'sales:write', 'return:read'];
  if (role === 'Admin' && runtimeMode === 'Cloud') {
    base.push('sync:retry');
  }
  return base;
}

function toCurrentUser(user, runtimeMode) {
  return {
    user_id: user.user_id,
    employee_id: user.employee_id,
    organization_id: ORG_ID,
    username: user.username,
    role: user.role,
    branch_scope: user.branch_scope,
    branch_ids: user.branch_ids,
    scopes: getScopesForRole(user.role, runtimeMode),
    runtime_mode: runtimeMode,
  };
}

function parseGs1Simple(raw) {
  const cleaned = raw.replace(/\x1d/g, '').trim();
  const parenGtin = cleaned.match(/\(01\)(\d{14})/);
  const rawGtin = cleaned.match(/^01(\d{14})/);
  const gtin = parenGtin?.[1] ?? rawGtin?.[1] ?? null;
  const ean13 = gtin && gtin.startsWith('0') ? gtin.slice(1) : null;
  return { gtin14: gtin, ean13 };
}

export function createMockBackend(dataset) {
  const telemetry = {
    totalRequests: 0,
    peakInFlight: 0,
    duplicateInFlight: [],
    perEndpoint: new Map(),
    refreshCalls: 0,
    idempotencyRecords: [],
    errors5xx: 0,
    errors401: 0,
    requestLog: [],
  };

  let inFlightCount = 0;
  const activeKeys = new Map();
  let latencyRange = [40, 120];
  let offlineMode = false;
  let expireNextBatch = 0;
  let failNext503 = 0;
  let pendingOutboxCount = 3;
  const tokens = new Map(); // accessToken -> { user, runtimeMode, expired }
  const refreshTokens = new Map(); // refreshToken -> { user, runtimeMode }
  const idempotencyStore = new Map(); // key -> responseBody

  function resetTelemetry() {
    telemetry.totalRequests = 0;
    telemetry.peakInFlight = 0;
    telemetry.duplicateInFlight.length = 0;
    telemetry.perEndpoint.clear();
    telemetry.refreshCalls = 0;
    telemetry.idempotencyRecords.length = 0;
    telemetry.errors5xx = 0;
    telemetry.errors401 = 0;
    telemetry.requestLog.length = 0;
  }

  function snapshotTelemetry() {
    const topEndpoints = Array.from(telemetry.perEndpoint.entries())
      .sort((a, b) => b[1] - a[1])
      .slice(0, 12)
      .map(([endpoint, count]) => ({ endpoint, count }));
    return {
      totalRequests: telemetry.totalRequests,
      peakInFlight: telemetry.peakInFlight,
      duplicateInFlightCount: telemetry.duplicateInFlight.length,
      duplicateInFlightSample: telemetry.duplicateInFlight.slice(0, 5),
      refreshCalls: telemetry.refreshCalls,
      errors401: telemetry.errors401,
      errors5xx: telemetry.errors5xx,
      idempotencySubmissions: telemetry.idempotencyRecords.length,
      topEndpoints,
    };
  }

  async function sleepJitter() {
    const [minMs, maxMs] = latencyRange;
    if (maxMs <= 0) return;
    const ms = minMs + Math.floor(Math.random() * Math.max(1, maxMs - minMs));
    await new Promise((r) => setTimeout(r, ms));
  }

  function issueTokenPair(user, runtimeMode) {
    const access = `bench-access-${crypto.randomUUID()}`;
    const refresh = `bench-refresh-${crypto.randomUUID()}`;
    tokens.set(access, { user, runtimeMode, expired: false });
    refreshTokens.set(refresh, { user, runtimeMode });
    return {
      access_token: access,
      access_token_expires_at: new Date(Date.now() + 900_000).toISOString(),
      refresh_token: refresh,
      token_type: 'Bearer',
      issuer: 'pharmacy-erp-bench',
      audience: 'pharmacy-erp-frontend',
      key_id: 'bench-key-1',
      user: toCurrentUser(user, runtimeMode),
    };
  }

  function jsonResponse(route, status, body, extraHeaders = {}) {
    return route.fulfill({
      status,
      contentType: 'application/json',
      headers: { ...CORS_HEADERS, ...extraHeaders },
      body: JSON.stringify(body),
    });
  }

  function errorEnvelope(route, status, code, message, details = []) {
    if (status === 401) telemetry.errors401 += 1;
    if (status >= 500) telemetry.errors5xx += 1;
    return jsonResponse(
      route,
      status,
      {
        error: {
          code,
          message,
          details,
          trace_id: `bench-trace-${Date.now()}`,
        },
      },
      { 'x-trace-id': `bench-trace-${Date.now()}` }
    );
  }

  async function handleRequest(route) {
    const request = route.request();
    const method = request.method();
    if (method === 'OPTIONS') {
      return route.fulfill({ status: 204, headers: CORS_HEADERS });
    }

    const url = new URL(request.url());
    const apiIdx = url.pathname.indexOf('/api/v1');
    const apiPath = apiIdx >= 0 ? url.pathname.slice(apiIdx + 7) : url.pathname;
    const runtimeMode = url.port === '5002' ? 'BranchLocal' : 'Cloud';
    const endpointKey = `${method} ${apiPath}`;
    const inFlightKey = `${method} ${url.origin}${apiPath}${url.search}`;

    telemetry.totalRequests += 1;
    telemetry.perEndpoint.set(
      endpointKey,
      (telemetry.perEndpoint.get(endpointKey) ?? 0) + 1
    );
    telemetry.requestLog.push({
      method,
      path: apiPath,
      search: url.search,
      runtimeMode,
      ts: Date.now(),
    });

    const dupCount = (activeKeys.get(inFlightKey) ?? 0) + 1;
    activeKeys.set(inFlightKey, dupCount);
    if (dupCount > 1) {
      telemetry.duplicateInFlight.push({ key: inFlightKey, count: dupCount });
    }
    inFlightCount += 1;
    if (inFlightCount > telemetry.peakInFlight) {
      telemetry.peakInFlight = inFlightCount;
    }

    try {
      if (offlineMode) {
        await route.abort('internetdisconnected');
        return;
      }

      await sleepJitter();

      if (failNext503 > 0 && !apiPath.startsWith('/auth/')) {
        failNext503 -= 1;
        return errorEnvelope(
          route,
          503,
          'INTERNAL_SERVER_ERROR',
          'Simulated peak-hour transient outage'
        );
      }

      // Public / Auth endpoints
      if (method === 'POST' && apiPath === '/auth/login') {
        const body = request.postDataJSON() ?? {};
        const user =
          dataset.users.find((u) => u.username === body.username) ??
          dataset.users[0];
        if (!user || body.password === 'wrong') {
          return errorEnvelope(
            route,
            401,
            'UNAUTHORIZED',
            'Invalid credentials.'
          );
        }
        return jsonResponse(route, 200, issueTokenPair(user, runtimeMode));
      }

      if (method === 'POST' && apiPath === '/auth/refresh') {
        telemetry.refreshCalls += 1;
        const body = request.postDataJSON() ?? {};
        const entry = refreshTokens.get(body.refresh_token);
        if (!entry) {
          return errorEnvelope(
            route,
            401,
            'UNAUTHORIZED',
            'Refresh token invalid or expired.'
          );
        }
        refreshTokens.delete(body.refresh_token);
        return jsonResponse(
          route,
          200,
          issueTokenPair(entry.user, entry.runtimeMode)
        );
      }

      if (method === 'POST' && apiPath === '/auth/logout') {
        const authHeader = request.headers()['authorization'] ?? '';
        const tok = authHeader.replace(/^Bearer\s+/i, '');
        tokens.delete(tok);
        return route.fulfill({ status: 204, headers: CORS_HEADERS });
      }

      if (method === 'GET' && apiPath === '/local-node/status') {
        return jsonResponse(route, 200, {
          runtime_mode: 'BranchLocal',
          is_enrolled: true,
          organization_id: ORG_ID,
          branch_id: dataset.primaryBranchId,
          branch_code: 'MED-DT',
          branch_name: 'MedCare - Downtown Flagship',
          cloud_base_url: 'http://localhost:5001',
          last_bootstrap_at: NOW_ISO,
          pending_outbox_count: pendingOutboxCount,
        });
      }

      if (method === 'GET' && apiPath === '/canonical/capabilities') {
        return jsonResponse(route, 200, {
          stage: 2,
          runtime_mode: runtimeMode,
          supported_reads: [
            'GET /api/v1/sales-orders',
            'GET /api/v1/sales-invoices',
            'GET /api/v1/sales-returns',
            'GET /api/v1/dashboard/overview',
          ],
          supported_writes: [
            'POST /api/v1/sales-orders',
            'POST /api/v1/sales-orders/{id}/complete',
            'POST /api/v1/sales-returns',
            'POST /api/v1/inventory/adjustments',
          ],
        });
      }

      // Auth check for protected routes
      const authHeader = request.headers()['authorization'] ?? '';
      const bearer = authHeader.replace(/^Bearer\s+/i, '');
      const session = tokens.get(bearer);
      if (!session) {
        return errorEnvelope(
          route,
          401,
          'UNAUTHORIZED',
          'Missing or invalid token.'
        );
      }
      if (session.expired && apiPath !== '/auth/me') {
        return errorEnvelope(
          route,
          401,
          'UNAUTHORIZED',
          'Access token expired.'
        );
      }

      const idempKey = request.headers()['idempotency-key'] ?? null;
      if (idempKey && method !== 'GET') {
        telemetry.idempotencyRecords.push({
          method,
          path: apiPath,
          key: idempKey,
          replayed: idempotencyStore.has(idempKey),
        });
        if (idempotencyStore.has(idempKey)) {
          return jsonResponse(route, 200, idempotencyStore.get(idempKey));
        }
      }

      if (method === 'GET' && apiPath === '/auth/me') {
        return jsonResponse(
          route,
          200,
          toCurrentUser(session.user, runtimeMode)
        );
      }

      if (method === 'POST' && apiPath === '/local-node/sync-now') {
        pendingOutboxCount = 0;
        const result = {
          executed: true,
          skipped_reason: null,
          pushed_count: 3,
          pulled_count: 1,
          failed_count: 0,
          pending_outbox_count: 0,
          last_sync_at: NOW_ISO,
        };
        if (idempKey) idempotencyStore.set(idempKey, result);
        return jsonResponse(route, 200, result);
      }

      if (method === 'GET' && apiPath === '/dashboard/overview') {
        const bId = url.searchParams.get('branch_id');
        return jsonResponse(route, 200, {
          runtime_mode: runtimeMode,
          branch_id: bId || null,
          currency_code: 'EGP',
          as_of_business_date: TODAY_DAY,
          today_sales_count: 42,
          today_gross_sales: 18420.5,
          today_refunded: 340.0,
          today_net_sales: 18080.5,
          month_sales_count: 1120,
          month_gross_sales: 482310.75,
          month_refunded: 9240.25,
          month_net_sales: 473070.5,
          open_draft_orders_count: 40,
          pending_refund_returns_count: 25,
          active_products_count: 1160,
          low_stock_count: 64,
          out_of_stock_count: 19,
          near_expiry_batches_count: 38,
          expired_batches_count: 11,
          pending_sync_outbox_count:
            runtimeMode === 'BranchLocal' ? pendingOutboxCount : 0,
        });
      }

      if (method === 'GET' && apiPath === '/branches') {
        const includeInactive =
          url.searchParams.get('include_inactive') === 'true';
        const q = (url.searchParams.get('search') ?? '').toLowerCase();
        const list = dataset.branches.filter(
          (b) =>
            (includeInactive || b.is_active) &&
            (!q ||
              b.name.toLowerCase().includes(q) ||
              b.branch_code.toLowerCase().includes(q))
        );
        return jsonResponse(route, 200, paginate(list, url.searchParams));
      }

      if (method === 'GET' && apiPath === '/employees') {
        const q = (url.searchParams.get('search') ?? '').toLowerCase();
        const includeInactive =
          url.searchParams.get('include_inactive') !== 'false';
        const list = dataset.employees.filter(
          (e) =>
            (includeInactive || e.is_active) &&
            (!q ||
              e.full_name.toLowerCase().includes(q) ||
              e.employee_no.toLowerCase().includes(q))
        );
        return jsonResponse(route, 200, paginate(list, url.searchParams));
      }

      if (method === 'GET' && apiPath.startsWith('/employees/')) {
        const id = apiPath.split('/')[2];
        const emp = dataset.employees.find((e) => e.employee_id === id);
        if (!emp) {
          return errorEnvelope(route, 404, 'NOT_FOUND', 'Employee not found');
        }
        return jsonResponse(route, 200, emp);
      }

      if (method === 'GET' && apiPath === '/users') {
        const includeInactive =
          url.searchParams.get('include_inactive') !== 'false';
        const bFilter = url.searchParams.get('branch_id');
        const roleFilter = url.searchParams.get('role');
        const list = dataset.users.filter(
          (u) =>
            (includeInactive || u.is_active) &&
            (!bFilter ||
              u.branch_scope === 'ALL' ||
              u.branch_ids.includes(bFilter)) &&
            (!roleFilter || u.role === roleFilter)
        );
        return jsonResponse(route, 200, paginate(list, url.searchParams));
      }

      if (method === 'GET' && apiPath === '/product-categories') {
        return jsonResponse(
          route,
          200,
          paginate(dataset.categories, url.searchParams)
        );
      }

      if (method === 'GET' && apiPath === '/products') {
        const q = (url.searchParams.get('search') ?? '').toLowerCase();
        const catId = url.searchParams.get('category_id');
        const includeInactive =
          url.searchParams.get('include_inactive') === 'true';
        const list = dataset.products.filter(
          (p) =>
            (includeInactive || p.is_active) &&
            (!catId || p.category_id === catId) &&
            (!q ||
              p.name.toLowerCase().includes(q) ||
              p.sku.toLowerCase().includes(q) ||
              (p.barcode ?? '').toLowerCase().includes(q))
        );
        return jsonResponse(route, 200, paginate(list, url.searchParams));
      }

      if (method === 'GET' && apiPath.startsWith('/products/')) {
        const id = apiPath.split('/')[2];
        const prod = dataset.productById.get(id);
        if (!prod) {
          return errorEnvelope(route, 404, 'NOT_FOUND', 'Product not found');
        }
        return jsonResponse(route, 200, prod);
      }

      if (method === 'GET' && apiPath === '/barcodes/resolve') {
        const code = url.searchParams.get('code') ?? '';
        const gs1 = parseGs1Simple(code);
        const prod =
          dataset.barcodeToProduct.get(code) ??
          (gs1.ean13 ? dataset.barcodeToProduct.get(gs1.ean13) : null) ??
          (gs1.gtin14 ? dataset.barcodeToProduct.get(gs1.gtin14) : null) ??
          dataset.products[0];
        return jsonResponse(route, 200, {
          raw_code: code,
          format_type: gs1.gtin14 ? 'GS1_DATAMATRIX' : 'EAN_13',
          gtin_14: gs1.gtin14,
          ean_13: gs1.ean13 ?? prod.barcode,
          batch_number: gs1.gtin14 ? 'LOT-GS1-2701' : null,
          expires_on: gs1.gtin14 ? '2027-12-31' : null,
          serial_number: null,
          product: prod,
          matched_batch: null,
        });
      }

      if (method === 'GET' && apiPath === '/inventory/locations') {
        const bId = url.searchParams.get('branch_id');
        const list = dataset.locations.filter(
          (l) => !bId || l.branch_id === bId
        );
        return jsonResponse(route, 200, paginate(list, url.searchParams));
      }

      if (method === 'GET' && apiPath === '/inventory/batches') {
        const status = url.searchParams.get('status');
        const list = dataset.batches.filter(
          (b) => !status || b.quality_status === status
        );
        return jsonResponse(route, 200, paginate(list, url.searchParams));
      }

      if (method === 'GET' && apiPath === '/inventory/balances') {
        const bId = url.searchParams.get('branch_id') || dataset.primaryBranchId;
        const q = (url.searchParams.get('search') ?? '').toLowerCase();
        const list = dataset.balances.filter(
          (b) =>
            b.branch_id === bId &&
            (!q ||
              b.product_name.toLowerCase().includes(q) ||
              b.product_sku.toLowerCase().includes(q) ||
              b.batch_number.toLowerCase().includes(q))
        );
        return jsonResponse(route, 200, paginate(list, url.searchParams));
      }

      if (method === 'GET' && apiPath === '/inventory/summary') {
        const bId = url.searchParams.get('branch_id') || dataset.primaryBranchId;
        const pId = url.searchParams.get('product_id') ?? '';
        const lots =
          dataset.summaryByBranchProduct.get(`${bId}:${pId}`) ?? [];
        const totalOnHand = lots.reduce((s, l) => s + l.on_hand_qty_base, 0);
        const totalAvail = lots.reduce((s, l) => s + l.available_qty_base, 0);
        const prod = dataset.productById.get(pId) ?? dataset.products[0];
        return jsonResponse(route, 200, {
          organization_id: ORG_ID,
          branch_id: bId,
          product_id: pId || prod.product_id,
          base_uom_code: prod.base_uom_code,
          total_on_hand_qty_base: totalOnHand,
          total_available_qty_base: totalAvail,
          weighted_average_unit_cost_base: lots[0]?.average_unit_cost ?? 10,
          locations_and_lots: lots,
        });
      }

      if (method === 'GET' && apiPath === '/inventory/transactions') {
        const bId = url.searchParams.get('branch_id') || dataset.primaryBranchId;
        const list = dataset.transactions.filter((t) => t.branch_id === bId);
        return jsonResponse(route, 200, paginate(list, url.searchParams));
      }

      if (method === 'GET' && apiPath === '/sales-orders') {
        const bId = url.searchParams.get('branch_id');
        const status = url.searchParams.get('status');
        const list = dataset.orders.filter(
          (o) =>
            (!bId || o.branch_id === bId) &&
            (!status || o.order_status === status)
        );
        return jsonResponse(route, 200, paginate(list, url.searchParams));
      }

      if (method === 'POST' && apiPath === '/sales-orders') {
        const body = request.postDataJSON() ?? {};
        const orderId = makeUuid(9900, dataset.orders.length + 1);
        const lineItems = (body.lines ?? []).map((l, idx) => {
          const prod =
            dataset.productById.get(l.product_id) ?? dataset.products[0];
          const uom =
            prod.uoms.find((u) => u.product_uom_id === l.product_uom_id) ??
            prod.uoms[0];
          const qty = Number(l.entered_qty ?? 1);
          const unitPrice = uom.sale_unit_price ?? 10;
          const lineTotal = Number((qty * unitPrice).toFixed(2));
          return {
            order_line_id: makeUuid(9910, idx + 1),
            product_id: prod.product_id,
            product_sku: prod.sku,
            product_name: prod.name,
            product_uom_id: uom.product_uom_id,
            uom_code: uom.uom_code,
            entered_qty: qty,
            conversion_snapshot: uom.conversion_to_base,
            quantity_base: qty * uom.conversion_to_base,
            unit_price_snapshot: unitPrice,
            discount_amount: 0,
            tax_rate_snapshot: 0,
            tax_amount_snapshot: 0,
            line_total: lineTotal,
          };
        });
        const total = lineItems.reduce((s, l) => s + l.line_total, 0);
        const created = {
          sales_order_id: orderId,
          organization_id: ORG_ID,
          branch_id: body.branch_id || dataset.primaryBranchId,
          created_by_employee_id: session.user.employee_id,
          created_by_employee_name: 'Admin Member 1',
          order_no: `SO-BENCH-${dataset.orders.length + 1}`,
          channel: 'POS',
          order_status: 'DRAFT',
          currency_code: 'EGP',
          estimated_subtotal: total,
          estimated_discount_total: 0,
          estimated_tax_total: 0,
          estimated_grand_total: total,
          idempotency_key: idempKey ?? 'bench-idemp-default-000000',
          created_at: NOW_ISO,
          completed_at: null,
          lines: lineItems,
        };
        dataset.orders.unshift(created);
        if (idempKey) idempotencyStore.set(idempKey, created);
        return jsonResponse(route, 201, created);
      }

      if (method === 'GET' && apiPath === '/sales-invoices/summary') {
        return jsonResponse(route, 200, {
          currency_code: 'EGP',
          invoice_count: dataset.invoices.length,
          gross_sales: 145000,
          total_subtotal: 127193,
          total_discount: 0,
          total_tax: 17807,
          total_paid: 145000,
          total_refunded: 4200,
          net_sales: 140800,
          returns_count: dataset.returns.length,
          pending_refund_returns_count: 25,
          pending_refund_amount: 1200,
        });
      }

      if (method === 'GET' && apiPath === '/sales-invoices') {
        const bId = url.searchParams.get('branch_id');
        const list = dataset.invoices.filter(
          (inv) => !bId || inv.branch_id === bId
        );
        return jsonResponse(route, 200, paginate(list, url.searchParams));
      }

      if (method === 'GET' && apiPath === '/sales-returns') {
        const bId = url.searchParams.get('branch_id');
        const list = dataset.returns.filter(
          (r) => !bId || r.branch_id === bId
        );
        return jsonResponse(route, 200, paginate(list, url.searchParams));
      }

      if (method === 'GET' && apiPath === '/sales-returns/eligible-approvers') {
        return jsonResponse(
          route,
          200,
          dataset.employees.slice(0, 10).map((e) => ({
            employee_id: e.employee_id,
            full_name: e.full_name,
            role: e.job_title,
          }))
        );
      }

      return jsonResponse(route, 200, { items: [], page: 1, page_size: 25, total_count: 0, next_cursor: null });
    } finally {
      inFlightCount -= 1;
      const cur = (activeKeys.get(inFlightKey) ?? 1) - 1;
      if (cur <= 0) activeKeys.delete(inFlightKey);
      else activeKeys.set(inFlightKey, cur);
    }
  }

  return {
    handleRequest,
    resetTelemetry,
    snapshotTelemetry,
    setLatencyRange: (minMs, maxMs) => {
      latencyRange = [minMs, maxMs];
    },
    setOfflineMode: (value) => {
      offlineMode = Boolean(value);
    },
    triggerExpireNext: () => {
      for (const entry of tokens.values()) {
        entry.expired = true;
      }
    },
    triggerFail503Next: (count) => {
      failNext503 = count;
    },
    seedSession: (user, runtimeMode = 'Cloud') => issueTokenPair(user, runtimeMode),
    getTelemetry: () => telemetry,
    getOrgCode: () => ORG_CODE,
  };
}

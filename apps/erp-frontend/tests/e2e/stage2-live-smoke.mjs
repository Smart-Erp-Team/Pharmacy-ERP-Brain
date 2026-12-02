#!/usr/bin/env node
/**
 * Stage 2 Live Backend Smoke Check (Zero MSW / Zero Service Worker / Zero Mock Session)
 * Reads LIVE_API_BASE_URL, LIVE_ORG_CODE, LIVE_USERNAME, LIVE_PASSWORD,
 * and optional LIVE_EXPECTED_RUNTIME (Cloud | BranchLocal) from process.env only.
 */
const USAGE =
  'Usage: node tests/e2e/stage2-live-smoke.mjs [--help]\n' +
  'Required env: LIVE_API_BASE_URL, LIVE_ORG_CODE, LIVE_USERNAME, LIVE_PASSWORD\n' +
  'Optional env: LIVE_EXPECTED_RUNTIME=Cloud|BranchLocal';

if (process.argv.includes('--help') || process.argv.includes('-h')) {
  console.log(USAGE);
  process.exit(0);
}

const req = [
  'LIVE_API_BASE_URL',
  'LIVE_ORG_CODE',
  'LIVE_USERNAME',
  'LIVE_PASSWORD',
];
const missing = req.filter((k) => !process.env[k]?.trim());
const expectedRuntime = process.env.LIVE_EXPECTED_RUNTIME?.trim() || null;
const badRuntime =
  expectedRuntime &&
  expectedRuntime !== 'Cloud' &&
  expectedRuntime !== 'BranchLocal';

if (missing.length > 0 || badRuntime) {
  const msg =
    missing.length > 0
      ? `Missing env vars: ${missing.join(', ')}\n${USAGE}`
      : `Invalid LIVE_EXPECTED_RUNTIME="${expectedRuntime}". Expected Cloud or BranchLocal.`;
  console.error(msg);
  process.exit(1);
}

const baseUrl = process.env.LIVE_API_BASE_URL.trim().replace(/\/+$/, '');
const assert = (cond, msg) => {
  if (!cond) throw new Error(msg);
};

async function apiJson(path, { method = 'GET', token, body } = {}) {
  const headers = { Accept: 'application/json' };
  if (token) headers.Authorization = `Bearer ${token}`;
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  const res = await fetch(`${baseUrl}${path}`, {
    method,
    headers,
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
  const json = await res.json().catch(() => null);
  if (!res.ok) {
    const code = json?.error?.code ? ` (${json.error.code})` : '';
    throw new Error(`${method} ${path} failed with HTTP ${res.status}${code}`);
  }
  return json;
}

let accessToken = null;
let refreshToken = null;

try {
  const caps = await apiJson('/canonical/capabilities');
  assert(caps?.stage === 2, `Expected stage === 2, got ${String(caps?.stage)}`);
  const rt = caps?.runtime_mode;
  assert(rt === 'Cloud' || rt === 'BranchLocal', `Bad runtime: ${rt}`);
  if (expectedRuntime)
    assert(rt === expectedRuntime, `Expected ${expectedRuntime}, got ${rt}`);

  const reads = Array.isArray(caps.supported_reads) ? caps.supported_reads : [];
  const writes = Array.isArray(caps.supported_writes)
    ? caps.supported_writes
    : [];
  if (rt === 'Cloud') {
    for (const r of ['products', 'inventory', 'sales', 'orders', 'returns'])
      assert(reads.includes(r), `Missing read: ${r}`);
    for (const w of ['configuration.products', 'configuration.reorder-rules'])
      assert(writes.includes(w), `Missing write: ${w}`);
  } else {
    assert(reads.length === 0 && writes.length === 0, 'BranchLocal must be []');
  }

  const login = await apiJson('/auth/login', {
    method: 'POST',
    body: {
      organization_code: process.env.LIVE_ORG_CODE.trim(),
      username: process.env.LIVE_USERNAME.trim(),
      password: process.env.LIVE_PASSWORD,
    },
  });
  assert(
    typeof login?.access_token === 'string' && login.access_token,
    'No token'
  );
  accessToken = login.access_token;
  refreshToken =
    typeof login?.refresh_token === 'string' ? login.refresh_token : null;

  const me = await apiJson('/auth/me', { token: accessToken });
  assert(me?.runtime_mode === rt, `Auth runtime ${me?.runtime_mode} != ${rt}`);
  const scopes = Array.isArray(me?.scopes) ? me.scopes : [];
  assert(
    scopes.includes('return:read') && scopes.includes('return:write'),
    'Missing Stage 2 return scopes in /auth/me'
  );

  const counts = {};
  for (const ep of ['sales-orders', 'sales-invoices', 'sales-returns']) {
    const page = await apiJson(`/${ep}?page=1&page_size=5`, {
      token: accessToken,
    });
    assert(
      Array.isArray(page?.items) && typeof page?.total_count === 'number',
      `Invalid PagedResult from /${ep}`
    );
    counts[ep] = page.total_count;
  }

  console.log(
    JSON.stringify(
      {
        status: 'PASS',
        base_url: baseUrl,
        stage: caps.stage,
        runtime_mode: rt,
        supported_reads: reads,
        supported_writes: writes,
        user_role: me.role,
        branch_scope: me.branch_scope,
        scopes,
        counts,
      },
      null,
      2
    )
  );
} catch (err) {
  console.error(`FAIL: ${err instanceof Error ? err.message : String(err)}`);
  process.exitCode = 1;
} finally {
  if (accessToken && refreshToken) {
    await apiJson('/auth/logout', {
      method: 'POST',
      token: accessToken,
      body: { refresh_token: refreshToken },
    }).catch(() => {});
  }
}

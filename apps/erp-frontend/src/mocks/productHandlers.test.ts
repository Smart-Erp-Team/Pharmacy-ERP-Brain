/** @vitest-environment jsdom */
import { setupServer } from 'msw/node';
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
} from 'vitest';
import { normalizeResolvedBarcode } from '../lib/api/catalogInventoryNormalizers';
import {
  isPlainRecord,
  normalizeApiErrorEnvelope,
} from '../lib/api/normalizers';
import type { NormalizedApiErrorEnvelope } from '../types/api';
import {
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  setMockCapabilities,
} from './handlers';
import { MOCK_BATCH_IDS, resetMockInventory } from './inventoryHandlers';
import {
  MOCK_BRANCH_IDS,
  MOCK_PRODUCT_IDS,
  resetMockCatalog,
} from './productHandlers';

const BASE_URL = 'http://localhost:5001/api/v1';
const server = setupServer(...handlers);

async function requestJson(
  url: string,
  options: {
    method?: string;
    token?: string;
    body?: unknown;
  } = {}
): Promise<Response> {
  const headers = new Headers();
  if (options.token) {
    headers.set('Authorization', `Bearer ${options.token}`);
  }
  let body: string | undefined;
  if (options.body !== undefined) {
    headers.set('Content-Type', 'application/json');
    body = JSON.stringify(options.body);
  }
  return fetch(url, {
    method: options.method ?? 'GET',
    headers,
    body,
  });
}

async function loginAs(username = 'admin@medcare.test'): Promise<string> {
  const response = await requestJson(`${BASE_URL}/auth/login`, {
    method: 'POST',
    body: {
      organization_code: 'MEDCARE',
      username,
      password: 'password123',
    },
  });
  expect(response.status).toBe(200);
  const payload: unknown = await response.json();
  if (!isPlainRecord(payload) || typeof payload.access_token !== 'string') {
    throw new Error('Expected access_token in login response.');
  }
  return payload.access_token;
}

async function readErrorEnvelope(
  response: Response
): Promise<NormalizedApiErrorEnvelope> {
  const envelope = normalizeApiErrorEnvelope(await response.json());
  if (!envelope) {
    throw new Error('Expected NormalizedApiErrorEnvelope response.');
  }
  return envelope;
}

describe('productHandlers (MSW GET /api/v1/products/resolve-barcode)', () => {
  beforeAll(() => {
    server.listen({ onUnhandledRequest: 'error' });
  });

  afterAll(() => {
    server.close();
  });

  beforeEach(() => {
    resetMockAuth();
    resetMockCapabilities();
    resetMockCatalog();
    resetMockInventory();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
  });

  afterEach(() => {
    server.resetHandlers();
    resetMockAuth();
    resetMockCapabilities();
    resetMockCatalog();
    resetMockInventory();
  });

  it('rejects unauthenticated and invalid-token requests with 401 UNAUTHORIZED', async () => {
    const missingToken = await requestJson(
      `${BASE_URL}/products/resolve-barcode?code=6221001000019`
    );
    expect(missingToken.status).toBe(401);
    const missingErr = await readErrorEnvelope(missingToken);
    expect(missingErr.error.code).toBe('UNAUTHORIZED');

    await loginAs();
    const badToken = await requestJson(
      `${BASE_URL}/products/resolve-barcode?code=6221001000019`,
      { token: 'invalid-token' }
    );
    expect(badToken.status).toBe(401);
    const badErr = await readErrorEnvelope(badToken);
    expect(badErr.error.code).toBe('UNAUTHORIZED');
  });

  it('returns 422 VALIDATION_ERROR for missing or blank code and invalid branch_id', async () => {
    const token = await loginAs();

    const missingCode = await requestJson(
      `${BASE_URL}/products/resolve-barcode`,
      { token }
    );
    expect(missingCode.status).toBe(422);
    const missingErr = await readErrorEnvelope(missingCode);
    expect(missingErr.error.code).toBe('VALIDATION_ERROR');
    expect(missingErr.error.details).toEqual(
      expect.arrayContaining([expect.objectContaining({ field: 'code' })])
    );

    const blankCode = await requestJson(
      `${BASE_URL}/products/resolve-barcode?code=%20%20%20`,
      { token }
    );
    expect(blankCode.status).toBe(422);
    const blankErr = await readErrorEnvelope(blankCode);
    expect(blankErr.error.code).toBe('VALIDATION_ERROR');
    expect(blankErr.error.details).toEqual(
      expect.arrayContaining([expect.objectContaining({ field: 'code' })])
    );

    const badBranch = await requestJson(
      `${BASE_URL}/products/resolve-barcode?code=6221001000019&branch_id=not-a-uuid`,
      { token }
    );
    expect(badBranch.status).toBe(422);
    const branchErr = await readErrorEnvelope(badBranch);
    expect(branchErr.error.details).toEqual(
      expect.arrayContaining([expect.objectContaining({ field: 'branch_id' })])
    );
  });

  it('parses ]d2 GS1 DataMatrix with YYMM00 end-of-month, FNC1 \\u001D, and resolves product + matched_batch', async () => {
    const token = await loginAs();
    const rawCode =
      ']d201062210010000191727120010MEDCARE-LOT-2601\u001D21SER-998877';
    const params = new URLSearchParams({
      code: rawCode,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });

    const response = await requestJson(
      `${BASE_URL}/products/resolve-barcode?${params.toString()}`,
      { token }
    );
    expect(response.status).toBe(200);
    const resolved = normalizeResolvedBarcode(
      await response.json(),
      '/products/resolve-barcode'
    );

    expect(resolved.raw_code).toBe(rawCode);
    expect(resolved.format).toBe('GS1_DATAMATRIX');
    expect(resolved.gtin14).toBe('06221001000019');
    expect(resolved.ean13).toBe('6221001000019');
    expect(resolved.expires_on).toBe('2027-12-31');
    expect(resolved.batch_number).toBe('MEDCARE-LOT-2601');
    expect(resolved.serial_number).toBe('SER-998877');
    expect(resolved.product?.product_id).toBe(MOCK_PRODUCT_IDS.AUGMENTIN_1G);
    expect(resolved.matched_batch?.batch_id).toBe(
      MOCK_BATCH_IDS.MEDCARE_LOT_2601
    );

    // Leap year YYMM00 (280200 -> 2028-02-29) and arbitrary AI order with ]C1
    const leapRaw =
      ']C117280200010622100100002610MEDCARE-PAN-01\u001D21SN-LEAP';
    const leapParams = new URLSearchParams({ code: leapRaw });
    const leapRes = await requestJson(
      `${BASE_URL}/products/resolve-barcode?${leapParams.toString()}`,
      { token }
    );
    expect(leapRes.status).toBe(200);
    const leapResolved = normalizeResolvedBarcode(await leapRes.json());
    expect(leapResolved.format).toBe('GS1_DATAMATRIX');
    expect(leapResolved.expires_on).toBe('2028-02-29');
    expect(leapResolved.gtin14).toBe('06221001000026');
    expect(leapResolved.ean13).toBe('6221001000026');
    expect(leapResolved.batch_number).toBe('MEDCARE-PAN-01');
    expect(leapResolved.serial_number).toBe('SN-LEAP');
    expect(leapResolved.product?.product_id).toBe(
      MOCK_PRODUCT_IDS.PANADOL_EXTRA
    );
    expect(leapResolved.matched_batch?.batch_id).toBe(
      MOCK_BATCH_IDS.MEDCARE_PAN_01
    );
  });

  it('parses parenthesized GS1 (01)(17)(10)(21) and handles unknown lot with matched_batch: null', async () => {
    const token = await loginAs();
    const rawCode = '(01)06221001000019(17)270200(10)NEW-LOT-99(21)SER-42';
    const params = new URLSearchParams({ code: rawCode });

    const response = await requestJson(
      `${BASE_URL}/products/resolve-barcode?${params.toString()}`,
      { token }
    );
    expect(response.status).toBe(200);
    const resolved = normalizeResolvedBarcode(await response.json());

    expect(resolved.format).toBe('GS1_DATAMATRIX');
    expect(resolved.gtin14).toBe('06221001000019');
    expect(resolved.ean13).toBe('6221001000019');
    expect(resolved.expires_on).toBe('2027-02-28');
    expect(resolved.batch_number).toBe('NEW-LOT-99');
    expect(resolved.serial_number).toBe('SER-42');
    expect(resolved.product?.product_id).toBe(MOCK_PRODUCT_IDS.AUGMENTIN_1G);
    expect(resolved.matched_batch).toBeNull();
  });

  it('resolves GTIN_14, EAN_13, and RAW SKU codes accurately', async () => {
    const token = await loginAs();

    // GTIN-14 with leading 0 -> derives EAN-13
    const gtinRes = await requestJson(
      `${BASE_URL}/products/resolve-barcode?code=06221001000026`,
      { token }
    );
    expect(gtinRes.status).toBe(200);
    const gtinResolved = normalizeResolvedBarcode(await gtinRes.json());
    expect(gtinResolved.format).toBe('GTIN_14');
    expect(gtinResolved.gtin14).toBe('06221001000026');
    expect(gtinResolved.ean13).toBe('6221001000026');
    expect(gtinResolved.product?.product_id).toBe(
      MOCK_PRODUCT_IDS.PANADOL_EXTRA
    );
    expect(gtinResolved.matched_batch).toBeNull();

    // EAN-13 -> derives GTIN-14
    const eanRes = await requestJson(
      `${BASE_URL}/products/resolve-barcode?code=6221001000019`,
      { token }
    );
    expect(eanRes.status).toBe(200);
    const eanResolved = normalizeResolvedBarcode(await eanRes.json());
    expect(eanResolved.format).toBe('EAN_13');
    expect(eanResolved.ean13).toBe('6221001000019');
    expect(eanResolved.gtin14).toBe('06221001000019');
    expect(eanResolved.product?.product_id).toBe(MOCK_PRODUCT_IDS.AUGMENTIN_1G);

    // RAW SKU (case-insensitive)
    const skuRes = await requestJson(
      `${BASE_URL}/products/resolve-barcode?code=med-vit-d3`,
      { token }
    );
    expect(skuRes.status).toBe(200);
    const skuResolved = normalizeResolvedBarcode(await skuRes.json());
    expect(skuResolved.format).toBe('RAW');
    expect(skuResolved.gtin14).toBeNull();
    expect(skuResolved.ean13).toBeNull();
    expect(skuResolved.product?.product_id).toBe(MOCK_PRODUCT_IDS.VITAMIN_D3);
  });

  it('returns graceful 200 OK with product: null for unknown codes and inactive products, and preserves /products/:id routing', async () => {
    const token = await loginAs();

    // Unmatched GTIN-14 without leading 0
    const unknownGtin = await requestJson(
      `${BASE_URL}/products/resolve-barcode?code=16229999999999`,
      { token }
    );
    expect(unknownGtin.status).toBe(200);
    const unknownGtinBody = normalizeResolvedBarcode(await unknownGtin.json());
    expect(unknownGtinBody.format).toBe('GTIN_14');
    expect(unknownGtinBody.gtin14).toBe('16229999999999');
    expect(unknownGtinBody.ean13).toBeNull();
    expect(unknownGtinBody.product).toBeNull();
    expect(unknownGtinBody.matched_batch).toBeNull();

    // Inactive product SKU must NOT match
    const inactiveRes = await requestJson(
      `${BASE_URL}/products/resolve-barcode?code=MED-OLD-01`,
      { token }
    );
    expect(inactiveRes.status).toBe(200);
    const inactiveBody = normalizeResolvedBarcode(await inactiveRes.json());
    expect(inactiveBody.format).toBe('RAW');
    expect(inactiveBody.product).toBeNull();
    expect(inactiveBody.matched_batch).toBeNull();

    // Existing GET /products/:id route still functions
    const detailRes = await requestJson(
      `${BASE_URL}/products/${MOCK_PRODUCT_IDS.AUGMENTIN_1G}`,
      { token }
    );
    expect(detailRes.status).toBe(200);
  });
});

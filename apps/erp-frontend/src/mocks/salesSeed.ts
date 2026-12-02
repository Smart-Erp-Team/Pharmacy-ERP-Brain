/**
 * Pharmacy ERP — Stage 2 POS Sales, Invoices & Returns Mock Seed + Runtime Context
 *
 * Provides:
 *  - Shared MSW capabilities (`stage: 1 | 2`, `runtime_mode: Cloud | BranchLocal`)
 *    and mock auth session context (Stage 1 backward-compatible defaults).
 *  - Coherent in-memory Stage 2 POS dataset linking existing Stage 1 branch,
 *    product, UOM, location, batch, and employee IDs across orders, invoices,
 *    payments, FEFO batch splits, stock movements, and sales returns.
 */

import authTokenPair from '@contracts/fixtures/auth-token-pair.json';
import currentUserContext from '@contracts/fixtures/current-user-context.json';
import {
  isErpRuntimeMode,
  isErpStage,
  isPlainRecord,
  normalizeCurrentUser,
} from '../lib/api/normalizers';
import type {
  BranchScope,
  CanonicalCapabilitiesDto,
  ErpRuntimeMode,
  ErpStage,
  InventoryLocation,
  NormalizedCurrentUser,
  PermissionScope,
  Product,
  ProductUom,
  SalesInvoice,
  SalesOrder,
  SalesReturn,
  SalesReturnDetail,
  SalesReturnLine,
  StockBalance,
  UserRole,
} from '../types/api';
import { MOCK_BRANCH_IDS } from './branchHandlers';
import { INITIAL_EMPLOYEES } from './employeeHandlers';
import {
  INITIAL_BALANCES,
  INITIAL_LOCATIONS,
  MOCK_BATCH_IDS,
  MOCK_LOCATION_IDS,
} from './inventoryHandlers';
import {
  INITIAL_PRODUCTS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  ORGANIZATION_ID,
} from './productHandlers';

export {
  MOCK_BATCH_IDS,
  MOCK_BRANCH_IDS,
  MOCK_LOCATION_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  ORGANIZATION_ID,
};

// ---------------------------------------------------------------------------
// Rounding & Organization Business Date helpers (Africa/Cairo)
// ---------------------------------------------------------------------------

export const MOCK_ORG_TIME_ZONE = 'Africa/Cairo';
export const MOCK_CURRENCY_CODE = 'EGP';

/**
 * Deterministic MidpointRounding.AwayFromZero matching .NET backend calculations.
 */
export function roundAwayFromZero(value: number, decimals = 2): number {
  if (value === 0 || !Number.isFinite(value)) {
    return 0;
  }
  const factor = 10 ** decimals;
  const sign = value < 0 ? -1 : 1;
  const scaled = Math.abs(value) * factor;
  const rounded = sign * (Math.floor(scaled + 0.5 + 1e-12) / factor);
  return Object.is(rounded, -0) ? 0 : rounded;
}

/**
 * Formats an instant into YYYY-MM-DD in the organization IANA timezone (`Africa/Cairo`).
 */
export function toOrgBusinessDate(
  date: Date | string,
  timeZone = MOCK_ORG_TIME_ZONE
): string {
  const parsed = typeof date === 'string' ? new Date(date) : date;
  const parts = new Intl.DateTimeFormat('en-US', {
    timeZone,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).formatToParts(parsed);

  const year = parts.find((part) => part.type === 'year')?.value ?? '1970';
  const month = parts.find((part) => part.type === 'month')?.value ?? '01';
  const day = parts.find((part) => part.type === 'day')?.value ?? '01';
  return `${year}-${month}-${day}`;
}

/**
 * Whole calendar day difference between two `YYYY-MM-DD` dates (`endDate - startDate`).
 */
export function daysBetweenBusinessDates(
  startDate: string,
  endDate: string
): number {
  const [sy, sm, sd] = startDate.split('-').map(Number);
  const [ey, em, ed] = endDate.split('-').map(Number);
  const startUtc = Date.UTC(sy ?? 1970, (sm ?? 1) - 1, sd ?? 1);
  const endUtc = Date.UTC(ey ?? 1970, (em ?? 1) - 1, ed ?? 1);
  return Math.round((endUtc - startUtc) / (24 * 60 * 60 * 1000));
}

function daysAgoIso(daysAgo: number, hourUtc = 10, minuteUtc = 0): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() - daysAgo);
  date.setUTCHours(hourUtc, minuteUtc, 0, 0);
  return date.toISOString();
}

// ---------------------------------------------------------------------------
// Shared MSW Capabilities Context (Stage 1 default + Stage 2 / Runtime toggle)
// ---------------------------------------------------------------------------

export const CAPABILITIES_SESSION_KEY = 'erp.msw.capabilities';

const STAGE1_CLOUD_READS = [
  'canonical.products',
  'canonical.inventory',
] as const;

const STAGE2_CLOUD_READS = [
  'canonical.products',
  'canonical.inventory',
  'canonical.sales',
  'canonical.orders',
  'canonical.returns',
] as const;

const CLOUD_WRITES = [
  'canonical.configuration.products',
  'canonical.configuration.reorder_rules',
] as const;

export interface MockCapabilitiesOverride {
  stage?: ErpStage;
  runtime_mode?: ErpRuntimeMode;
}

let memoryCapabilitiesOverride: {
  stage: ErpStage;
  runtime_mode: ErpRuntimeMode;
} | null = null;

function readSessionStorageItem(key: string): string | null {
  if (typeof sessionStorage === 'undefined') {
    return null;
  }
  try {
    return sessionStorage.getItem(key);
  } catch {
    return null;
  }
}

function writeSessionStorageItem(key: string, value: string): void {
  if (typeof sessionStorage === 'undefined') {
    return;
  }
  try {
    sessionStorage.setItem(key, value);
  } catch {
    // Ignore storage quota or restricted-environment errors in mock helpers.
  }
}

function removeSessionStorageItem(key: string): void {
  if (typeof sessionStorage === 'undefined') {
    return;
  }
  try {
    sessionStorage.removeItem(key);
  } catch {
    // Ignore storage errors in restricted environments.
  }
}

function readEnvDefaultCapabilities(): {
  stage: ErpStage;
  runtime_mode: ErpRuntimeMode;
} {
  const envRecord: Record<string, unknown> = import.meta.env;
  const rawStage = envRecord.VITE_MSW_STAGE;
  const rawRuntime = envRecord.VITE_MSW_RUNTIME;

  let stage: ErpStage = 1;
  if (rawStage === 2 || rawStage === '2') {
    stage = 2;
  } else if (rawStage === 1 || rawStage === '1') {
    stage = 1;
  }

  let runtimeMode: ErpRuntimeMode = 'Cloud';
  if (isErpRuntimeMode(rawRuntime)) {
    runtimeMode = rawRuntime;
  }

  return { stage, runtime_mode: runtimeMode };
}

function parseCapabilitiesOverride(
  raw: string | null
): MockCapabilitiesOverride | null {
  if (!raw) {
    return null;
  }
  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch {
    return null;
  }
  if (!isPlainRecord(parsed)) {
    return null;
  }
  const stage = isErpStage(parsed.stage) ? parsed.stage : undefined;
  const runtime_mode = isErpRuntimeMode(parsed.runtime_mode)
    ? parsed.runtime_mode
    : undefined;

  if (stage === undefined && runtime_mode === undefined) {
    return null;
  }
  return { stage, runtime_mode };
}

export function buildCapabilitiesDto(
  stage: ErpStage,
  runtimeMode: ErpRuntimeMode
): CanonicalCapabilitiesDto {
  if (runtimeMode === 'BranchLocal') {
    return {
      stage,
      runtime_mode: 'BranchLocal',
      supported_reads: [],
      supported_writes: [],
    };
  }

  return {
    stage,
    runtime_mode: 'Cloud',
    supported_reads:
      stage === 2 ? [...STAGE2_CLOUD_READS] : [...STAGE1_CLOUD_READS],
    supported_writes: [...CLOUD_WRITES],
  };
}

export function getMockCapabilities(): CanonicalCapabilitiesDto {
  const defaults = readEnvDefaultCapabilities();

  if (typeof sessionStorage !== 'undefined') {
    const fromStorage = parseCapabilitiesOverride(
      readSessionStorageItem(CAPABILITIES_SESSION_KEY)
    );
    if (fromStorage) {
      return buildCapabilitiesDto(
        fromStorage.stage ?? defaults.stage,
        fromStorage.runtime_mode ?? defaults.runtime_mode
      );
    }
  }

  if (memoryCapabilitiesOverride) {
    return buildCapabilitiesDto(
      memoryCapabilitiesOverride.stage,
      memoryCapabilitiesOverride.runtime_mode
    );
  }

  return buildCapabilitiesDto(defaults.stage, defaults.runtime_mode);
}

export function setMockCapabilities(
  override: MockCapabilitiesOverride
): CanonicalCapabilitiesDto {
  const defaults = readEnvDefaultCapabilities();
  const next = {
    stage: override.stage ?? defaults.stage,
    runtime_mode: override.runtime_mode ?? defaults.runtime_mode,
  };
  memoryCapabilitiesOverride = next;
  writeSessionStorageItem(CAPABILITIES_SESSION_KEY, JSON.stringify(next));
  return buildCapabilitiesDto(next.stage, next.runtime_mode);
}

export function resetMockCapabilities(): void {
  memoryCapabilitiesOverride = null;
  removeSessionStorageItem(CAPABILITIES_SESSION_KEY);
}

// ---------------------------------------------------------------------------
// Shared Mock Users & Auth Session Context
// ---------------------------------------------------------------------------

export const AUTH_SESSION_KEY = 'erp.msw.auth-session';
export const ENROLLED_BRANCH_ID = MOCK_BRANCH_IDS.DOWNTOWN;

export const ADMIN_MOCK_USER: NormalizedCurrentUser = normalizeCurrentUser(
  currentUserContext,
  '@contracts/fixtures/current-user-context.json'
);

export const PHARMACIST_MOCK_USER: NormalizedCurrentUser = normalizeCurrentUser(
  authTokenPair.user,
  '@contracts/fixtures/auth-token-pair.json'
);

export const CASHIER_MOCK_USER: NormalizedCurrentUser = {
  user_id: '11111111-4444-4111-8111-000000000008',
  employee_id: '11111111-3333-4111-8111-000000000008',
  organization_id: ORGANIZATION_ID,
  username: 'cashier',
  role: 'Cashier',
  branch_scope: 'ASSIGNED',
  branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
  scopes: ['inventory:read', 'sales:read', 'sales:write'],
  runtime_mode: 'Cloud',
};

export interface MockAuthSessionRecord {
  access_token: string;
  refresh_token: string;
  username: string;
  baseUser: NormalizedCurrentUser;
}

let memoryAuthSession: string | null = null;

export function findBaseMockUserByUsername(
  username: string
): NormalizedCurrentUser | null {
  const normalized = username.trim().toLowerCase();
  if (normalized === PHARMACIST_MOCK_USER.username.toLowerCase()) {
    return PHARMACIST_MOCK_USER;
  }
  if (
    normalized === CASHIER_MOCK_USER.username.toLowerCase() ||
    normalized === 'cashier@medcare.test'
  ) {
    return CASHIER_MOCK_USER;
  }
  if (normalized === ADMIN_MOCK_USER.username.toLowerCase()) {
    return ADMIN_MOCK_USER;
  }
  return null;
}

export function resolveMockUserForCapabilities(
  baseUser: NormalizedCurrentUser,
  capabilities: CanonicalCapabilitiesDto = getMockCapabilities()
): NormalizedCurrentUser {
  const runtimeMode = capabilities.runtime_mode;
  const isBranchLocalDowngrade =
    runtimeMode === 'BranchLocal' && baseUser.branch_scope === 'ALL';

  const branchScope: BranchScope = isBranchLocalDowngrade
    ? 'ASSIGNED'
    : baseUser.branch_scope;
  const branchIds = isBranchLocalDowngrade
    ? [ENROLLED_BRANCH_ID]
    : [...baseUser.branch_ids];

  const scopes: PermissionScope[] = [...baseUser.scopes];
  if (capabilities.stage === 2) {
    if (!scopes.includes('return:read')) {
      scopes.push('return:read');
    }
    if (!scopes.includes('return:write')) {
      scopes.push('return:write');
    }
    if (
      baseUser.role === 'Admin' &&
      runtimeMode === 'Cloud' &&
      branchScope === 'ALL' &&
      !scopes.includes('sync:retry')
    ) {
      scopes.push('sync:retry');
    }
  }

  return {
    ...baseUser,
    branch_scope: branchScope,
    branch_ids: branchIds,
    scopes,
    runtime_mode: runtimeMode,
  };
}

export function readMockAuthSession(): MockAuthSessionRecord | null {
  const raw =
    typeof sessionStorage === 'undefined'
      ? memoryAuthSession
      : readSessionStorageItem(AUTH_SESSION_KEY);
  if (!raw) {
    return null;
  }
  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch {
    return null;
  }
  if (
    !isPlainRecord(parsed) ||
    typeof parsed.access_token !== 'string' ||
    typeof parsed.refresh_token !== 'string' ||
    typeof parsed.username !== 'string'
  ) {
    return null;
  }
  const baseUser = findBaseMockUserByUsername(parsed.username);
  if (!baseUser) {
    return null;
  }
  return {
    access_token: parsed.access_token,
    refresh_token: parsed.refresh_token,
    username: baseUser.username,
    baseUser,
  };
}

export function writeMockAuthSession(record: {
  access_token: string;
  refresh_token: string;
  username: string;
}): void {
  const serialized = JSON.stringify(record);
  memoryAuthSession = serialized;
  writeSessionStorageItem(AUTH_SESSION_KEY, serialized);
}

export function clearMockAuthSession(): void {
  memoryAuthSession = null;
  removeSessionStorageItem(AUTH_SESSION_KEY);
}

// ---------------------------------------------------------------------------
// Employee / Approver Directory (for Sales Orders, Invoices & Return Approval)
// ---------------------------------------------------------------------------

export interface MockSalesEmployeeProfile {
  readonly employee_id: string;
  readonly full_name: string;
  readonly role: UserRole;
  readonly branch_scope: BranchScope;
  readonly branch_ids: readonly string[];
  readonly is_active: boolean;
}

export const MOCK_SALES_EMPLOYEE_IDS = {
  ADMIN_OMAR:
    INITIAL_EMPLOYEES[0]?.employee_id ?? '11111111-3333-4111-8111-000000000001',
  PHARM_MONA:
    INITIAL_EMPLOYEES[1]?.employee_id ?? '11111111-3333-4111-8111-000000000002',
  PHARM_KARIM:
    INITIAL_EMPLOYEES[2]?.employee_id ?? '11111111-3333-4111-8111-000000000003',
  INACTIVE_SALMA:
    INITIAL_EMPLOYEES[3]?.employee_id ?? '11111111-3333-4111-8111-000000000004',
  PHARM_SARAH: PHARMACIST_MOCK_USER.employee_id,
  PHARM_ALX_NADIA: '11111111-3333-4111-8111-000000000006',
  CASHIER_YOUSSEF: CASHIER_MOCK_USER.employee_id,
} as const;

export const MOCK_SALES_EMPLOYEES: readonly MockSalesEmployeeProfile[] = [
  {
    employee_id: MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
    full_name: INITIAL_EMPLOYEES[0]?.full_name ?? 'Omar Khaled',
    role: 'Admin',
    branch_scope: 'ALL',
    branch_ids: [],
    is_active: true,
  },
  {
    employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_MONA,
    full_name: INITIAL_EMPLOYEES[1]?.full_name ?? 'Mona Adel',
    role: 'Pharmacist',
    branch_scope: 'ASSIGNED',
    branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN, MOCK_BRANCH_IDS.ALEXANDRIA],
    is_active: true,
  },
  {
    employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_KARIM,
    full_name: INITIAL_EMPLOYEES[2]?.full_name ?? 'Karim Hassan',
    role: 'Pharmacist',
    branch_scope: 'ASSIGNED',
    branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
    is_active: true,
  },
  {
    employee_id: MOCK_SALES_EMPLOYEE_IDS.INACTIVE_SALMA,
    full_name: INITIAL_EMPLOYEES[3]?.full_name ?? 'Salma Nabil',
    role: 'Cashier',
    branch_scope: 'ASSIGNED',
    branch_ids: [MOCK_BRANCH_IDS.ALEXANDRIA],
    is_active: false,
  },
  {
    employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_SARAH,
    full_name: 'Sarah Nabil',
    role: 'Pharmacist',
    branch_scope: 'ASSIGNED',
    branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
    is_active: true,
  },
  {
    employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_ALX_NADIA,
    full_name: 'Nadia Mansour',
    role: 'Pharmacist',
    branch_scope: 'ASSIGNED',
    branch_ids: [MOCK_BRANCH_IDS.ALEXANDRIA],
    is_active: true,
  },
  {
    employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
    full_name: 'Youssef Adel',
    role: 'Cashier',
    branch_scope: 'ASSIGNED',
    branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
    is_active: true,
  },
];

export function findSalesEmployee(
  employeeId: string
): MockSalesEmployeeProfile | undefined {
  return MOCK_SALES_EMPLOYEES.find((item) => item.employee_id === employeeId);
}

// ---------------------------------------------------------------------------
// Stage 2 Destination Locations (Stage 1 Downtown/Alexandria + ALX Return Bays)
// ---------------------------------------------------------------------------

export const MOCK_SALES_LOCATION_IDS = {
  ...MOCK_LOCATION_IDS,
  ALX_QUAR_01: '11111111-9999-4111-8111-000000000007',
  ALX_SCRAP_01: '11111111-9999-4111-8111-000000000008',
} as const;

export const INITIAL_SALES_LOCATIONS: readonly InventoryLocation[] = [
  ...INITIAL_LOCATIONS,
  {
    location_id: MOCK_SALES_LOCATION_IDS.ALX_QUAR_01,
    organization_id: ORGANIZATION_ID,
    branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
    location_code: 'ALX-QUAR-01',
    name: 'Alexandria Quarantine Cage',
    location_type: 'QUARANTINE',
    is_sellable: false,
    is_active: true,
    updated_at: '2026-11-25T10:00:00+00:00',
  },
  {
    location_id: MOCK_SALES_LOCATION_IDS.ALX_SCRAP_01,
    organization_id: ORGANIZATION_ID,
    branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
    location_code: 'ALX-SCRAP-01',
    name: 'Alexandria Disposal & Scrap Bin',
    location_type: 'SCRAP',
    is_sellable: false,
    is_active: true,
    updated_at: '2026-11-25T10:00:00+00:00',
  },
];

// ---------------------------------------------------------------------------
// Coherent Seeded Stage 2 POS Dataset IDs & Structures
// ---------------------------------------------------------------------------

export const MOCK_SALES_IDS = {
  // Sales Orders
  ORDER_DT_COMPLETED_PARTIAL: '22222222-9999-4111-8111-000000000001',
  ORDER_DT_COMPLETED_PAID: '22222222-9999-4111-8111-000000000002',
  ORDER_DT_DRAFT: '22222222-9999-4111-8111-000000000003',
  ORDER_DT_CANCELLED: '22222222-9999-4111-8111-000000000004',
  ORDER_DT_COMPLETED_EXPIRED_WINDOW: '22222222-9999-4111-8111-000000000005',
  ORDER_ALX_COMPLETED_PAID: '22222222-9999-4111-8111-000000000006',
  ORDER_ALX_DRAFT: '22222222-9999-4111-8111-000000000007',
  ORDER_ALX_COMPLETED_REFUNDED: '22222222-9999-4111-8111-000000000008',

  // Order Lines
  ORDER_LINE_DT_1_AUG: '22222222-9999-4111-8111-000000000011',
  ORDER_LINE_DT_1_PAN: '22222222-9999-4111-8111-000000000012',
  ORDER_LINE_DT_2_AUG: '22222222-9999-4111-8111-000000000021',
  ORDER_LINE_DT_2_VIT: '22222222-9999-4111-8111-000000000022',
  ORDER_LINE_DT_3_AUG: '22222222-9999-4111-8111-000000000031',
  ORDER_LINE_DT_3_VIT: '22222222-9999-4111-8111-000000000032',
  ORDER_LINE_DT_4_PAN: '22222222-9999-4111-8111-000000000041',
  ORDER_LINE_DT_5_OLD: '22222222-9999-4111-8111-000000000051',
  ORDER_LINE_DT_5_PAN: '22222222-9999-4111-8111-000000000052',
  ORDER_LINE_ALX_6_AUG: '22222222-9999-4111-8111-000000000061',
  ORDER_LINE_ALX_7_AUG: '22222222-9999-4111-8111-000000000071',
  ORDER_LINE_ALX_8_AUG: '22222222-9999-4111-8111-000000000081',

  // Invoices
  INVOICE_DT_PARTIAL_RETURN: '22222222-aaaa-4111-8111-000000000001',
  INVOICE_DT_PAID: '22222222-aaaa-4111-8111-000000000002',
  INVOICE_DT_EXPIRED_WINDOW: '22222222-aaaa-4111-8111-000000000003',
  INVOICE_ALX_PAID: '22222222-aaaa-4111-8111-000000000004',
  INVOICE_ALX_REFUNDED: '22222222-aaaa-4111-8111-000000000005',

  // Invoice Lines
  INVOICE_LINE_DT_1_AUG: '22222222-bbbb-4111-8111-000000000001',
  INVOICE_LINE_DT_1_PAN: '22222222-bbbb-4111-8111-000000000002',
  INVOICE_LINE_DT_2_AUG: '22222222-bbbb-4111-8111-000000000003',
  INVOICE_LINE_DT_2_VIT: '22222222-bbbb-4111-8111-000000000004',
  INVOICE_LINE_DT_3_OLD: '22222222-bbbb-4111-8111-000000000005',
  INVOICE_LINE_DT_3_PAN: '22222222-bbbb-4111-8111-000000000006',
  INVOICE_LINE_ALX_4_AUG: '22222222-bbbb-4111-8111-000000000007',
  INVOICE_LINE_ALX_5_AUG: '22222222-bbbb-4111-8111-000000000008',

  // Payments
  PAYMENT_DT_1: '22222222-cccc-4111-8111-000000000001',
  PAYMENT_DT_2: '22222222-cccc-4111-8111-000000000002',
  PAYMENT_DT_3: '22222222-cccc-4111-8111-000000000003',
  PAYMENT_ALX_4: '22222222-cccc-4111-8111-000000000004',
  PAYMENT_ALX_5: '22222222-cccc-4111-8111-000000000005',

  // Stock Movement Transactions
  TXN_RETURN_DT_1_IN: '22222222-dddd-4111-8111-000000000001',
  TXN_RETURN_ALX_1_IN: '22222222-dddd-4111-8111-000000000002',
  TXN_RETURN_ALX_1_SCRAP: '22222222-dddd-4111-8111-000000000003',

  // Returns & Refunds
  RETURN_DT_RESTOCK: '22222222-eeee-4111-8111-000000000001',
  RETURN_LINE_DT_1: '22222222-eeee-4111-8111-000000000011',
  RETURN_ALX_SCRAP: '22222222-eeee-4111-8111-000000000002',
  RETURN_LINE_ALX_1: '22222222-eeee-4111-8111-000000000021',
  REFUND_DT_1: '22222222-ffff-4111-8111-000000000001',
  REFUND_ALX_1: '22222222-ffff-4111-8111-000000000002',
} as const;

/**
 * Internal tracking of original FEFO SALE_ISSUE batch allocations for an invoice line,
 * enabling server-authoritative batch & destination selection on POST /sales-returns.
 */
export interface SaleIssueBatchSplit {
  batch_id: string;
  batch_number: string;
  location_id: string;
  location_code: string;
  quantity_base: number;
  returned_qty_base: number;
  unit_cost_base: number;
}

export interface StoredSalesReturnRecord {
  createDto: SalesReturn;
  detailDto: SalesReturnDetail;
}

export interface MockSalesDataset {
  catalog: Product[];
  locations: InventoryLocation[];
  stockBalances: StockBalance[];
  orders: SalesOrder[];
  invoices: SalesInvoice[];
  returns: StoredSalesReturnRecord[];
  saleIssueSplits: Map<string, SaleIssueBatchSplit[]>;
}

function cloneUom(uom: ProductUom): ProductUom {
  return { ...uom };
}

export function cloneProduct(product: Product): Product {
  return {
    ...product,
    uoms: product.uoms.map(cloneUom),
  };
}

export function cloneStockBalance(balance: StockBalance): StockBalance {
  return { ...balance };
}

export function cloneSalesOrder(order: SalesOrder): SalesOrder {
  return {
    ...order,
    lines: order.lines.map((line) => ({ ...line })),
  };
}

export function cloneSalesInvoice(invoice: SalesInvoice): SalesInvoice {
  return {
    ...invoice,
    lines: invoice.lines.map((line) => ({ ...line })),
    payments: invoice.payments.map((payment) => ({ ...payment })),
    refunds: invoice.refunds.map((refund) => ({ ...refund })),
  };
}

export function cloneSalesReturn(ret: SalesReturn): SalesReturn {
  return {
    ...ret,
    refund: ret.refund ? { ...ret.refund } : null,
    lines: ret.lines.map((line): SalesReturnLine => ({ ...line })),
  };
}

export function cloneSalesReturnDetail(
  detail: SalesReturnDetail
): SalesReturnDetail {
  return {
    ...detail,
    lines: detail.lines.map((line) => ({ ...line })),
    stock_movements: detail.stock_movements.map((movement) => ({
      ...movement,
    })),
    refunds: detail.refunds.map((refund) => ({ ...refund })),
  };
}

/**
 * Creates a fresh, deep-cloned, self-consistent Stage 2 POS dataset anchored to
 * the current wall-clock date so 14-day return windows remain deterministic over time.
 */
export function createInitialSalesDataset(): MockSalesDataset {
  const dt1Time = daysAgoIso(3, 11, 30);
  const dt1ReturnTime = daysAgoIso(3, 15, 10);
  const dt2Time = daysAgoIso(2, 13, 15);
  const dt3DraftTime = daysAgoIso(1, 14, 20);
  const dt4CancelTime = daysAgoIso(2, 9, 45);
  const dt5ExpiredTime = daysAgoIso(16, 12, 0);
  const alx6Time = daysAgoIso(1, 10, 30);
  const alx7DraftTime = daysAgoIso(1, 11, 0);
  const alx8Time = daysAgoIso(4, 16, 0);
  const alx8ReturnTime = daysAgoIso(4, 17, 15);

  const orders: SalesOrder[] = [
    {
      sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PARTIAL,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      created_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
      created_by_employee_name: 'Youssef Adel',
      order_no: 'POS-MED-DT-0001',
      channel: 'POS',
      order_status: 'COMPLETED',
      currency_code: MOCK_CURRENCY_CODE,
      estimated_subtotal: 331.0,
      estimated_discount_total: 0.0,
      estimated_tax_total: 2.75,
      estimated_grand_total: 333.75,
      idempotency_key: 'seed-pos-order-dt-0001',
      created_at: dt1Time,
      completed_at: dt1Time,
      lines: [
        {
          order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_1_AUG,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_sku: 'MED-AUG-1000',
          product_name: 'Augmentin 1g Film-Coated Tablets',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          uom_code: 'BOX',
          entered_qty: 2,
          conversion_snapshot: 14,
          quantity_base: 28,
          unit_price_snapshot: 138.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.0,
          tax_amount_snapshot: 0.0,
          line_total: 276.0,
        },
        {
          order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_1_PAN,
          product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
          product_sku: 'MED-PAN-500',
          product_name: 'Panadol Extra 500mg',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
          uom_code: 'BOX',
          entered_qty: 1,
          conversion_snapshot: 24,
          quantity_base: 24,
          unit_price_snapshot: 55.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.05,
          tax_amount_snapshot: 2.75,
          line_total: 57.75,
        },
      ],
    },
    {
      sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PAID,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      created_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
      created_by_employee_name: 'Youssef Adel',
      order_no: 'POS-MED-DT-0002',
      channel: 'POS',
      order_status: 'COMPLETED',
      currency_code: MOCK_CURRENCY_CODE,
      estimated_subtotal: 516.0,
      estimated_discount_total: 0.0,
      estimated_tax_total: 33.6,
      estimated_grand_total: 549.6,
      idempotency_key: 'seed-pos-order-dt-0002',
      created_at: dt2Time,
      completed_at: dt2Time,
      lines: [
        {
          order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_2_AUG,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_sku: 'MED-AUG-1000',
          product_name: 'Augmentin 1g Film-Coated Tablets',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          uom_code: 'BOX',
          entered_qty: 2,
          conversion_snapshot: 14,
          quantity_base: 28,
          unit_price_snapshot: 138.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.0,
          tax_amount_snapshot: 0.0,
          line_total: 276.0,
        },
        {
          order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_2_VIT,
          product_id: MOCK_PRODUCT_IDS.VITAMIN_D3,
          product_sku: 'MED-VIT-D3',
          product_name: 'Vitamin D3 5000 IU',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.VITAMIN_D3_BOTTLE,
          uom_code: 'BOTTLE',
          entered_qty: 2,
          conversion_snapshot: 1,
          quantity_base: 2,
          unit_price_snapshot: 120.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.14,
          tax_amount_snapshot: 33.6,
          line_total: 273.6,
        },
      ],
    },
    {
      sales_order_id: MOCK_SALES_IDS.ORDER_DT_DRAFT,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      created_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
      created_by_employee_name: 'Youssef Adel',
      order_no: 'POS-MED-DT-0003',
      channel: 'POS',
      order_status: 'DRAFT',
      currency_code: MOCK_CURRENCY_CODE,
      estimated_subtotal: 258.0,
      estimated_discount_total: 0.0,
      estimated_tax_total: 16.8,
      estimated_grand_total: 274.8,
      idempotency_key: 'seed-pos-order-dt-0003',
      created_at: dt3DraftTime,
      completed_at: null,
      lines: [
        {
          order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_3_AUG,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_sku: 'MED-AUG-1000',
          product_name: 'Augmentin 1g Film-Coated Tablets',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          uom_code: 'BOX',
          entered_qty: 1,
          conversion_snapshot: 14,
          quantity_base: 14,
          unit_price_snapshot: 138.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.0,
          tax_amount_snapshot: 0.0,
          line_total: 138.0,
        },
        {
          order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_3_VIT,
          product_id: MOCK_PRODUCT_IDS.VITAMIN_D3,
          product_sku: 'MED-VIT-D3',
          product_name: 'Vitamin D3 5000 IU',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.VITAMIN_D3_BOTTLE,
          uom_code: 'BOTTLE',
          entered_qty: 1,
          conversion_snapshot: 1,
          quantity_base: 1,
          unit_price_snapshot: 120.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.14,
          tax_amount_snapshot: 16.8,
          line_total: 136.8,
        },
      ],
    },
    {
      sales_order_id: MOCK_SALES_IDS.ORDER_DT_CANCELLED,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      created_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
      created_by_employee_name: 'Youssef Adel',
      order_no: 'POS-MED-DT-0004',
      channel: 'POS',
      order_status: 'CANCELLED',
      currency_code: MOCK_CURRENCY_CODE,
      estimated_subtotal: 55.0,
      estimated_discount_total: 0.0,
      estimated_tax_total: 2.75,
      estimated_grand_total: 57.75,
      idempotency_key: 'seed-pos-order-dt-0004',
      created_at: dt4CancelTime,
      completed_at: null,
      lines: [
        {
          order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_4_PAN,
          product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
          product_sku: 'MED-PAN-500',
          product_name: 'Panadol Extra 500mg',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
          uom_code: 'BOX',
          entered_qty: 1,
          conversion_snapshot: 24,
          quantity_base: 24,
          unit_price_snapshot: 55.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.05,
          tax_amount_snapshot: 2.75,
          line_total: 57.75,
        },
      ],
    },
    {
      sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_EXPIRED_WINDOW,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      created_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
      created_by_employee_name: 'Youssef Adel',
      order_no: 'POS-MED-DT-0005',
      channel: 'POS',
      order_status: 'COMPLETED',
      currency_code: MOCK_CURRENCY_CODE,
      estimated_subtotal: 100.0,
      estimated_discount_total: 0.0,
      estimated_tax_total: 2.75,
      estimated_grand_total: 102.75,
      idempotency_key: 'seed-pos-order-dt-0005',
      created_at: dt5ExpiredTime,
      completed_at: dt5ExpiredTime,
      lines: [
        {
          order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_5_OLD,
          product_id: MOCK_PRODUCT_IDS.DISCONTINUED_SYRUP,
          product_sku: 'MED-OLD-01',
          product_name: 'Discontinued Cough Syrup',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.DISCONTINUED_BOTTLE,
          uom_code: 'BOTTLE',
          entered_qty: 1,
          conversion_snapshot: 1,
          quantity_base: 1,
          unit_price_snapshot: 45.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.0,
          tax_amount_snapshot: 0.0,
          line_total: 45.0,
        },
        {
          order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_5_PAN,
          product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
          product_sku: 'MED-PAN-500',
          product_name: 'Panadol Extra 500mg',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
          uom_code: 'BOX',
          entered_qty: 1,
          conversion_snapshot: 24,
          quantity_base: 24,
          unit_price_snapshot: 55.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.05,
          tax_amount_snapshot: 2.75,
          line_total: 57.75,
        },
      ],
    },
    {
      sales_order_id: MOCK_SALES_IDS.ORDER_ALX_COMPLETED_PAID,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
      created_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
      created_by_employee_name: 'Omar Khaled',
      order_no: 'POS-MED-ALX-0001',
      channel: 'POS',
      order_status: 'COMPLETED',
      currency_code: MOCK_CURRENCY_CODE,
      estimated_subtotal: 138.0,
      estimated_discount_total: 0.0,
      estimated_tax_total: 0.0,
      estimated_grand_total: 138.0,
      idempotency_key: 'seed-pos-order-alx-0001',
      created_at: alx6Time,
      completed_at: alx6Time,
      lines: [
        {
          order_line_id: MOCK_SALES_IDS.ORDER_LINE_ALX_6_AUG,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_sku: 'MED-AUG-1000',
          product_name: 'Augmentin 1g Film-Coated Tablets',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          uom_code: 'BOX',
          entered_qty: 1,
          conversion_snapshot: 14,
          quantity_base: 14,
          unit_price_snapshot: 138.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.0,
          tax_amount_snapshot: 0.0,
          line_total: 138.0,
        },
      ],
    },
    {
      sales_order_id: MOCK_SALES_IDS.ORDER_ALX_DRAFT,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
      created_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
      created_by_employee_name: 'Omar Khaled',
      order_no: 'POS-MED-ALX-0002',
      channel: 'POS',
      order_status: 'DRAFT',
      currency_code: MOCK_CURRENCY_CODE,
      estimated_subtotal: 138.0,
      estimated_discount_total: 0.0,
      estimated_tax_total: 0.0,
      estimated_grand_total: 138.0,
      idempotency_key: 'seed-pos-order-alx-0002',
      created_at: alx7DraftTime,
      completed_at: null,
      lines: [
        {
          order_line_id: MOCK_SALES_IDS.ORDER_LINE_ALX_7_AUG,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_sku: 'MED-AUG-1000',
          product_name: 'Augmentin 1g Film-Coated Tablets',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          uom_code: 'BOX',
          entered_qty: 1,
          conversion_snapshot: 14,
          quantity_base: 14,
          unit_price_snapshot: 138.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.0,
          tax_amount_snapshot: 0.0,
          line_total: 138.0,
        },
      ],
    },
    {
      sales_order_id: MOCK_SALES_IDS.ORDER_ALX_COMPLETED_REFUNDED,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
      created_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
      created_by_employee_name: 'Omar Khaled',
      order_no: 'POS-MED-ALX-0003',
      channel: 'POS',
      order_status: 'COMPLETED',
      currency_code: MOCK_CURRENCY_CODE,
      estimated_subtotal: 138.0,
      estimated_discount_total: 0.0,
      estimated_tax_total: 0.0,
      estimated_grand_total: 138.0,
      idempotency_key: 'seed-pos-order-alx-0003',
      created_at: alx8Time,
      completed_at: alx8Time,
      lines: [
        {
          order_line_id: MOCK_SALES_IDS.ORDER_LINE_ALX_8_AUG,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_sku: 'MED-AUG-1000',
          product_name: 'Augmentin 1g Film-Coated Tablets',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          uom_code: 'BOX',
          entered_qty: 1,
          conversion_snapshot: 14,
          quantity_base: 14,
          unit_price_snapshot: 138.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.0,
          tax_amount_snapshot: 0.0,
          line_total: 138.0,
        },
      ],
    },
  ];

  const invoices: SalesInvoice[] = [
    {
      invoice_id: MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PARTIAL,
      invoice_no: 'INV-MED-DT-0001',
      status: 'ISSUED',
      currency_code: MOCK_CURRENCY_CODE,
      subtotal: 331.0,
      discount_total: 0.0,
      tax_total: 2.75,
      grand_total: 333.75,
      paid_amount: 333.75,
      refunded_amount: 138.0,
      payment_status: 'PARTIALLY_REFUNDED',
      issued_at: dt1Time,
      lines: [
        {
          invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_1_AUG,
          source_order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_1_AUG,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_sku: 'MED-AUG-1000',
          product_name: 'Augmentin 1g Film-Coated Tablets',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          uom_code: 'BOX',
          entered_qty: 2,
          conversion_snapshot: 14,
          quantity_base: 28,
          unit_price_snapshot: 138.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.0,
          tax_amount: 0.0,
          net_amount: 276.0,
          line_total: 276.0,
          unit_cost_snapshot: 7.2,
        },
        {
          invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_1_PAN,
          source_order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_1_PAN,
          product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
          product_sku: 'MED-PAN-500',
          product_name: 'Panadol Extra 500mg',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
          uom_code: 'BOX',
          entered_qty: 1,
          conversion_snapshot: 24,
          quantity_base: 24,
          unit_price_snapshot: 55.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.05,
          tax_amount: 2.75,
          net_amount: 55.0,
          line_total: 57.75,
          unit_cost_snapshot: 1.5,
        },
      ],
      payments: [
        {
          payment_id: MOCK_SALES_IDS.PAYMENT_DT_1,
          received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
          received_by_employee_name: 'Youssef Adel',
          amount_due: 333.75,
          cash_tendered_amount: 400.0,
          change_amount: 66.25,
          method: 'CASH',
          paid_at: dt1Time,
          note: 'Full cash POS checkout',
        },
      ],
      refunds: [
        {
          refund_id: MOCK_SALES_IDS.REFUND_DT_1,
          sales_return_id: MOCK_SALES_IDS.RETURN_DT_RESTOCK,
          processed_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
          processed_by_employee_name: 'Youssef Adel',
          amount: 138.0,
          method: 'CASH',
          refunded_at: dt1ReturnTime,
        },
      ],
    },
    {
      invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PAID,
      invoice_no: 'INV-MED-DT-0002',
      status: 'ISSUED',
      currency_code: MOCK_CURRENCY_CODE,
      subtotal: 516.0,
      discount_total: 0.0,
      tax_total: 33.6,
      grand_total: 549.6,
      paid_amount: 549.6,
      refunded_amount: 0.0,
      payment_status: 'PAID',
      issued_at: dt2Time,
      lines: [
        {
          invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
          source_order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_2_AUG,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_sku: 'MED-AUG-1000',
          product_name: 'Augmentin 1g Film-Coated Tablets',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          uom_code: 'BOX',
          entered_qty: 2,
          conversion_snapshot: 14,
          quantity_base: 28,
          unit_price_snapshot: 138.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.0,
          tax_amount: 0.0,
          net_amount: 276.0,
          line_total: 276.0,
          unit_cost_snapshot: 7.0,
        },
        {
          invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
          source_order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_2_VIT,
          product_id: MOCK_PRODUCT_IDS.VITAMIN_D3,
          product_sku: 'MED-VIT-D3',
          product_name: 'Vitamin D3 5000 IU',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.VITAMIN_D3_BOTTLE,
          uom_code: 'BOTTLE',
          entered_qty: 2,
          conversion_snapshot: 1,
          quantity_base: 2,
          unit_price_snapshot: 120.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.14,
          tax_amount: 33.6,
          net_amount: 240.0,
          line_total: 273.6,
          unit_cost_snapshot: 65.0,
        },
      ],
      payments: [
        {
          payment_id: MOCK_SALES_IDS.PAYMENT_DT_2,
          received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
          received_by_employee_name: 'Youssef Adel',
          amount_due: 549.6,
          cash_tendered_amount: 600.0,
          change_amount: 50.4,
          method: 'CASH',
          paid_at: dt2Time,
          note: null,
        },
      ],
      refunds: [],
    },
    {
      invoice_id: MOCK_SALES_IDS.INVOICE_DT_EXPIRED_WINDOW,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_EXPIRED_WINDOW,
      invoice_no: 'INV-MED-DT-0003',
      status: 'ISSUED',
      currency_code: MOCK_CURRENCY_CODE,
      subtotal: 100.0,
      discount_total: 0.0,
      tax_total: 2.75,
      grand_total: 102.75,
      paid_amount: 102.75,
      refunded_amount: 0.0,
      payment_status: 'PAID',
      issued_at: dt5ExpiredTime,
      lines: [
        {
          invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_3_OLD,
          source_order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_5_OLD,
          product_id: MOCK_PRODUCT_IDS.DISCONTINUED_SYRUP,
          product_sku: 'MED-OLD-01',
          product_name: 'Discontinued Cough Syrup',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.DISCONTINUED_BOTTLE,
          uom_code: 'BOTTLE',
          entered_qty: 1,
          conversion_snapshot: 1,
          quantity_base: 1,
          unit_price_snapshot: 45.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.0,
          tax_amount: 0.0,
          net_amount: 45.0,
          line_total: 45.0,
          unit_cost_snapshot: 22.0,
        },
        {
          invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_3_PAN,
          source_order_line_id: MOCK_SALES_IDS.ORDER_LINE_DT_5_PAN,
          product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
          product_sku: 'MED-PAN-500',
          product_name: 'Panadol Extra 500mg',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
          uom_code: 'BOX',
          entered_qty: 1,
          conversion_snapshot: 24,
          quantity_base: 24,
          unit_price_snapshot: 55.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.05,
          tax_amount: 2.75,
          net_amount: 55.0,
          line_total: 57.75,
          unit_cost_snapshot: 1.5,
        },
      ],
      payments: [
        {
          payment_id: MOCK_SALES_IDS.PAYMENT_DT_3,
          received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
          received_by_employee_name: 'Youssef Adel',
          amount_due: 102.75,
          cash_tendered_amount: 110.0,
          change_amount: 7.25,
          method: 'CASH',
          paid_at: dt5ExpiredTime,
          note: 'Historical invoice (outside 14-day return window)',
        },
      ],
      refunds: [],
    },
    {
      invoice_id: MOCK_SALES_IDS.INVOICE_ALX_PAID,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
      sales_order_id: MOCK_SALES_IDS.ORDER_ALX_COMPLETED_PAID,
      invoice_no: 'INV-MED-ALX-0001',
      status: 'ISSUED',
      currency_code: MOCK_CURRENCY_CODE,
      subtotal: 138.0,
      discount_total: 0.0,
      tax_total: 0.0,
      grand_total: 138.0,
      paid_amount: 138.0,
      refunded_amount: 0.0,
      payment_status: 'PAID',
      issued_at: alx6Time,
      lines: [
        {
          invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_ALX_4_AUG,
          source_order_line_id: MOCK_SALES_IDS.ORDER_LINE_ALX_6_AUG,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_sku: 'MED-AUG-1000',
          product_name: 'Augmentin 1g Film-Coated Tablets',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          uom_code: 'BOX',
          entered_qty: 1,
          conversion_snapshot: 14,
          quantity_base: 14,
          unit_price_snapshot: 138.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.0,
          tax_amount: 0.0,
          net_amount: 138.0,
          line_total: 138.0,
          unit_cost_snapshot: 7.2,
        },
      ],
      payments: [
        {
          payment_id: MOCK_SALES_IDS.PAYMENT_ALX_4,
          received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
          received_by_employee_name: 'Omar Khaled',
          amount_due: 138.0,
          cash_tendered_amount: 150.0,
          change_amount: 12.0,
          method: 'CASH',
          paid_at: alx6Time,
          note: null,
        },
      ],
      refunds: [],
    },
    {
      invoice_id: MOCK_SALES_IDS.INVOICE_ALX_REFUNDED,
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
      sales_order_id: MOCK_SALES_IDS.ORDER_ALX_COMPLETED_REFUNDED,
      invoice_no: 'INV-MED-ALX-0002',
      status: 'ISSUED',
      currency_code: MOCK_CURRENCY_CODE,
      subtotal: 138.0,
      discount_total: 0.0,
      tax_total: 0.0,
      grand_total: 138.0,
      paid_amount: 138.0,
      refunded_amount: 138.0,
      payment_status: 'REFUNDED',
      issued_at: alx8Time,
      lines: [
        {
          invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_ALX_5_AUG,
          source_order_line_id: MOCK_SALES_IDS.ORDER_LINE_ALX_8_AUG,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_sku: 'MED-AUG-1000',
          product_name: 'Augmentin 1g Film-Coated Tablets',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          uom_code: 'BOX',
          entered_qty: 1,
          conversion_snapshot: 14,
          quantity_base: 14,
          unit_price_snapshot: 138.0,
          discount_amount: 0.0,
          tax_rate_snapshot: 0.0,
          tax_amount: 0.0,
          net_amount: 138.0,
          line_total: 138.0,
          unit_cost_snapshot: 7.2,
        },
      ],
      payments: [
        {
          payment_id: MOCK_SALES_IDS.PAYMENT_ALX_5,
          received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
          received_by_employee_name: 'Omar Khaled',
          amount_due: 138.0,
          cash_tendered_amount: 150.0,
          change_amount: 12.0,
          method: 'CASH',
          paid_at: alx8Time,
          note: null,
        },
      ],
      refunds: [
        {
          refund_id: MOCK_SALES_IDS.REFUND_ALX_1,
          sales_return_id: MOCK_SALES_IDS.RETURN_ALX_SCRAP,
          processed_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
          processed_by_employee_name: 'Omar Khaled',
          amount: 138.0,
          method: 'CASH',
          refunded_at: alx8ReturnTime,
        },
      ],
    },
  ];

  const returns: StoredSalesReturnRecord[] = [
    {
      createDto: {
        return_id: MOCK_SALES_IDS.RETURN_DT_RESTOCK,
        organization_id: ORGANIZATION_ID,
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN,
        return_no: 'RET-MED-DT-0001',
        status: 'POSTED',
        reason_code: 'PATIENT_CHANGED_MIND',
        received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
        approved_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_SARAH,
        refund_amount: 138.0,
        refund_status: 'REFUNDED',
        idempotency_key: 'seed-pos-return-dt-0001',
        received_at: dt1ReturnTime,
        return_stock_txn_id: MOCK_SALES_IDS.TXN_RETURN_DT_1_IN,
        scrap_out_txn_id: null,
        refund: {
          refund_id: MOCK_SALES_IDS.REFUND_DT_1,
          sales_return_id: MOCK_SALES_IDS.RETURN_DT_RESTOCK,
          invoice_id: MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN,
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          processed_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
          amount: 138.0,
          method: 'CASH',
          idempotency_key: 'seed-pos-return-dt-0001',
          refunded_at: dt1ReturnTime,
        },
        lines: [
          {
            return_line_id: MOCK_SALES_IDS.RETURN_LINE_DT_1,
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_1_AUG,
            product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            batch_id: MOCK_BATCH_IDS.MEDCARE_LOT_2601,
            destination_location_id: MOCK_SALES_LOCATION_IDS.MAIN_SELLABLE,
            quantity_base: 14,
            refund_amount: 138.0,
            disposition: 'RESTOCK',
          },
        ],
      },
      detailDto: {
        return_id: MOCK_SALES_IDS.RETURN_DT_RESTOCK,
        organization_id: ORGANIZATION_ID,
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN,
        invoice_no: 'INV-MED-DT-0001',
        return_no: 'RET-MED-DT-0001',
        status: 'POSTED',
        reason_code: 'PATIENT_CHANGED_MIND',
        received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
        received_by_employee_name: 'Youssef Adel',
        approved_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_SARAH,
        approved_by_employee_name: 'Sarah Nabil',
        refund_amount: 138.0,
        refund_status: 'REFUNDED',
        idempotency_key: 'seed-pos-return-dt-0001',
        received_at: dt1ReturnTime,
        lines: [
          {
            return_line_id: MOCK_SALES_IDS.RETURN_LINE_DT_1,
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_1_AUG,
            product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            product_sku: 'MED-AUG-1000',
            product_name: 'Augmentin 1g Film-Coated Tablets',
            batch_id: MOCK_BATCH_IDS.MEDCARE_LOT_2601,
            batch_number: 'MEDCARE-LOT-2601',
            destination_location_id: MOCK_SALES_LOCATION_IDS.MAIN_SELLABLE,
            destination_location_code: 'MAIN-SELLABLE',
            quantity_base: 14,
            refund_amount: 138.0,
            disposition: 'RESTOCK',
          },
        ],
        stock_movements: [
          {
            inventory_txn_id: MOCK_SALES_IDS.TXN_RETURN_DT_1_IN,
            transaction_no: 'TXN-2026-000010',
            transaction_type: 'SALES_RETURN_IN',
            status: 'POSTED',
            posted_at: dt1ReturnTime,
          },
        ],
        refunds: [
          {
            refund_id: MOCK_SALES_IDS.REFUND_DT_1,
            processed_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
            processed_by_employee_name: 'Youssef Adel',
            amount: 138.0,
            method: 'CASH',
            refunded_at: dt1ReturnTime,
          },
        ],
      },
    },
    {
      createDto: {
        return_id: MOCK_SALES_IDS.RETURN_ALX_SCRAP,
        organization_id: ORGANIZATION_ID,
        branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
        invoice_id: MOCK_SALES_IDS.INVOICE_ALX_REFUNDED,
        return_no: 'RET-MED-ALX-0001',
        status: 'POSTED',
        reason_code: 'DAMAGED_SEAL',
        received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
        approved_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_ALX_NADIA,
        refund_amount: 138.0,
        refund_status: 'REFUNDED',
        idempotency_key: 'seed-pos-return-alx-0001',
        received_at: alx8ReturnTime,
        return_stock_txn_id: MOCK_SALES_IDS.TXN_RETURN_ALX_1_IN,
        scrap_out_txn_id: MOCK_SALES_IDS.TXN_RETURN_ALX_1_SCRAP,
        refund: {
          refund_id: MOCK_SALES_IDS.REFUND_ALX_1,
          sales_return_id: MOCK_SALES_IDS.RETURN_ALX_SCRAP,
          invoice_id: MOCK_SALES_IDS.INVOICE_ALX_REFUNDED,
          branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
          processed_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
          amount: 138.0,
          method: 'CASH',
          idempotency_key: 'seed-pos-return-alx-0001',
          refunded_at: alx8ReturnTime,
        },
        lines: [
          {
            return_line_id: MOCK_SALES_IDS.RETURN_LINE_ALX_1,
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_ALX_5_AUG,
            product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            batch_id: MOCK_BATCH_IDS.MEDCARE_LOT_2601,
            destination_location_id: MOCK_SALES_LOCATION_IDS.ALX_SCRAP_01,
            quantity_base: 14,
            refund_amount: 138.0,
            disposition: 'SCRAP',
          },
        ],
      },
      detailDto: {
        return_id: MOCK_SALES_IDS.RETURN_ALX_SCRAP,
        organization_id: ORGANIZATION_ID,
        branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
        invoice_id: MOCK_SALES_IDS.INVOICE_ALX_REFUNDED,
        invoice_no: 'INV-MED-ALX-0002',
        return_no: 'RET-MED-ALX-0001',
        status: 'POSTED',
        reason_code: 'DAMAGED_SEAL',
        received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
        received_by_employee_name: 'Omar Khaled',
        approved_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_ALX_NADIA,
        approved_by_employee_name: 'Nadia Mansour',
        refund_amount: 138.0,
        refund_status: 'REFUNDED',
        idempotency_key: 'seed-pos-return-alx-0001',
        received_at: alx8ReturnTime,
        lines: [
          {
            return_line_id: MOCK_SALES_IDS.RETURN_LINE_ALX_1,
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_ALX_5_AUG,
            product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            product_sku: 'MED-AUG-1000',
            product_name: 'Augmentin 1g Film-Coated Tablets',
            batch_id: MOCK_BATCH_IDS.MEDCARE_LOT_2601,
            batch_number: 'MEDCARE-LOT-2601',
            destination_location_id: MOCK_SALES_LOCATION_IDS.ALX_SCRAP_01,
            destination_location_code: 'ALX-SCRAP-01',
            quantity_base: 14,
            refund_amount: 138.0,
            disposition: 'SCRAP',
          },
        ],
        stock_movements: [
          {
            inventory_txn_id: MOCK_SALES_IDS.TXN_RETURN_ALX_1_IN,
            transaction_no: 'TXN-2026-000011',
            transaction_type: 'SALES_RETURN_IN',
            status: 'POSTED',
            posted_at: alx8ReturnTime,
          },
          {
            inventory_txn_id: MOCK_SALES_IDS.TXN_RETURN_ALX_1_SCRAP,
            transaction_no: 'TXN-2026-000012',
            transaction_type: 'SCRAP_OUT',
            status: 'POSTED',
            posted_at: alx8ReturnTime,
          },
        ],
        refunds: [
          {
            refund_id: MOCK_SALES_IDS.REFUND_ALX_1,
            processed_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
            processed_by_employee_name: 'Omar Khaled',
            amount: 138.0,
            method: 'CASH',
            refunded_at: alx8ReturnTime,
          },
        ],
      },
    },
  ];

  const saleIssueSplits = new Map<string, SaleIssueBatchSplit[]>([
    [
      MOCK_SALES_IDS.INVOICE_LINE_DT_1_AUG,
      [
        {
          batch_id: MOCK_BATCH_IDS.MEDCARE_LOT_2601,
          batch_number: 'MEDCARE-LOT-2601',
          location_id: MOCK_SALES_LOCATION_IDS.MAIN_SELLABLE,
          location_code: 'MAIN-SELLABLE',
          quantity_base: 28,
          returned_qty_base: 14,
          unit_cost_base: 7.2,
        },
      ],
    ],
    [
      MOCK_SALES_IDS.INVOICE_LINE_DT_1_PAN,
      [
        {
          batch_id: MOCK_BATCH_IDS.MEDCARE_PAN_01,
          batch_number: 'MEDCARE-PAN-01',
          location_id: MOCK_SALES_LOCATION_IDS.MAIN_SELLABLE,
          location_code: 'MAIN-SELLABLE',
          quantity_base: 24,
          returned_qty_base: 0,
          unit_cost_base: 1.5,
        },
      ],
    ],
    [
      MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
      [
        {
          batch_id: MOCK_BATCH_IDS.MEDCARE_LOT_2602,
          batch_number: 'MEDCARE-LOT-2602',
          location_id: MOCK_SALES_LOCATION_IDS.MAIN_SELLABLE,
          location_code: 'MAIN-SELLABLE',
          quantity_base: 28,
          returned_qty_base: 0,
          unit_cost_base: 7.0,
        },
      ],
    ],
    [
      MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
      [
        {
          batch_id: MOCK_BATCH_IDS.VITAMIN_D3_NON_LOT,
          batch_number: 'NON-LOT',
          location_id: MOCK_SALES_LOCATION_IDS.MAIN_SELLABLE,
          location_code: 'MAIN-SELLABLE',
          quantity_base: 2,
          returned_qty_base: 0,
          unit_cost_base: 65.0,
        },
      ],
    ],
    [
      MOCK_SALES_IDS.INVOICE_LINE_DT_3_OLD,
      [
        {
          batch_id: MOCK_BATCH_IDS.VITAMIN_D3_NON_LOT,
          batch_number: 'NON-LOT',
          location_id: MOCK_SALES_LOCATION_IDS.MAIN_SELLABLE,
          location_code: 'MAIN-SELLABLE',
          quantity_base: 1,
          returned_qty_base: 0,
          unit_cost_base: 22.0,
        },
      ],
    ],
    [
      MOCK_SALES_IDS.INVOICE_LINE_DT_3_PAN,
      [
        {
          batch_id: MOCK_BATCH_IDS.MEDCARE_PAN_01,
          batch_number: 'MEDCARE-PAN-01',
          location_id: MOCK_SALES_LOCATION_IDS.MAIN_SELLABLE,
          location_code: 'MAIN-SELLABLE',
          quantity_base: 24,
          returned_qty_base: 0,
          unit_cost_base: 1.5,
        },
      ],
    ],
    [
      MOCK_SALES_IDS.INVOICE_LINE_ALX_4_AUG,
      [
        {
          batch_id: MOCK_BATCH_IDS.MEDCARE_LOT_2601,
          batch_number: 'MEDCARE-LOT-2601',
          location_id: MOCK_SALES_LOCATION_IDS.ALX_SELL_01,
          location_code: 'ALX-SELL-01',
          quantity_base: 14,
          returned_qty_base: 0,
          unit_cost_base: 7.2,
        },
      ],
    ],
    [
      MOCK_SALES_IDS.INVOICE_LINE_ALX_5_AUG,
      [
        {
          batch_id: MOCK_BATCH_IDS.MEDCARE_LOT_2601,
          batch_number: 'MEDCARE-LOT-2601',
          location_id: MOCK_SALES_LOCATION_IDS.ALX_SELL_01,
          location_code: 'ALX-SELL-01',
          quantity_base: 14,
          returned_qty_base: 14,
          unit_cost_base: 7.2,
        },
      ],
    ],
  ]);

  return {
    catalog: INITIAL_PRODUCTS.map(cloneProduct),
    locations: INITIAL_SALES_LOCATIONS.map((location) => ({ ...location })),
    stockBalances: INITIAL_BALANCES.map(cloneStockBalance),
    orders,
    invoices,
    returns,
    saleIssueSplits,
  };
}

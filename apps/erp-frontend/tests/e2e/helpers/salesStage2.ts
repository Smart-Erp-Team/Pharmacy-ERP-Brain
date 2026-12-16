import { expect, type Locator, type Page } from '@playwright/test';
import {
  buildApiErrorEnvelope,
  type E2eMockErrorEntry,
  type E2eMockResponse,
} from './mswBridge.ts';
import { loginAsWorkspaceUser, trackUncaughtErrors } from './session.ts';

export type Stage2Persona = 'Admin' | 'Pharmacist' | 'Cashier';

export interface Stage2CapabilitiesConfig {
  readonly stage: 1 | 2 | 3;
  readonly runtime_mode: 'Cloud' | 'BranchLocal';
}

export const STAGE2_CAPABILITIES_KEY = 'erp.msw.capabilities';

export const STAGE2_USERS: Readonly<Record<Stage2Persona, string>> = {
  Admin: 'admin@medcare.test',
  Pharmacist: 'sarah.pharm@medcare.test',
  Cashier: 'cashier',
};

export const AUGMENTIN_NAME = 'Augmentin 1g Film-Coated Tablets';
export const AUGMENTIN_BOX_UOM_ID = 'db06a376-50a7-224c-b9c5-4f342c45debb';
export const SEEDED_ORDER_DT_DRAFT_ID = '22222222-9999-4111-8111-000000000003';
export const SEEDED_ORDER_DT_DRAFT_NO = 'POS-MED-DT-0003';
export const SEEDED_INVOICE_DT_PAID_NO = 'INV-MED-DT-0002';

export async function setStage2Capabilities(
  page: Page,
  config: Stage2CapabilitiesConfig
): Promise<void> {
  await page.addInitScript(
    ({ key, payload }: { key: string; payload: Stage2CapabilitiesConfig }) => {
      window.sessionStorage.setItem(key, JSON.stringify(payload));
    },
    { key: STAGE2_CAPABILITIES_KEY, payload: config }
  );
}

export async function loginStage2User(
  page: Page,
  persona: Stage2Persona,
  config: Stage2CapabilitiesConfig,
  startPath = '/login'
): Promise<string[]> {
  const errors = trackUncaughtErrors(page);
  await setStage2Capabilities(page, config);
  await loginAsWorkspaceUser(page, startPath, {
    username: STAGE2_USERS[persona],
  });
  return errors;
}

export async function addCatalogLineInPos(
  page: Page,
  options: {
    readonly searchTerm: string;
    readonly productName: string;
    readonly uomId?: string;
    readonly quantity: string;
  }
): Promise<void> {
  await page.getByLabel('Search catalog').fill(options.searchTerm);
  const catalogList = page.getByRole('list', { name: 'Catalog products' });
  const itemRow = catalogList
    .getByRole('listitem')
    .filter({ hasText: options.productName });
  await expect(itemRow).toBeVisible();
  await itemRow.getByRole('button', { name: 'Select' }).click();

  const queue = page.getByRole('region', { name: 'Selected Drugs Queue' });
  const stagedRow = queue
    .getByRole('listitem')
    .filter({ hasText: options.productName });
  await expect(stagedRow).toBeVisible();
  const uomSelect = stagedRow.getByLabel(
    `Sellable unit for ${options.productName}`
  );
  await expect(uomSelect).toBeVisible();
  if (options.uomId) {
    await uomSelect.selectOption(options.uomId);
  }
  await stagedRow
    .getByLabel(`Quantity for ${options.productName}`, { exact: true })
    .fill(options.quantity);
  await stagedRow.getByRole('button', { name: '+ Add' }).click();
}

/**
 * Registers an MSW error override in the active document only (NOT addInitScript),
 * so a subsequent `page.reload()` clears the failure and lets real MSW respond.
 */
export async function mockTransientApiError(
  page: Page,
  entry: E2eMockErrorEntry
): Promise<void> {
  const response: E2eMockResponse = {
    method: entry.method.toUpperCase(),
    path: entry.path,
    status: entry.status,
    body: buildApiErrorEnvelope(
      entry.code,
      entry.message,
      entry.traceId,
      entry.details
    ),
  };
  await page.evaluate((item: E2eMockResponse) => {
    const mocks = (window.__ERP_E2E_MOCKS__ ??= { responses: [], gates: {} });
    mocks.responses = [
      ...mocks.responses.filter(
        (cur) => !(cur.method === item.method && cur.path === item.path)
      ),
      item,
    ];
  }, response);
}

export async function openCashCheckoutDialog(
  page: Page,
  triggerName = 'Proceed to Cash Checkout'
): Promise<Locator> {
  await page.getByRole('button', { name: triggerName }).click();
  const dialog = page.getByRole('dialog', { name: 'Cash Checkout' });
  await expect(dialog).toBeVisible();
  return dialog;
}

export function trackCompleteIdempotencyKeys(
  page: Page,
  completePath: string
): string[] {
  const keys: string[] = [];
  page.on('request', (req) => {
    if (req.method() === 'POST' && new URL(req.url()).pathname === completePath)
      keys.push(req.headers()['idempotency-key'] ?? '');
  });
  return keys;
}

export async function openSeededDraftOrder(page: Page): Promise<void> {
  await page.goto(`/sales-orders/${SEEDED_ORDER_DT_DRAFT_ID}`);
  const title = page.getByRole('heading', { name: SEEDED_ORDER_DT_DRAFT_NO });
  await expect(title).toBeVisible();
}

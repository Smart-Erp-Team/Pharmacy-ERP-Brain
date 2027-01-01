import { describe, expect, it } from 'vitest';
import { ContractValidationError } from './normalizers';
import {
  normalizeActivateLocalNodeResponse,
  normalizeLocalNodeResetResponse,
  normalizeLocalNodeStatus,
  normalizeLocalNodeSyncNowResponse,
} from './localNodeNormalizers';

function expectInvalidResponse(fn: () => unknown, endpoint?: string): void {
  try {
    fn();
    expect.fail('Expected ContractValidationError to be thrown');
  } catch (error: unknown) {
    expect(error).toBeInstanceOf(ContractValidationError);
    if (error instanceof ContractValidationError) {
      expect(error.code).toBe('INVALID_RESPONSE');
      if (endpoint !== undefined) {
        expect(error.endpoint).toBe(endpoint);
      }
    }
  }
}

const VALID_ENROLLED_STATUS = {
  runtime_mode: 'BranchLocal',
  is_enrolled: true,
  organization_id: '11111111-1111-4111-8111-111111111101',
  branch_id: '11111111-2222-4111-8111-000000000001',
  branch_code: 'MED-DT',
  branch_name: 'MedCare - Downtown',
  cloud_base_url: 'http://localhost:5001',
  last_bootstrap_at: '2026-12-07T20:00:00Z',
  pending_outbox_count: 3,
  credential_expires_at: null,
  auth_failed: false,
  last_sync_error_code: null,
  last_sync_error_message: null,
  parked_outbox_count: 0,
  conflict_halted: false,
};

const VALID_UNENROLLED_STATUS = {
  runtime_mode: 'BranchLocal',
  is_enrolled: false,
  organization_id: null,
  branch_id: null,
  branch_code: null,
  branch_name: null,
  cloud_base_url: null,
  last_bootstrap_at: null,
  pending_outbox_count: 0,
  credential_expires_at: null,
  auth_failed: false,
  last_sync_error_code: null,
  last_sync_error_message: null,
  parked_outbox_count: 0,
  conflict_halted: false,
};

const VALID_ACTIVATE_RESPONSE = {
  organization_id: '11111111-1111-4111-8111-111111111101',
  organization_code: 'MEDCARE',
  branch_id: '11111111-2222-4111-8111-000000000001',
  branch_code: 'MED-DT',
  branch_name: 'MedCare - Downtown',
  cloud_base_url: 'http://localhost:5001',
  credential_expires_at: '2027-12-07T20:00:00Z',
  bootstrap_applied: true,
  synced_at: '2026-12-07T20:05:00Z',
  employees_synced: 12,
  users_synced: 6,
  categories_synced: 8,
  products_synced: 120,
  product_uoms_synced: 240,
  locations_synced: 4,
  reorder_rules_synced: 45,
  inventory_batches_synced: 42,
  stock_balances_synced: 48,
  sales_orders_synced: 20,
  sales_invoices_synced: 13,
  sales_payments_synced: 13,
  sales_returns_synced: 5,
  sales_refunds_synced: 4,
  inventory_txns_synced: 56,
};

const VALID_SYNC_NOW_RESPONSE = {
  executed: true,
  synced_operations_count: 5,
  conflict_halted: false,
  pull_pages_applied: 2,
  bootstrap_applied: false,
  had_transient_failure: false,
  pending_outbox_count: 0,
  auth_failed: false,
  last_sync_error_code: null,
  last_sync_error_message: null,
  parked_outbox_count: 0,
};

const VALID_RESET_RESPONSE = {
  reset: true,
  local_data_cleared: true,
  synced_operations_count: 0,
  is_enrolled: false,
  message: 'Local node credentials and state have been reset.',
};

describe('normalizeLocalNodeStatus', () => {
  it('accepts valid enrolled and unenrolled LocalNodeStatusDto payloads', () => {
    expect(
      normalizeLocalNodeStatus(VALID_ENROLLED_STATUS, '/local-node/status')
    ).toEqual(VALID_ENROLLED_STATUS);

    expect(
      normalizeLocalNodeStatus(VALID_UNENROLLED_STATUS, '/local-node/status')
    ).toEqual(VALID_UNENROLLED_STATUS);
  });

  it('rejects non-objects, invalid enums, wrong types, and negative counts', () => {
    const endpoint = '/local-node/status';

    expectInvalidResponse(
      () => normalizeLocalNodeStatus(null, endpoint),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeStatus(
          { ...VALID_ENROLLED_STATUS, runtime_mode: 'Edge' },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeStatus(
          { ...VALID_ENROLLED_STATUS, is_enrolled: 'true' },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeStatus(
          { ...VALID_ENROLLED_STATUS, branch_code: 42 },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeStatus(
          { ...VALID_ENROLLED_STATUS, pending_outbox_count: -1 },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeStatus(
          { ...VALID_ENROLLED_STATUS, pending_outbox_count: 1.5 },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeStatus(
          { ...VALID_UNENROLLED_STATUS, organization_id: undefined },
          endpoint
        ),
      endpoint
    );
  });
});

describe('normalizeActivateLocalNodeResponse', () => {
  it('accepts a valid ActivateLocalNodeResponse payload', () => {
    expect(
      normalizeActivateLocalNodeResponse(
        VALID_ACTIVATE_RESPONSE,
        '/local-node/activate'
      )
    ).toEqual(VALID_ACTIVATE_RESPONSE);
  });

  it('rejects missing strings, non-booleans, and invalid synced counts', () => {
    const endpoint = '/local-node/activate';

    expectInvalidResponse(
      () => normalizeActivateLocalNodeResponse([], endpoint),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeActivateLocalNodeResponse(
          { ...VALID_ACTIVATE_RESPONSE, organization_code: '   ' },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeActivateLocalNodeResponse(
          { ...VALID_ACTIVATE_RESPONSE, bootstrap_applied: 1 },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeActivateLocalNodeResponse(
          { ...VALID_ACTIVATE_RESPONSE, products_synced: -3 },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeActivateLocalNodeResponse(
          { ...VALID_ACTIVATE_RESPONSE, reorder_rules_synced: '45' },
          endpoint
        ),
      endpoint
    );
  });
});

describe('normalizeLocalNodeSyncNowResponse', () => {
  it('accepts a valid LocalNodeSyncNowResponse payload', () => {
    expect(
      normalizeLocalNodeSyncNowResponse(
        VALID_SYNC_NOW_RESPONSE,
        '/local-node/sync-now'
      )
    ).toEqual(VALID_SYNC_NOW_RESPONSE);
  });

  it('rejects malformed booleans and negative or non-integer counters', () => {
    const endpoint = '/local-node/sync-now';

    expectInvalidResponse(
      () => normalizeLocalNodeSyncNowResponse('bad', endpoint),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeSyncNowResponse(
          { ...VALID_SYNC_NOW_RESPONSE, executed: 'yes' },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeSyncNowResponse(
          { ...VALID_SYNC_NOW_RESPONSE, conflict_halted: null },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeSyncNowResponse(
          { ...VALID_SYNC_NOW_RESPONSE, pull_pages_applied: -1 },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeSyncNowResponse(
          { ...VALID_SYNC_NOW_RESPONSE, pending_outbox_count: 2.2 },
          endpoint
        ),
      endpoint
    );
  });
});

describe('normalizeLocalNodeResetResponse', () => {
  it('accepts a valid LocalNodeResetResponse payload', () => {
    expect(
      normalizeLocalNodeResetResponse(VALID_RESET_RESPONSE, '/local-node/reset')
    ).toEqual(VALID_RESET_RESPONSE);
  });

  it('rejects missing fields or invalid types', () => {
    const endpoint = '/local-node/reset';

    expectInvalidResponse(
      () => normalizeLocalNodeResetResponse(null, endpoint),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeResetResponse(
          { ...VALID_RESET_RESPONSE, reset: 'true' },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeResetResponse(
          { ...VALID_RESET_RESPONSE, is_enrolled: 0 },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeLocalNodeResetResponse(
          { ...VALID_RESET_RESPONSE, message: '' },
          endpoint
        ),
      endpoint
    );
  });
});

describe('full-history counters', () => {
  it.each([
    'inventory_batches_synced',
    'stock_balances_synced',
    'sales_orders_synced',
    'sales_invoices_synced',
    'sales_payments_synced',
    'sales_returns_synced',
    'sales_refunds_synced',
    'inventory_txns_synced',
  ])('validates %s', (field) => {
    expect(
      normalizeActivateLocalNodeResponse({
        ...VALID_ACTIVATE_RESPONSE,
        [field]: 0,
      })
    ).toMatchObject({ [field]: 0 });
    for (const value of [undefined, 2147483648, -1, 1.2, '3'])
      expectInvalidResponse(() =>
        normalizeActivateLocalNodeResponse({
          ...VALID_ACTIVATE_RESPONSE,
          [field]: value,
        })
      );
  });
  it('requires a real boolean and non-negative drain count', () => {
    for (const value of [undefined, 2147483648, -1, 0.5, '2'])
      expectInvalidResponse(() =>
        normalizeLocalNodeResetResponse({
          ...VALID_RESET_RESPONSE,
          synced_operations_count: value,
        })
      );
    for (const value of [undefined, 1, 'true'])
      expectInvalidResponse(() =>
        normalizeLocalNodeResetResponse({
          ...VALID_RESET_RESPONSE,
          local_data_cleared: value,
        })
      );
  });
});

it('rejects Cloud data from a BranchLocal-only endpoint', () => {
  expectInvalidResponse(() =>
    normalizeLocalNodeStatus({
      ...VALID_ENROLLED_STATUS,
      runtime_mode: 'Cloud',
    })
  );
});
it('rejects invalid or offset-free timestamps and preserves the valid int32 limit', () => {
  for (const value of [
    '2026-02-30T20:00:00Z',
    'not-a-date',
    '2026-12-10T12:00:00',
  ]) {
    expectInvalidResponse(() =>
      normalizeLocalNodeStatus({
        ...VALID_ENROLLED_STATUS,
        last_bootstrap_at: value,
      })
    );
    expectInvalidResponse(() =>
      normalizeActivateLocalNodeResponse({
        ...VALID_ACTIVATE_RESPONSE,
        synced_at: value,
      })
    );
    expectInvalidResponse(() =>
      normalizeActivateLocalNodeResponse({
        ...VALID_ACTIVATE_RESPONSE,
        credential_expires_at: value,
      })
    );
  }
  expect(
    normalizeLocalNodeResetResponse({
      ...VALID_RESET_RESPONSE,
      synced_operations_count: 2147483647,
    }).synced_operations_count
  ).toBe(2147483647);
});

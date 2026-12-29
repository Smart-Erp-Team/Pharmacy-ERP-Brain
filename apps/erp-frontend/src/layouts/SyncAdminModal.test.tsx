/** @vitest-environment jsdom */
import { cleanup, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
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
import { syncApiClientBaseUrl } from '../lib/api/client';
import { tokenStorage } from '../lib/auth/tokenStorage';
import {
  ADMIN_MOCK_USER,
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  setMockCapabilities,
} from '../mocks/handlers';
import {
  resetMockLocalNode,
  setMockSyncConflicts,
  setMockSyncReconciliations,
} from '../mocks/localNodeHandlers';
import { useAuthStore } from '../stores/authStore';
import { renderWithProviders } from '../test/renderWithProviders';
import type {
  NormalizedSyncConflictItem,
  NormalizedSyncConflictReconciliation,
} from '../types/api';
import { RetrySyncConflictModal } from './RetrySyncConflictModal';

const server = setupServer(...handlers);

const HEAD_CONFLICT: NormalizedSyncConflictItem = {
  operation_id: '11111111-1111-4111-8111-111111111111',
  branch_id: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb',
  branch_code: 'MED-DT',
  branch_name: 'MedCare Downtown',
  branch_sequence: 10,
  operation_type: 'COMPLETE_SALES_ORDER',
  processing_status: 'CONFLICT',
  result_code: 'CONFLICT',
  received_at: '2026-12-20T09:30:00+00:00',
  is_head_of_line: true,
  document_summary: {
    document_no: 'INV-1001',
    line_count: 3,
    total_amount: 420.5,
    total_quantity_base: 5,
    is_payload_corrupt: false,
  },
  reconciliation_status: 'NONE',
  last_error_code: 'OUT_OF_STOCK',
  last_error_message: 'Batch balance insufficient.',
};

const SECOND_CONFLICT: NormalizedSyncConflictItem = {
  ...HEAD_CONFLICT,
  operation_id: '22222222-2222-4222-8222-222222222222',
  branch_sequence: 11,
  is_head_of_line: false,
  operation_type: 'POST_SALES_RETURN',
  document_summary: {
    document_no: 'RET-2002',
    line_count: 1,
    total_amount: null,
    total_quantity_base: null,
    is_payload_corrupt: true,
  },
};

const CORRUPT_RECONCILIATION: NormalizedSyncConflictReconciliation = {
  reconciliation_id: '33333333-3333-4333-8333-333333333333',
  organization_id: ADMIN_MOCK_USER.organization_id,
  branch_id: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb',
  branch_code: 'MED-DT',
  branch_name: 'MedCare Downtown',
  operation_id: '44444444-4444-4444-8444-444444444444',
  branch_sequence: 8,
  operation_type: 'POST_INVENTORY_ADJUSTMENT',
  discarded_by_user_id: ADMIN_MOCK_USER.user_id,
  discarded_at: '2026-12-20T08:00:00+00:00',
  discard_reason_code: 'CORRUPT_OR_STALE_PAYLOAD',
  discard_reason_note: 'Corrupted payload quarantined.',
  reconciliation_status: 'PENDING_REVIEW',
  resolution_note: null,
  resolved_by_user_id: null,
  resolved_at: null,
  extracted_summary_json: '{bad-json-here',
};

async function signInCloudSyncAdmin(): Promise<void> {
  setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
  await useAuthStore.getState().login({
    organization_code: 'MEDCARE',
    username: ADMIN_MOCK_USER.username,
    password: 'CurrentPassword123!',
  });
  useAuthStore.setState((state) => ({
    currentUser: state.currentUser
      ? {
          ...state.currentUser,
          scopes: Array.from(
            new Set([...state.currentUser.scopes, 'sync:retry' as const])
          ),
        }
      : null,
  }));
}

beforeAll(() => server.listen());
beforeEach(() => {
  resetMockAuth();
  resetMockCapabilities();
  resetMockLocalNode();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
});
afterEach(() => {
  cleanup();
  server.resetHandlers();
  resetMockAuth();
  resetMockCapabilities();
  resetMockLocalNode();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
});
afterAll(() => server.close());

describe('RetrySyncConflictModal (Cloud Sync Admin)', () => {
  it('auto-selects head-of-line conflict, disables actions for non-head rows, and validates custom retry reason', async () => {
    const user = userEvent.setup();
    await signInCloudSyncAdmin();
    setMockSyncConflicts([HEAD_CONFLICT, SECOND_CONFLICT]);

    renderWithProviders(<RetrySyncConflictModal open onClose={() => {}} />, {
      initialEntries: ['/'],
    });

    expect(await screen.findByText('INV-1001')).toBeDefined();
    expect(screen.getByText('Needs attention first')).toBeDefined();
    expect(screen.getByText('Unreadable offline record')).toBeDefined();

    // Selecting non-head-of-line operation disables actions with clear copy.
    await user.click(screen.getByRole('button', { name: /Item #11/i }));
    expect(
      screen.getByText(
        'Resolve the earliest blocked update for this branch first.'
      )
    ).toBeDefined();

    // Switch back to head-of-line and test Other custom reason validation.
    await user.click(screen.getByRole('button', { name: /Item #10/i }));
    await user.selectOptions(screen.getByLabelText('Retry reason'), 'OTHER');
    const customTextarea = screen.getByLabelText('Custom retry reason');
    await user.type(customTextarea, 'hi');
    const actionPanel = screen.getByRole('region', {
      name: 'Selected operation actions',
    });
    const submitBtn = within(actionPanel)
      .getAllByRole('button', { name: 'Retry Operation' })
      .at(-1);
    if (!submitBtn) throw new Error('Expected Retry Operation submit button');
    await user.click(submitBtn);

    expect(
      await screen.findByText('Retry reason must be at least 3 characters.')
    ).toBeDefined();

    await user.clear(customTextarea);
    await user.type(customTextarea, 'Batch restocked and verified by admin.');
    await user.click(submitBtn);

    expect(await screen.findByText('Retry outcome')).toBeDefined();
    expect(await screen.findByText('Applied')).toBeDefined();
  });

  it('discards head-of-line conflict, preserves outcome after refresh, and resolves created reconciliation', async () => {
    const user = userEvent.setup();
    await signInCloudSyncAdmin();
    setMockSyncConflicts([HEAD_CONFLICT]);

    renderWithProviders(<RetrySyncConflictModal open onClose={() => {}} />, {
      initialEntries: ['/'],
    });

    expect(await screen.findByText('INV-1001')).toBeDefined();
    await user.click(
      screen.getByRole('tab', { name: 'Skip & Flag for Review' })
    );

    // Test OTHER validation first
    await user.selectOptions(screen.getByLabelText('Reason code'), 'OTHER');
    await user.type(screen.getByLabelText('Custom reason code'), 'OTHER');
    await user.selectOptions(screen.getByLabelText('Reason details'), 'OTHER');
    await user.type(screen.getByLabelText('Custom reason explanation'), 'no');
    const actionPanel = screen.getByRole('region', {
      name: 'Selected operation actions',
    });
    const discardSubmit = within(actionPanel)
      .getAllByRole('button', { name: 'Skip & Flag for Review' })
      .at(-1);
    if (!discardSubmit)
      throw new Error('Expected Skip & Flag for Review submit button');
    await user.click(discardSubmit);
    expect(
      await screen.findByText(
        'Enter a specific reason code instead of "OTHER".'
      )
    ).toBeDefined();
    expect(
      await screen.findByText('Explanation must be at least 3 characters.')
    ).toBeDefined();

    // Valid custom discard
    await user.clear(screen.getByLabelText('Custom reason code'));
    await user.type(
      screen.getByLabelText('Custom reason code'),
      'DUPLICATE_OFFLINE_SALE'
    );
    await user.clear(screen.getByLabelText('Custom reason explanation'));
    await user.type(
      screen.getByLabelText('Custom reason explanation'),
      'Verified duplicate offline receipt already posted.'
    );
    await user.click(discardSubmit);

    expect(
      await screen.findByText('Skipped & flagged for review')
    ).toBeDefined();
    expect(
      screen.getByText(/Remaining branch updates can now sync/i)
    ).toBeDefined();

    // Switch directly to Reconciliations tab and resolve item.
    await user.click(
      screen.getByRole('button', { name: 'Open Reconciliations' })
    );
    expect(await screen.findByText('INV-1001')).toBeDefined();
    await user.click(screen.getByRole('button', { name: 'Resolve' }));
    await user.selectOptions(
      screen.getByLabelText('Resolution outcome'),
      'RESOLVED_ADJUSTED'
    );
    await user.selectOptions(
      screen.getByLabelText('Resolution note'),
      'Inventory adjustment posted to match physical count'
    );
    await user.click(
      screen.getByRole('button', { name: 'Confirm Resolution' })
    );

    expect(
      await screen.findByText('No pending reconciliations.')
    ).toBeDefined();
    await user.selectOptions(screen.getByLabelText('Status'), 'ALL');
    expect(await screen.findByText('Resolved · Adjusted')).toBeDefined();
  });

  it('safely falls back on unparseable extracted_summary_json and resolves as RESOLVED_NO_ACTION', async () => {
    const user = userEvent.setup();
    await signInCloudSyncAdmin();
    setMockSyncReconciliations([CORRUPT_RECONCILIATION]);

    renderWithProviders(<RetrySyncConflictModal open onClose={() => {}} />, {
      initialEntries: ['/'],
    });

    await user.click(screen.getByRole('tab', { name: 'Reconciliations' }));
    expect(await screen.findByText('Summary unavailable')).toBeDefined();
    expect(screen.queryByText('{bad-json-here')).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Resolve' }));
    await user.selectOptions(
      screen.getByLabelText('Resolution outcome'),
      'RESOLVED_NO_ACTION'
    );
    await user.selectOptions(screen.getByLabelText('Resolution note'), 'OTHER');
    await user.type(
      screen.getByLabelText('Custom resolution note'),
      'Verified no stock impact after audit.'
    );
    await user.click(
      screen.getByRole('button', { name: 'Confirm Resolution' })
    );

    expect(
      await screen.findByText('No pending reconciliations.')
    ).toBeDefined();
  });

  it('selects row when clicking a non-first cell and preserves state across tab switches', async () => {
    const user = userEvent.setup();
    await signInCloudSyncAdmin();
    setMockSyncConflicts([HEAD_CONFLICT, SECOND_CONFLICT]);

    renderWithProviders(<RetrySyncConflictModal open onClose={() => {}} />, {
      initialEntries: ['/'],
    });

    expect(await screen.findByText('INV-1001')).toBeDefined();

    // Click inside a non-first cell ("Unreadable offline record" badge in column 2)
    await user.click(screen.getByText('Unreadable offline record'));
    expect(
      screen.getByText(
        'Resolve the earliest blocked update for this branch first.'
      )
    ).toBeDefined();

    // Change filter, switch tabs, switch back — filter and selection remain intact.
    await user.selectOptions(screen.getByLabelText('Status'), 'ALL');
    expect(await screen.findByText('Unreadable offline record')).toBeDefined();

    await user.click(screen.getByRole('tab', { name: 'Reconciliations' }));
    expect(
      await screen.findByText('No pending reconciliations.')
    ).toBeDefined();

    await user.click(screen.getByRole('tab', { name: 'Blocked Updates' }));
    const statusSelect = screen.getByLabelText('Status');
    expect(
      statusSelect instanceof HTMLSelectElement ? statusSelect.value : ''
    ).toBe('ALL');
  });

  it('keeps previous rows visible on filter refetch and disables close & tabs while mutating', async () => {
    const user = userEvent.setup();
    await signInCloudSyncAdmin();
    const validSecond: NormalizedSyncConflictItem = {
      ...SECOND_CONFLICT,
      document_summary: {
        ...SECOND_CONFLICT.document_summary,
        is_payload_corrupt: false,
      },
    };
    setMockSyncConflicts([HEAD_CONFLICT, validSecond]);

    let releaseFilter!: () => void;
    const filterGate = new Promise<void>((resolve) => {
      releaseFilter = resolve;
    });
    let releaseRetry!: () => void;
    const retryGate = new Promise<void>((resolve) => {
      releaseRetry = resolve;
    });

    server.use(
      http.get('*/api/v1/sync/conflicts', async ({ request }) => {
        const url = new URL(request.url);
        if (url.searchParams.get('status') === 'ALL') {
          await filterGate;
          return HttpResponse.json({
            items: [validSecond],
            page: 1,
            page_size: 10,
            total_count: 1,
            next_cursor: null,
          });
        }
        return HttpResponse.json({
          items: [HEAD_CONFLICT, validSecond],
          page: 1,
          page_size: 10,
          total_count: 2,
          next_cursor: null,
        });
      }),
      http.post('*/api/v1/sync/operations/:operationId/retry', async () => {
        await retryGate;
        return HttpResponse.json({
          operation_id: HEAD_CONFLICT.operation_id,
          branch_sequence: HEAD_CONFLICT.branch_sequence,
          status: 'APPLIED',
          expected_next_sequence: HEAD_CONFLICT.branch_sequence + 1,
          conflict_code: null,
          message: 'Applied after restock.',
          details: [],
        });
      })
    );

    renderWithProviders(<RetrySyncConflictModal open onClose={() => {}} />, {
      initialEntries: ['/'],
    });

    expect(await screen.findByText('INV-1001')).toBeDefined();

    // Changing filter keeps previous rows rendered (no skeleton collapse).
    await user.selectOptions(screen.getByLabelText('Status'), 'ALL');
    expect(screen.getByText('INV-1001')).toBeDefined();
    releaseFilter();
    await waitFor(() => expect(screen.queryByText('INV-1001')).toBeNull());
    expect(screen.getByText('RET-2002')).toBeDefined();

    // Switch back to CONFLICT and trigger retry mutation to verify close/tabs lock.
    await user.selectOptions(screen.getByLabelText('Status'), 'CONFLICT');
    expect(await screen.findByText('INV-1001')).toBeDefined();
    await user.click(screen.getByText('INV-1001'));
    await user.selectOptions(
      screen.getByLabelText('Retry reason'),
      'Stock or batch issue resolved in Central Office'
    );
    const actionPanel = screen.getByRole('region', {
      name: 'Selected operation actions',
    });
    const submitBtn = within(actionPanel)
      .getAllByRole('button', { name: 'Retry Operation' })
      .at(-1);
    if (!submitBtn) throw new Error('Expected Retry Operation submit button');
    await user.click(submitBtn);

    await waitFor(() => {
      expect(
        screen.getByRole('button', { name: 'Close' }).hasAttribute('disabled')
      ).toBe(true);
      expect(
        screen
          .getByRole('button', { name: 'Close dialog' })
          .hasAttribute('disabled')
      ).toBe(true);
      expect(
        screen
          .getByRole('tab', { name: 'Reconciliations' })
          .hasAttribute('disabled')
      ).toBe(true);
      expect(screen.getByLabelText('Branch').hasAttribute('disabled')).toBe(
        true
      );
      expect(screen.getByLabelText('Status').hasAttribute('disabled')).toBe(
        true
      );
      expect(
        screen.getByRole('button', { name: 'Refresh' }).hasAttribute('disabled')
      ).toBe(true);
      expect(
        screen
          .getByRole('button', { name: /Item #11/i })
          .hasAttribute('disabled')
      ).toBe(true);
      expect(
        screen
          .getByRole('tab', { name: 'Skip & Flag for Review' })
          .hasAttribute('disabled')
      ).toBe(true);
    });

    releaseRetry();
    await waitFor(() => {
      expect(
        screen.getByRole('button', { name: 'Close' }).hasAttribute('disabled')
      ).toBe(false);
    });
  });

  it('supports PARKED filter, Park action (with opaque confirmation), Discard on FAILED/PARKED, Retry on PARKED 409 error, and DEPENDENCY_PARKED guidance', async () => {
    const user = userEvent.setup();
    await signInCloudSyncAdmin();

    const failedHead: NormalizedSyncConflictItem = {
      ...HEAD_CONFLICT,
      operation_id: '55555555-5555-4555-8555-555555555555',
      branch_sequence: 20,
      processing_status: 'FAILED',
      result_code: 'FAILED',
      is_head_of_line: true,
      document_summary: {
        ...HEAD_CONFLICT.document_summary,
        document_no: 'INV-FAIL-20',
        is_payload_corrupt: true,
      },
      last_error_code: 'DEPENDENCY_PARKED',
      last_error_message: 'Blocked by earlier parked operation.',
    };
    const parkedItem: NormalizedSyncConflictItem = {
      ...HEAD_CONFLICT,
      operation_id: '66666666-6666-4666-8666-666666666666',
      branch_sequence: 19,
      processing_status: 'PARKED',
      result_code: 'CONFLICT',
      is_head_of_line: false,
      document_summary: {
        ...HEAD_CONFLICT.document_summary,
        document_no: 'INV-PARK-19',
        is_payload_corrupt: false,
      },
    };
    setMockSyncConflicts([HEAD_CONFLICT, failedHead, parkedItem]);

    renderWithProviders(<RetrySyncConflictModal open onClose={() => {}} />, {
      initialEntries: ['/'],
    });

    // Head-of-line CONFLICT can be parked (non-opaque: no opaque checkbox shown)
    expect(await screen.findByText('INV-1001')).toBeDefined();
    await user.click(screen.getByRole('tab', { name: 'Park' }));
    expect(screen.queryByRole('checkbox')).toBeNull();
    await user.selectOptions(
      screen.getByLabelText('Park reason'),
      'Bypass temporarily so newer branch sales can keep syncing'
    );
    await user.click(screen.getByRole('button', { name: 'Park Update' }));
    expect(await screen.findByText('Update parked')).toBeDefined();

    // Switch filter to FAILED: DEPENDENCY_PARKED guidance + Park with opaque checkbox + Discard enabled
    await user.selectOptions(screen.getByLabelText('Status'), 'FAILED');
    expect(await screen.findByText('Unreadable offline record')).toBeDefined();
    expect(
      screen.getByText('Waiting on an earlier parked update')
    ).toBeDefined();
    await user.click(screen.getByRole('tab', { name: 'Park' }));
    const opaqueCheckbox = screen.getByRole('checkbox');
    expect(opaqueCheckbox).toBeDefined();
    await user.selectOptions(
      screen.getByLabelText('Park reason'),
      'Bypass temporarily so newer branch sales can keep syncing'
    );
    await user.click(opaqueCheckbox);
    await user.click(screen.getByRole('button', { name: 'Park Update' }));
    expect(await screen.findByText('Update parked')).toBeDefined();

    // Switch filter to PARKED: shows parked items, supports Retry (with 409 INVALID_STATE_TRANSITION feedback) and Discard
    await user.selectOptions(screen.getByLabelText('Status'), 'PARKED');
    expect(await screen.findByText('INV-PARK-19')).toBeDefined();
    await user.click(screen.getByText('INV-PARK-19'));

    server.use(
      http.post(
        '*/api/v1/sync/operations/:operationId/retry',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'INVALID_STATE_TRANSITION',
                message:
                  'An earlier overlapping parked operation (#18) must be resolved before retrying this item.',
                details: [],
                trace_id: 'trace-park-retry-409',
              },
            },
            { status: 409 }
          ),
        { once: true }
      )
    );

    await user.selectOptions(
      screen.getByLabelText('Retry reason'),
      'Stock or batch issue resolved in Central Office'
    );
    const actionPanel = screen.getByRole('region', {
      name: 'Selected operation actions',
    });
    const retrySubmit = within(actionPanel)
      .getAllByRole('button', { name: 'Retry Operation' })
      .at(-1);
    if (!retrySubmit) throw new Error('Expected Retry Operation submit button');
    await user.click(retrySubmit);

    expect(
      await screen.findByText('Earlier parked update must be resolved first')
    ).toBeDefined();
    expect(
      screen.getByText(/earlier overlapping parked operation/i)
    ).toBeDefined();

    // Discard works on PARKED row as well
    await user.click(
      screen.getByRole('tab', { name: 'Skip & Flag for Review' })
    );
    await user.selectOptions(
      screen.getByLabelText('Reason code'),
      'DUPLICATE_OPERATION'
    );
    await user.selectOptions(
      screen.getByLabelText('Reason details'),
      'Confirmed duplicate entry; original transaction already posted'
    );
    const discardSubmit = within(actionPanel)
      .getAllByRole('button', { name: 'Skip & Flag for Review' })
      .at(-1);
    if (!discardSubmit) throw new Error('Expected discard submit button');
    await user.click(discardSubmit);
    expect(
      await screen.findByText('Skipped & flagged for review')
    ).toBeDefined();
  });

  it('hides Retry button and shows Branch access restricted on 403 FORBIDDEN_BRANCH from /sync/conflicts (CSA-10)', async () => {
    await signInCloudSyncAdmin();
    server.use(
      http.get('*/api/v1/sync/conflicts', () =>
        HttpResponse.json(
          {
            error: {
              code: 'FORBIDDEN_BRANCH',
              message: 'Not authorized for this branch.',
              details: [],
              trace_id: 'trace-sync-403-branch',
            },
          },
          { status: 403 }
        )
      )
    );

    renderWithProviders(<RetrySyncConflictModal open onClose={() => {}} />, {
      initialEntries: ['/'],
    });

    expect(await screen.findByText('Branch access restricted')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
  });
});

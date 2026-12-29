import { describe, expect, it } from 'vitest';
import { ApiClientError } from '../lib/api/client';
import {
  formatSyncAdminMutationError,
  processingStatusVariant,
} from './syncAdminSchemas';

describe('formatSyncAdminMutationError (CSA-07/CSA-08/CSA-09)', () => {
  it('does NOT misdiagnose status-changed-to-PARKED as an earlier parked blocker and strips raw GUIDs', () => {
    const statusChanged = new ApiClientError(
      {
        code: 'INVALID_STATE_TRANSITION',
        message:
          "Sync operation '11111111-2222-3333-4444-555555555555' cannot be retried because its processing status is 'PARKED'; expected 'CONFLICT' or 'PARKED'.",
      },
      409
    );

    const res = formatSyncAdminMutationError(statusChanged, {
      action: 'retry',
      defaultTitle: 'Retry failed',
      fallbackMessage: 'Unable to retry.',
    });
    expect(res.title).toBe('Operation status changed');
    expect(res.message).not.toContain('11111111-2222-3333-4444-555555555555');
  });

  it('distinguishes earlier parked blocker, not queue head, concurrent 409 CONFLICT, FORBIDDEN_BRANCH, and Cloud-only 404', () => {
    const parkedBlocker = formatSyncAdminMutationError(
      new ApiClientError(
        {
          code: 'INVALID_STATE_TRANSITION',
          message:
            "Parked sync operation '11111111-2222-3333-4444-555555555555' (sequence 12) cannot be retried before earlier overlapping parked operation 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee' (sequence 10) is resolved or discarded.",
        },
        409
      ),
      {
        action: 'retry',
        defaultTitle: 'Retry failed',
        fallbackMessage: 'Unable to retry.',
      }
    );
    expect(parkedBlocker.title).toBe(
      'Earlier parked update must be resolved first'
    );
    expect(parkedBlocker.message).toContain('(sequence 12)');
    expect(parkedBlocker.message).not.toContain(
      '11111111-2222-3333-4444-555555555555'
    );

    const notHead = formatSyncAdminMutationError(
      new ApiClientError(
        {
          code: 'INVALID_STATE_TRANSITION',
          message:
            "Sync operation '11111111-2222-3333-4444-555555555555' at branch sequence 5 is not at the branch queue head (expected next contiguous sequence 4).",
        },
        409
      ),
      {
        action: 'park',
        defaultTitle: 'Could not park update',
        fallbackMessage: 'Unable to park.',
      }
    );
    expect(notHead.title).toBe('Earlier blocked update must be resolved first');

    const concurrent = formatSyncAdminMutationError(
      new ApiClientError(
        {
          code: 'CONFLICT',
          message:
            'The request conflicted with a concurrent transaction. Please retry.',
        },
        409
      ),
      {
        action: 'discard',
        defaultTitle: 'Discard failed',
        fallbackMessage: 'Unable to discard.',
      }
    );
    expect(concurrent.title).toBe('Concurrent update in progress');

    const forbiddenBranch = formatSyncAdminMutationError(
      new ApiClientError(
        { code: 'FORBIDDEN_BRANCH', message: 'Forbidden branch.' },
        403
      ),
      {
        action: 'resolve',
        defaultTitle: 'Resolution failed',
        fallbackMessage: 'Unable to resolve.',
      }
    );
    expect(forbiddenBranch.title).toBe('Branch access restricted');

    const runtime404 = formatSyncAdminMutationError(
      new ApiClientError(
        {
          code: 'NOT_FOUND',
          message:
            'Cloud-only endpoints are not available on the BranchLocal runtime.',
        },
        404
      ),
      {
        action: 'discard',
        defaultTitle: 'Discard failed',
        fallbackMessage: 'Unable to discard.',
      }
    );
    expect(runtime404.title).toBe('Central Office required');
    expect(runtime404.message).toContain('Central Office');
  });

  it('maps sync processing statuses to unified semantic badge variants', () => {
    expect(processingStatusVariant('APPLIED')).toBe('success');
    expect(processingStatusVariant('CONFLICT')).toBe('danger');
    expect(processingStatusVariant('FAILED')).toBe('danger');
    expect(processingStatusVariant('PARKED')).toBe('warning');
    expect(processingStatusVariant('DISCARDED')).toBe('neutral');
  });
});

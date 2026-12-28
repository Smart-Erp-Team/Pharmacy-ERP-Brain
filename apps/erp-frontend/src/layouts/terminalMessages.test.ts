import { AxiosError } from 'axios';
import { describe, expect, it } from 'vitest';
import { ApiClientError } from '../lib/api/client';
import { resetFailure, resetSummary } from './terminalMessages';

describe('terminalMessages (CSA-05)', () => {
  it('prioritizes auth_failed and parked_outbox_count even when pending_outbox_count is details[0], without leaking SYNC_OUTBOX or API paths', () => {
    const authBlocked = new ApiClientError(
      {
        code: 'CONFLICT',
        message:
          'Cannot reset local node while 3 pending offline operation(s) remain unsynced. Terminal sync credential expired or was revoked. Re-authorize this terminal via POST /api/v1/local-node/reauthorize before resetting.',
        details: [
          {
            field: 'pending_outbox_count',
            issue: '3 unsynced offline operation(s) remain in SYNC_OUTBOX.',
          },
          {
            field: 'auth_failed',
            issue:
              'Terminal sync credential expired or was revoked. Re-authorize via POST /api/v1/local-node/reauthorize.',
          },
        ],
      },
      409
    );

    const authResult = resetFailure(authBlocked);
    expect(authResult.title).toBe('Re-authorize terminal before resetting');
    expect(authResult.message).not.toContain('POST /api/v1/');
    expect(authResult.message).not.toContain('SYNC_OUTBOX');
    expect(authResult.issue).toBeUndefined();

    const parkedBlocked = new ApiClientError(
      {
        code: 'CONFLICT',
        message:
          'Cannot reset local node while 2 pending offline operation(s) remain unsynced. 2 parked offline operation(s) remain awaiting Cloud admin retry or discard.',
        details: [
          {
            field: 'pending_outbox_count',
            issue: '2 unsynced offline operation(s) remain in SYNC_OUTBOX.',
          },
          {
            field: 'parked_outbox_count',
            issue:
              '2 parked offline operation(s) remain awaiting Cloud admin resolution.',
          },
        ],
      },
      409
    );

    const parkedResult = resetFailure(parkedBlocked);
    expect(parkedResult.title).toBe(
      'Resolve parked updates in Central Office first'
    );
    expect(parkedResult.message).not.toContain('SYNC_OUTBOX');
    expect(parkedResult.issue ?? '').not.toContain('SYNC_OUTBOX');
  });

  it('distinguishes Cloud unreachable, SQL safety guard, 401, Axios timeout, and sanitizes ENROLLED_BRANCH_ID in resetSummary', () => {
    const unreachable = resetFailure(
      new ApiClientError(
        {
          code: 'CONFLICT',
          message:
            'Cannot reset local node while 1 pending offline operation(s) remain unsynced. Cloud ERP could not be reached to drain pending operations.',
          details: [
            {
              field: 'pending_outbox_count',
              issue: '1 unsynced offline operation(s) remain in SYNC_OUTBOX.',
            },
          ],
        },
        409
      )
    );
    expect(unreachable.title).toBe('Central Office could not be reached');
    expect(unreachable.issue).toBeUndefined();

    const sqlGuard = resetFailure(
      new ApiClientError(
        {
          code: 'CONFLICT',
          message: 'Local node purge was blocked by database safety guard.',
          details: [],
        },
        409
      )
    );
    expect(sqlGuard.title).toBe('Reset blocked by safety check');

    const unauth = resetFailure(
      new ApiClientError(
        { code: 'UNAUTHORIZED', message: 'Authentication required.' },
        401
      )
    );
    expect(unauth.title).toBe('Sign-in required');

    const timeout = resetFailure(
      new AxiosError('timeout of 330000ms exceeded', 'ECONNABORTED')
    );
    expect(timeout.message).toMatch(/timed out/i);
    expect(timeout.message).not.toContain('330000ms');

    const summary = resetSummary({
      reset: true,
      local_data_cleared: true,
      synced_operations_count: 1,
      is_enrolled: true,
      message:
        'Local branch data and persisted node state file were cleared; note that ENROLLED_BRANCH_ID is still set via static configuration.',
    });
    expect(summary).not.toContain('ENROLLED_BRANCH_ID');
    expect(summary).toContain('Synced 1 operation(s).');
  });
});

import { AxiosError } from 'axios';
import type { UseFormSetError } from 'react-hook-form';
import { describe, expect, it, vi } from 'vitest';
import { ApiClientError } from '../../../lib/api/client';
import {
  applyActivateLocalNodeServerErrors,
  type ActivateLocalNodeFormValues,
} from './activateLocalNodeSchema';

describe('applyActivateLocalNodeServerErrors (CSA-03)', () => {
  it('distinguishes already-initialized, bootstrap interruption, Cloud unreachable, and non-transient Cloud rejection on 409', () => {
    const setError = vi.fn<UseFormSetError<ActivateLocalNodeFormValues>>();

    const initialized = applyActivateLocalNodeServerErrors(
      new ApiClientError(
        {
          code: 'CONFLICT',
          message:
            'This BranchLocal terminal is already enrolled or initialized with local branch data. Use POST /api/v1/local-node/reauthorize to renew credentials.',
        },
        409
      ),
      setError
    );
    expect(initialized.title).toBe('Terminal already initialized');
    expect(initialized.isRetryable).toBe(false);
    expect(initialized.message).not.toContain('POST /api/v1/');

    const bootstrapFail = applyActivateLocalNodeServerErrors(
      new ApiClientError(
        {
          code: 'CONFLICT',
          message:
            "Cloud ERP server at 'http://localhost:5001' is unreachable or temporarily unavailable during initial branch bootstrap: timeout.",
        },
        409
      ),
      setError
    );
    expect(bootstrapFail.title).toBe(
      'Terminal linked — initial sync interrupted'
    );
    expect(bootstrapFail.isRetryable).toBe(false);

    const unreachable = applyActivateLocalNodeServerErrors(
      new ApiClientError(
        {
          code: 'CONFLICT',
          message:
            "Cloud ERP server at 'http://localhost:5001' is unreachable or temporarily unavailable during branch enrollment: connection refused.",
        },
        409
      ),
      setError
    );
    expect(unreachable.title).toBe('Could not reach Central Office');
    expect(unreachable.isRetryable).toBe(true);

    const cloudRejected = applyActivateLocalNodeServerErrors(
      new ApiClientError(
        {
          code: 'CONFLICT',
          message:
            "Cloud ERP rejected branch enrollment at 'http://localhost:5002' (HTTP 404): Not found.",
        },
        409
      ),
      setError
    );
    expect(cloudRejected.title).toBe('Central Office rejected activation');
    expect(cloudRejected.isRetryable).toBe(false);
  });

  it('distinguishes FORBIDDEN_BRANCH, preserves unmapped 422 details, and formats timeouts cleanly', () => {
    const setError = vi.fn<UseFormSetError<ActivateLocalNodeFormValues>>();

    const forbiddenBranch = applyActivateLocalNodeServerErrors(
      new ApiClientError(
        { code: 'FORBIDDEN_BRANCH', message: 'Not allowed on this branch.' },
        403
      ),
      setError
    );
    expect(forbiddenBranch.title).toBe('Branch access restricted');
    expect(forbiddenBranch.isRetryable).toBe(false);

    const val422 = applyActivateLocalNodeServerErrors(
      new ApiClientError(
        {
          code: 'VALIDATION_ERROR',
          message: 'One or more validation errors occurred.',
          details: [
            { field: '$.token', issue: 'Enrollment token is required.' },
            { field: '', issue: 'Activation payload was rejected.' },
          ],
        },
        422
      ),
      setError
    );
    expect(setError).toHaveBeenCalledWith('token', {
      type: 'server',
      message: 'Enrollment token is required.',
    });
    expect(val422.message).toContain('Activation payload was rejected.');
    expect(val422.isRetryable).toBe(false);

    const timeout = applyActivateLocalNodeServerErrors(
      new AxiosError('timeout of 180000ms exceeded', 'ECONNABORTED'),
      setError
    );
    expect(timeout.isRetryable).toBe(true);
    expect(timeout.message).toMatch(/timed out/i);
    expect(timeout.message).not.toContain('180000ms');
  });
});

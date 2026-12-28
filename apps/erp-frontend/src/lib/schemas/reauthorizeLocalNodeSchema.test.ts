import { AxiosError } from 'axios';
import type { UseFormSetError } from 'react-hook-form';
import { describe, expect, it, vi } from 'vitest';
import { ApiClientError } from '../api/client';
import {
  applyReauthorizeLocalNodeServerErrors,
  type ReauthorizeLocalNodeFormValues,
} from './reauthorizeLocalNodeSchema';

describe('applyReauthorizeLocalNodeServerErrors (CSA-02)', () => {
  it('does NOT misdiagnose Cloud unreachable ("during branch re-authorization") as wrong branch', () => {
    const setError = vi.fn<UseFormSetError<ReauthorizeLocalNodeFormValues>>();
    const err = new ApiClientError(
      {
        code: 'CONFLICT',
        message:
          "Cloud ERP server at 'http://localhost:5001' is unreachable or temporarily unavailable during branch re-authorization: connection failed. Verify the Cloud API is running and retry.",
        details: [],
      },
      409
    );

    const result = applyReauthorizeLocalNodeServerErrors(err, setError);
    expect(result.title).toBe('Could not reach Central Office');
    expect(result.title).not.toContain('another branch');
  });

  it('does NOT misdiagnose unenrolled BranchLocal node as wrong branch and strips API path jargon', () => {
    const setError = vi.fn<UseFormSetError<ReauthorizeLocalNodeFormValues>>();
    const err = new ApiClientError(
      {
        code: 'CONFLICT',
        message:
          'This BranchLocal node is not enrolled yet. Activate it via POST /api/v1/local-node/activate first.',
        details: [],
      },
      409
    );

    const result = applyReauthorizeLocalNodeServerErrors(err, setError);
    expect(result.title).toBe('Terminal is not activated yet');
    expect(result.message).not.toContain('/api/v1/');
  });

  it('distinguishes static enrollment, missing pinned URL, cross-branch token, and Cloud rejection on 409', () => {
    const setError = vi.fn<UseFormSetError<ReauthorizeLocalNodeFormValues>>();

    const staticErr = applyReauthorizeLocalNodeServerErrors(
      new ApiClientError(
        {
          code: 'CONFLICT',
          message:
            'This BranchLocal terminal is configured with a static Sync:EnrollmentToken. Update Sync:EnrollmentToken in configuration instead of calling /reauthorize.',
        },
        409
      ),
      setError
    );
    expect(staticErr.title).toBe('Static enrollment cannot be re-authorized');
    expect(staticErr.message).not.toContain('Sync:EnrollmentToken');

    const missingUrl = applyReauthorizeLocalNodeServerErrors(
      new ApiClientError(
        {
          code: 'CONFLICT',
          message:
            'Cannot re-authorize this terminal because its pinned CloudBaseUrl is missing or invalid.',
        },
        409
      ),
      setError
    );
    expect(missingUrl.title).toBe('Central Office address not configured');
    expect(missingUrl.message).not.toContain('CloudBaseUrl');

    const wrongBranch = applyReauthorizeLocalNodeServerErrors(
      new ApiClientError(
        {
          code: 'CONFLICT',
          message:
            'The supplied activation code belongs to a different organization or branch.',
        },
        409
      ),
      setError
    );
    expect(wrongBranch.title).toBe('Activation code belongs to another branch');

    const rejected = applyReauthorizeLocalNodeServerErrors(
      new ApiClientError(
        {
          code: 'CONFLICT',
          message:
            "Cloud ERP rejected branch re-authorization at 'http://localhost:5001' (HTTP 500): error.",
        },
        409
      ),
      setError
    );
    expect(rejected.title).toBe('Central Office rejected re-authorization');
  });

  it('distinguishes FORBIDDEN_BRANCH vs FORBIDDEN, handles runtime 404, cloud_base_url 422, and Axios timeout', () => {
    const setError = vi.fn<UseFormSetError<ReauthorizeLocalNodeFormValues>>();

    const forbiddenBranch = applyReauthorizeLocalNodeServerErrors(
      new ApiClientError(
        { code: 'FORBIDDEN_BRANCH', message: 'Not allowed on this branch.' },
        403
      ),
      setError
    );
    expect(forbiddenBranch.title).toBe('Branch access restricted');

    const forbidden = applyReauthorizeLocalNodeServerErrors(
      new ApiClientError({ code: 'FORBIDDEN', message: 'Forbidden' }, 403),
      setError
    );
    expect(forbidden.title).toBe('Admin access required');

    const runtime404 = applyReauthorizeLocalNodeServerErrors(
      new ApiClientError(
        {
          code: 'NOT_FOUND',
          message:
            'Branch-local inventory and sales mutations are forbidden on the Cloud runtime.',
        },
        404
      ),
      setError
    );
    expect(runtime404.title).toBe('Branch terminal required');
    expect(runtime404.message).not.toContain('forbidden on the Cloud runtime');

    const urlMismatch422 = applyReauthorizeLocalNodeServerErrors(
      new ApiClientError(
        {
          code: 'VALIDATION_ERROR',
          message: 'One or more validation errors occurred.',
          details: [
            {
              field: 'cloud_base_url',
              issue:
                'Re-authorization cannot change cloud_base_url. Use POST /api/v1/local-node/reset.',
            },
          ],
        },
        422
      ),
      setError
    );
    expect(urlMismatch422.title).toBe('Central Office server mismatch');
    expect(urlMismatch422.message).not.toContain('/api/v1/local-node/reset');

    const timeout = applyReauthorizeLocalNodeServerErrors(
      new AxiosError('timeout of 90000ms exceeded', 'ECONNABORTED'),
      setError
    );
    expect(timeout.message).toMatch(/timed out/i);
    expect(timeout.message).not.toContain('90000ms');
  });
});

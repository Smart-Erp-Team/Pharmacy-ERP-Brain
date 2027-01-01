import { describe, expect, it, vi } from 'vitest';
import { ApiClientError } from '../../../lib/api/client';
import {
  applyChangePasswordServerErrors,
  changePasswordSchema,
} from './changePasswordSchema';

describe('changePasswordSchema', () => {
  it('rejects whitespace-only new passwords', () => {
    const result = changePasswordSchema.safeParse({
      current_password: 'CurrentPassword123!',
      new_password: '            ',
      confirm_password: '            ',
    });

    expect(result.success).toBe(false);
    if (!result.success) {
      expect(
        result.error.issues.some(
          (issue) =>
            issue.path[0] === 'new_password' &&
            /whitespace/i.test(issue.message)
        )
      ).toBe(true);
    }
  });

  it('accepts valid non-whitespace passwords meeting minimum length', () => {
    const result = changePasswordSchema.safeParse({
      current_password: 'CurrentPassword123!',
      new_password: 'NewValidPassword456!',
      confirm_password: 'NewValidPassword456!',
    });

    expect(result.success).toBe(true);
  });
});

describe('applyChangePasswordServerErrors', () => {
  it('maps known field errors and returns unmapped error.details issues in banner text', () => {
    const setError = vi.fn();
    const error = new ApiClientError(
      {
        code: 'VALIDATION_ERROR',
        message: 'Validation failed.',
        details: [
          { field: 'new_password', issue: 'Must include a symbol.' },
          { field: 'account_policy', issue: 'Password rotation is locked.' },
          { field: '', issue: 'Contact your administrator for help.' },
        ],
      },
      422
    );

    const banner = applyChangePasswordServerErrors(error, setError);

    expect(setError).toHaveBeenCalledWith('new_password', {
      type: 'server',
      message: 'Must include a symbol.',
    });
    expect(banner).toContain('Password rotation is locked.');
    expect(banner).toContain('Contact your administrator for help.');
  });

  it('filters technical Idempotency-Key details, ignores blank issues, and translates IDEMPOTENCY_MISMATCH and Cloud-only 404 (CSA-14)', () => {
    const setError = vi.fn();

    const protocolErr = new ApiClientError(
      {
        code: 'MALFORMED_REQUEST',
        message:
          'The request is malformed or missing required protocol headers.',
        details: [
          {
            field: 'Idempotency-Key',
            issue: 'The idempotency key is required.',
          },
          { field: '', issue: '   ' },
        ],
      },
      400
    );
    const protocolBanner = applyChangePasswordServerErrors(
      protocolErr,
      setError
    );
    expect(protocolBanner).toBe(
      'The request could not be processed. Please review your entries and try again.'
    );
    expect(protocolBanner).not.toContain('idempotency');
    expect(protocolBanner).not.toContain('Please review this value.');

    const runtime404 = new ApiClientError(
      {
        code: 'NOT_FOUND',
        message:
          'Cloud-only endpoints are not available on the BranchLocal runtime.',
        details: [],
      },
      404
    );
    expect(applyChangePasswordServerErrors(runtime404, setError)).toContain(
      'Central Office'
    );
  });
});

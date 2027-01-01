import { AxiosError, AxiosHeaders } from 'axios';
import { describe, expect, it } from 'vitest';
import { ApiClientError } from './client';
import {
  errorFeedback,
  formatApiErrorMessage,
  formatApiErrorText,
  formatFriendlyApiErrorMessage,
  formatRuntimeModeMismatchMessage,
  formatShortSupportRef,
  formatTransportErrorMessage,
  getApiErrorTitle,
  getRuntimeModeMismatchKind,
  getServerSupportTraceId,
  isRetryableApiError,
  isServerOrUnexpectedApiError,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
  queryErrorFeedback,
  sanitizeRawUuids,
} from './errorFormatting';

const trace = '00-e60b3f410123456789abcdef01234567-1234567890abcdef-01';
const fallback = 'Could not load the page.';

describe('API error presentation', () => {
  it.each([
    [400, 'MALFORMED_REQUEST'],
    [401, 'UNAUTHORIZED'],
    [403, 'FORBIDDEN'],
    [404, 'NOT_FOUND'],
    [409, 'CONFLICT'],
    [422, 'VALIDATION_ERROR'],
    [429, 'FORBIDDEN'],
  ] satisfies [number, ApiClientError['code']][])(
    'keeps %i feedback readable and the diagnostic intact',
    (status, code) => {
      const error = new ApiClientError(
        { code, message: 'Review the field.', trace_id: trace },
        status
      );
      expect(formatApiErrorMessage(error, fallback)).toBe('Review the field.');
      expect(getServerSupportTraceId(error)).toBeUndefined();
      expect(isServerOrUnexpectedApiError(error)).toBe(false);
      expect(error.trace_id).toBe(trace);
    }
  );

  it.each(['Trace', 'Ref'])(
    'removes a preformatted %s suffix without mutating the response',
    (label) => {
      const message = 'Conflict. (' + label + ': ' + trace + ')';
      const error = new ApiClientError(
        { code: 'CONFLICT', message, trace_id: trace },
        409
      );
      expect(formatApiErrorMessage(error, fallback)).toBe('Conflict.');
      expect(error.message).toBe(message);
      expect(error.trace_id).toBe(trace);
    }
  );

  it.each([500, 503, 599])(
    'keeps %i support data separate from the message',
    (status) => {
      const error = new ApiClientError(
        {
          code: 'INTERNAL_SERVER_ERROR',
          message: 'Temporary outage.',
          trace_id: trace,
        },
        status
      );
      expect(isServerOrUnexpectedApiError(error)).toBe(true);
      expect(
        errorFeedback(error, formatApiErrorMessage(error, fallback))
      ).toEqual({ message: 'Temporary outage.', supportRef: trace });
      expect(formatShortSupportRef(trace)).toBe('e60b3f41');
      expect(formatShortSupportRef('ticket-123')).toBe('ticket-123');
      expect(formatShortSupportRef('12345678901234567890')).toBe(
        '12345678901234567890'
      );
      expect(formatShortSupportRef('123456789012345678901')).toBe('12345678');
    }
  );

  it('does not infer a server error from a missing status, an unexpected code or a non-5xx status', () => {
    for (const error of [
      new ApiClientError({
        code: 'CONFLICT',
        message: 'Conflict',
        trace_id: trace,
      }),
      new ApiClientError(
        { code: 'UNKNOWN_ERROR', message: 'Unexpected', trace_id: trace },
        400
      ),
      new ApiClientError(
        { code: 'INVALID_RESPONSE', message: 'Unexpected', trace_id: trace },
        200
      ),
      new ApiClientError(
        {
          code: 'INTERNAL_SERVER_ERROR',
          message: 'Unexpected',
          trace_id: trace,
        },
        600
      ),
    ]) {
      expect(isServerOrUnexpectedApiError(error)).toBe(true);
      expect(getServerSupportTraceId(error)).toBeUndefined();
    }
    for (const trace_id of [undefined, '', '  ']) {
      expect(
        getServerSupportTraceId(
          new ApiClientError(
            { code: 'INTERNAL_SERVER_ERROR', message: 'Error', trace_id },
            500
          )
        )
      ).toBeUndefined();
    }
  });

  it('uses the caller fallback for unrecognized errors, empty messages and invalid responses', () => {
    for (const error of [
      null,
      new Error('private'),
      new ApiClientError({ code: 'CONFLICT', message: '  ' }, 409),
      new ApiClientError({
        code: 'INVALID_RESPONSE',
        message: 'private',
        trace_id: trace,
      }),
    ]) {
      expect(formatApiErrorMessage(error, fallback)).toBe(fallback);
      expect(getServerSupportTraceId(error)).toBeUndefined();
    }
    expect(errorFeedback(new Error(), null)).toBeNull();
  });
});

it('removes embedded W3C identifiers and repeated diagnostic suffixes without destroying the original', () => {
  const message =
    'Cannot save. ' + trace + ' Please retry. (Trace: abc) (Ref: abc)';
  const error = new ApiClientError(
    { code: 'CONFLICT', message, trace_id: trace },
    409
  );
  expect(formatApiErrorMessage(error, fallback)).toBe(
    'Cannot save. Please retry.'
  );
  expect(error.message).toBe(message);
  expect(error.trace_id).toBe(trace);
});

it('keeps diagnostic-only details visible as actionable feedback without exposing the trace', () => {
  const error = new ApiClientError(
    { code: 'VALIDATION_ERROR', message: trace, trace_id: trace },
    422
  );
  expect(formatApiErrorText('(Ref: ' + trace + ')')).toBe(
    'Please review this value.'
  );
  expect(formatApiErrorMessage(error, fallback)).toBe(fallback);
  expect(error.trace_id).toBe(trace);
});

describe('shared errorFormatting helpers', () => {
  it('classifies retryability accurately across ApiClientError, AxiosError, and unknown errors', () => {
    expect(
      isRetryableApiError(
        new ApiClientError({ code: 'FORBIDDEN', message: 'Denied' }, 403)
      )
    ).toBe(false);
    expect(
      isRetryableApiError(
        new ApiClientError({ code: 'NOT_FOUND', message: 'Missing' }, 404)
      )
    ).toBe(false);
    expect(
      isRetryableApiError(
        new ApiClientError({ code: 'VALIDATION_ERROR', message: 'Bad' }, 422)
      )
    ).toBe(false);
    expect(
      isRetryableApiError(
        new ApiClientError({ code: 'INVALID_RESPONSE', message: 'HTML' }, 200)
      )
    ).toBe(false);
    expect(
      isRetryableApiError(
        new ApiClientError({ code: 'CONFLICT', message: 'Rate limited' }, 429)
      )
    ).toBe(true);
    expect(
      isRetryableApiError(
        new ApiClientError(
          { code: 'INTERNAL_SERVER_ERROR', message: 'Err' },
          500
        )
      )
    ).toBe(true);
    expect(
      isRetryableApiError(new AxiosError('Network Error', 'ERR_NETWORK'))
    ).toBe(true);
    expect(
      isRetryableApiError(
        new AxiosError('Bad request', 'ERR_BAD_REQUEST', undefined, undefined, {
          status: 400,
          statusText: 'Bad Request',
          headers: {},
          config: { headers: new AxiosHeaders() },
          data: {},
        })
      )
    ).toBe(false);
    expect(isRetryableApiError(new Error('unexpected'))).toBe(true);
  });

  it('detects runtime-mode 404 mismatches without matching normal entity 404s', () => {
    const cloudOnly = new ApiClientError(
      {
        code: 'NOT_FOUND',
        message:
          'Cloud-only endpoints are not available on the BranchLocal runtime.',
      },
      404
    );
    const branchLocalOnly = new ApiClientError(
      {
        code: 'NOT_FOUND',
        message:
          'Branch-local inventory and sales mutations are forbidden on the Cloud runtime.',
      },
      404
    );
    const localNodeOnly = new ApiClientError(
      {
        code: 'NOT_FOUND',
        message: 'Local node status is only available on BranchLocal runtimes.',
      },
      404
    );
    const entityNotFound = new ApiClientError(
      {
        code: 'NOT_FOUND',
        message: 'The specified product could not be found.',
      },
      404
    );

    expect(getRuntimeModeMismatchKind(cloudOnly)).toBe('cloud-only');
    expect(formatRuntimeModeMismatchMessage('cloud-only')).toContain(
      'Central Office'
    );
    expect(getRuntimeModeMismatchKind(branchLocalOnly)).toBe(
      'branch-local-only'
    );
    expect(getRuntimeModeMismatchKind(localNodeOnly)).toBe('branch-local-only');
    expect(formatRuntimeModeMismatchMessage('branch-local-only')).toContain(
      'Branch Terminal'
    );
    expect(getRuntimeModeMismatchKind(entityNotFound)).toBeNull();
  });

  it('normalizes wire field paths, identifies technical protocol fields, and strips raw UUIDs', () => {
    expect(normalizeWireFieldPath(' $.address.line1 ')).toBe('address.line1');
    expect(isTechnicalProtocolField('Idempotency-Key')).toBe(true);
    expect(isTechnicalProtocolField('$.idempotency_key')).toBe(true);
    expect(isTechnicalProtocolField('branch_code')).toBe(false);
    expect(
      sanitizeRawUuids(
        "Sync operation '11111111-2222-3333-4444-555555555555' cannot be retried."
      )
    ).toBe('Sync operation cannot be retried.');
    expect(
      sanitizeRawUuids(
        'Insufficient quantity for invoice line 11111111-2222-3333-4444-555555555555.'
      )
    ).toBe('Insufficient quantity for invoice line.');
  });

  it('formats transport and friendly API errors without leaking raw Axios or protocol jargon', () => {
    expect(
      formatTransportErrorMessage(
        new AxiosError('timeout of 15000ms exceeded', 'ECONNABORTED'),
        fallback
      )
    ).toBe('The request timed out. Please try again.');
    expect(
      formatTransportErrorMessage(
        new AxiosError('Network Error', 'ERR_NETWORK'),
        fallback
      )
    ).toBe('Could not reach the server. Check your connection and try again.');

    const idempotencyErr = new ApiClientError(
      {
        code: 'IDEMPOTENCY_MISMATCH',
        message:
          'The operation was previously submitted with a different payload. Idempotency key mismatch.',
      },
      409
    );
    expect(formatFriendlyApiErrorMessage(idempotencyErr, fallback)).toBe(
      'This request conflicted with a previous submission. Review your changes and try again.'
    );

    const malformedErr = new ApiClientError(
      {
        code: 'MALFORMED_REQUEST',
        message:
          'The request is malformed or missing required protocol headers.',
      },
      400
    );
    expect(
      formatFriendlyApiErrorMessage(malformedErr, fallback, [
        'The idempotency key is required.',
      ])
    ).toBe(
      'The request could not be processed. Please review your entries and try again.'
    );
  });

  it('computes titles and queryErrorFeedback cleanly across 403/404/422/5xx', () => {
    const forbiddenBranch = new ApiClientError(
      { code: 'FORBIDDEN_BRANCH', message: 'Not allowed on this branch.' },
      403
    );
    expect(getApiErrorTitle(forbiddenBranch, fallback)).toBe(
      'Branch access restricted'
    );
    expect(
      queryErrorFeedback(forbiddenBranch, {
        fallbackTitle: 'Unable to load',
        fallbackMessage: fallback,
      })
    ).toEqual({
      title: 'Branch access restricted',
      message: 'You do not have access to this branch.',
      supportRef: undefined,
      isRetryable: false,
    });

    const serverErr = new ApiClientError(
      {
        code: 'INTERNAL_SERVER_ERROR',
        message: 'An unexpected error occurred.',
        trace_id: trace,
      },
      500
    );
    expect(
      queryErrorFeedback(serverErr, {
        fallbackTitle: 'Unable to load',
        fallbackMessage: fallback,
      })
    ).toEqual({
      title: 'Unable to load',
      message: 'An unexpected error occurred.',
      supportRef: trace,
      isRetryable: true,
    });

    const validationErr = new ApiClientError(
      {
        code: 'VALIDATION_ERROR',
        message: 'One or more validation errors occurred.',
        details: [
          {
            field: 'Idempotency-Key',
            issue: 'The idempotency key is required.',
          },
          { field: 'page_size', issue: 'PageSize must be between 1 and 200.' },
        ],
      },
      422
    );
    const valFeedback = queryErrorFeedback(validationErr, {
      fallbackTitle: 'Unable to load',
      fallbackMessage: fallback,
    });
    expect(valFeedback.isRetryable).toBe(false);
    expect(valFeedback.message).toContain(
      'PageSize must be between 1 and 200.'
    );
    expect(valFeedback.message).not.toContain('idempotency');
  });
});

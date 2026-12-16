import { describe, expect, it } from 'vitest';
import { ApiClientError } from './client';
import {
  errorFeedback,
  formatApiErrorMessage,
  formatApiErrorText,
  formatShortSupportRef,
  getServerSupportTraceId,
  isServerOrUnexpectedApiError,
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

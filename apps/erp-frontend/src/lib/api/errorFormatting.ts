import { ApiClientError } from './client';

export function isServerOrUnexpectedApiError(error: ApiClientError): boolean {
  return (
    error.status === undefined ||
    error.status >= 500 ||
    error.code === 'INTERNAL_SERVER_ERROR' ||
    error.code === 'INVALID_RESPONSE' ||
    error.code === 'UNKNOWN_ERROR'
  );
}

// Only clean display text. The original message, details and trace stay on the error.
export function formatApiErrorText(
  value: string,
  fallback = 'Please review this value.'
): string {
  return (
    value
      .replace(/\((?:Trace|Ref):\s*[^)]*\)/gi, '')
      .replace(
        /(?:traceparent\s*[:=]\s*)?\b[a-f0-9]{2}-[a-f0-9]{32}-[a-f0-9]{16}-[a-f0-9]{2}\b/gi,
        ''
      )
      .replace(/[ \t]{2,}/g, ' ')
      .trim() || fallback
  );
}

export function formatApiErrorMessage(
  error: unknown,
  fallback: string
): string {
  if (!(error instanceof ApiClientError) || !error.message.trim())
    return fallback;
  if (error.code === 'INVALID_RESPONSE' || error.code === 'UNKNOWN_ERROR')
    return fallback;

  return formatApiErrorText(error.message, fallback);
}

// An unexpected response alone is not evidence of an HTTP server failure.
export function getServerSupportTraceId(error: unknown): string | undefined {
  if (
    !(error instanceof ApiClientError) ||
    !isServerOrUnexpectedApiError(error) ||
    error.status === undefined ||
    !Number.isInteger(error.status) ||
    error.status < 500 ||
    error.status >= 600 ||
    !error.trace_id?.trim()
  )
    return undefined;
  return error.trace_id;
}

export function formatShortSupportRef(traceId: string): string {
  const id = traceId.trim();
  const w3c =
    /^[a-f0-9]{2}-([a-f0-9]{8})[a-f0-9]{24}-[a-f0-9]{16}-[a-f0-9]{2}$/i.exec(
      id
    );
  return w3c?.[1] ?? (id.length <= 20 ? id : id.slice(0, 8));
}

export interface ErrorFeedback {
  message: string;
  supportRef?: string;
}

export function errorFeedback(error: unknown, message: string): ErrorFeedback;
export function errorFeedback(
  error: unknown,
  message: string | null
): ErrorFeedback | null;
export function errorFeedback(
  error: unknown,
  message: string | null
): ErrorFeedback | null {
  return message
    ? { message, supportRef: getServerSupportTraceId(error) }
    : null;
}

/**
 * Formats an API error message and appends any deduplicated unmapped
 * `error.details[].issue` messages so server rejection context is never lost.
 */
export function formatErrorWithUnmappedDetails(
  error: unknown,
  fallback: string,
  unmappedIssues: readonly string[]
): string {
  const baseMessage = formatApiErrorMessage(error, fallback);
  const unique: string[] = [];
  const seen = new Set<string>([baseMessage.toLowerCase()]);

  for (const rawIssue of unmappedIssues) {
    const cleaned = formatApiErrorText(rawIssue, '').trim();
    if (!cleaned) {
      continue;
    }
    const lower = cleaned.toLowerCase();
    if (!seen.has(lower) && !baseMessage.toLowerCase().includes(lower)) {
      seen.add(lower);
      unique.push(cleaned);
    }
  }

  return unique.length > 0 ? `${baseMessage} ${unique.join(' ')}` : baseMessage;
}

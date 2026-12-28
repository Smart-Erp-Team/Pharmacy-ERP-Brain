import axios from 'axios';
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
  title?: string;
  message: string;
  supportRef?: string;
  isRetryable?: boolean;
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

const UUID_PATTERN =
  '[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}';
const PAREN_UUID_REGEX = new RegExp(
  `\\s*\\(\\s*['"]?${UUID_PATTERN}['"]?\\s*\\)`,
  'gi'
);
const QUOTED_OR_BARE_UUID_REGEX = new RegExp(
  `['"]?\\b${UUID_PATTERN}\\b['"]?`,
  'gi'
);

const CLOUD_ONLY_RUNTIME_PATTERN =
  /cloud-only\b|not available (?:on|in) (?:the )?branchlocal|only available (?:on|in) (?:the )?cloud/i;
const BRANCH_LOCAL_ONLY_RUNTIME_PATTERN =
  /forbidden (?:on|in) (?:the )?cloud|only available (?:on|in) (?:the )?branchlocal|must be (?:done|executed) (?:on|in) (?:the )?(?:local branch|branchlocal)|cannot be performed (?:on|in) (?:the )?cloud/i;
const PROTOCOL_OR_CLR_MESSAGE_PATTERN =
  /missing required protocol headers|the json value could not be converted to|malformed json request payload|idempotency[\s_-]?key|idempotency mismatch/i;

const FRIENDLY_IDEMPOTENCY_CONFLICT_MESSAGE =
  'This request conflicted with a previous submission. Review your changes and try again.';
const FRIENDLY_MALFORMED_REQUEST_MESSAGE =
  'The request could not be processed. Please review your entries and try again.';

export function isRetryableApiError(error: unknown): boolean {
  if (error instanceof ApiClientError) {
    if (error.code === 'INVALID_RESPONSE') {
      return false;
    }
    if (error.status === 408 || error.status === 429) {
      return true;
    }
    if (
      error.status !== undefined &&
      error.status >= 400 &&
      error.status < 500
    ) {
      return false;
    }
    return true;
  }

  if (axios.isAxiosError(error)) {
    const status = error.response?.status;
    if (status === 408 || status === 429) {
      return true;
    }
    if (status !== undefined && status >= 400 && status < 500) {
      return false;
    }
    return true;
  }

  return true;
}

export type RuntimeModeMismatchKind = 'cloud-only' | 'branch-local-only';

export function getRuntimeModeMismatchKind(
  error: unknown
): RuntimeModeMismatchKind | null {
  if (
    !(error instanceof ApiClientError) ||
    (error.status !== 404 && error.code !== 'NOT_FOUND')
  ) {
    return null;
  }

  const message = error.message;
  if (CLOUD_ONLY_RUNTIME_PATTERN.test(message)) {
    return 'cloud-only';
  }
  if (BRANCH_LOCAL_ONLY_RUNTIME_PATTERN.test(message)) {
    return 'branch-local-only';
  }
  return null;
}

export function formatRuntimeModeMismatchMessage(
  kind: RuntimeModeMismatchKind
): string {
  return kind === 'cloud-only'
    ? 'This action is only available in Central Office (Cloud). Switch to Central Office and try again.'
    : 'This action is only available on a Branch Terminal (BranchLocal). Switch to your Branch Terminal and try again.';
}

export function normalizeWireFieldPath(field: string): string {
  return field.trim().replace(/^\$\./, '').trim();
}

export function isTechnicalProtocolField(field: string): boolean {
  const normalized = normalizeWireFieldPath(field).toLowerCase();
  return normalized === 'idempotency-key' || normalized === 'idempotency_key';
}

export function sanitizeRawUuids(value: string): string {
  return value
    .replace(PAREN_UUID_REGEX, '')
    .replace(QUOTED_OR_BARE_UUID_REGEX, '')
    .replace(/[ \t]{2,}/g, ' ')
    .replace(/\s+([,.;:!?])/g, '$1')
    .replace(/\(\s+/g, '(')
    .replace(/\s+\)/g, ')')
    .trim();
}

export function formatTransportErrorMessage(
  error: unknown,
  fallback: string,
  timeoutFallback?: string
): string {
  if (error instanceof ApiClientError) {
    return formatApiErrorMessage(error, fallback);
  }
  if (axios.isAxiosError(error)) {
    if (error.code === 'ECONNABORTED') {
      return timeoutFallback ?? 'The request timed out. Please try again.';
    }
    if (!error.response) {
      return 'Could not reach the server. Check your connection and try again.';
    }
    return fallback;
  }
  return fallback;
}

function isProtocolOrClrText(text: string): boolean {
  return PROTOCOL_OR_CLR_MESSAGE_PATTERN.test(text);
}

function appendUniqueDetails(
  baseMessage: string,
  issues: readonly string[]
): string {
  const unique: string[] = [];
  const seen = new Set<string>([baseMessage.toLowerCase()]);

  for (const rawIssue of issues) {
    const cleaned = sanitizeRawUuids(formatApiErrorText(rawIssue, '')).trim();
    if (!cleaned || isProtocolOrClrText(cleaned)) {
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

export function formatFriendlyApiErrorMessage(
  error: unknown,
  fallback: string,
  unmappedIssues?: readonly string[]
): string {
  if (!(error instanceof ApiClientError)) {
    return formatTransportErrorMessage(error, fallback);
  }

  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch) {
    return formatRuntimeModeMismatchMessage(runtimeMismatch);
  }

  if (error.code === 'IDEMPOTENCY_MISMATCH') {
    return FRIENDLY_IDEMPOTENCY_CONFLICT_MESSAGE;
  }

  const sanitizedIssues = (unmappedIssues ?? [])
    .map((issue) => sanitizeRawUuids(formatApiErrorText(issue, '')).trim())
    .filter((issue) => issue.length > 0 && !isProtocolOrClrText(issue));

  if (
    error.code === 'MALFORMED_REQUEST' ||
    error.status === 400 ||
    isProtocolOrClrText(error.message)
  ) {
    return appendUniqueDetails(
      FRIENDLY_MALFORMED_REQUEST_MESSAGE,
      sanitizedIssues
    );
  }

  const rawBase = formatApiErrorMessage(error, fallback);
  const cleanedBase = sanitizeRawUuids(rawBase) || fallback;
  return appendUniqueDetails(cleanedBase, sanitizedIssues);
}

export function getApiErrorTitle(
  error: unknown,
  defaultTitle: string,
  options?: { notFoundTitle?: string }
): string {
  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch === 'cloud-only') {
    return 'Central Office required';
  }
  if (runtimeMismatch === 'branch-local-only') {
    return 'Branch terminal required';
  }

  if (error instanceof ApiClientError) {
    if (error.code === 'FORBIDDEN_BRANCH') {
      return 'Branch access restricted';
    }
    if (error.code === 'FORBIDDEN' || error.status === 403) {
      return 'Access denied';
    }
    if (error.code === 'NOT_FOUND' || error.status === 404) {
      return options?.notFoundTitle ?? 'Not found';
    }
    if (error.code === 'IDEMPOTENCY_MISMATCH') {
      return 'Conflicting submission';
    }
  }

  return defaultTitle;
}

export interface QueryErrorFeedbackOptions {
  fallbackTitle: string;
  fallbackMessage: string;
  notFoundTitle?: string;
  notFoundMessage?: string;
  forbiddenTitle?: string;
  forbiddenMessage?: string;
  forbiddenBranchTitle?: string;
  forbiddenBranchMessage?: string;
}

export function queryErrorFeedback(
  error: unknown,
  options: QueryErrorFeedbackOptions
): ErrorFeedback & { title: string; isRetryable: boolean } {
  const isRetryable = isRetryableApiError(error);
  const supportRef = getServerSupportTraceId(error);

  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch) {
    return {
      title:
        runtimeMismatch === 'cloud-only'
          ? 'Central Office required'
          : 'Branch terminal required',
      message: formatRuntimeModeMismatchMessage(runtimeMismatch),
      supportRef,
      isRetryable,
    };
  }

  if (error instanceof ApiClientError) {
    if (error.code === 'FORBIDDEN_BRANCH') {
      return {
        title: options.forbiddenBranchTitle ?? 'Branch access restricted',
        message:
          options.forbiddenBranchMessage ??
          'You do not have access to this branch.',
        supportRef,
        isRetryable,
      };
    }

    if (error.code === 'FORBIDDEN' || error.status === 403) {
      return {
        title: options.forbiddenTitle ?? 'Access denied',
        message:
          options.forbiddenMessage ??
          formatFriendlyApiErrorMessage(
            error,
            'You do not have permission to view this information.'
          ),
        supportRef,
        isRetryable,
      };
    }

    if (error.code === 'NOT_FOUND' || error.status === 404) {
      return {
        title: options.notFoundTitle ?? 'Not found',
        message:
          options.notFoundMessage ??
          formatFriendlyApiErrorMessage(
            error,
            'The requested record could not be found.'
          ),
        supportRef,
        isRetryable,
      };
    }

    if (error.code === 'VALIDATION_ERROR' || error.status === 422) {
      const nonProtocolIssues = error.details
        .filter((detail) => !isTechnicalProtocolField(detail.field))
        .map((detail) => detail.issue);
      return {
        title: options.fallbackTitle,
        message: formatFriendlyApiErrorMessage(
          error,
          options.fallbackMessage,
          nonProtocolIssues
        ),
        supportRef,
        isRetryable,
      };
    }

    return {
      title: options.fallbackTitle,
      message: formatFriendlyApiErrorMessage(error, options.fallbackMessage),
      supportRef,
      isRetryable,
    };
  }

  return {
    title: options.fallbackTitle,
    message: formatTransportErrorMessage(error, options.fallbackMessage),
    supportRef,
    isRetryable,
  };
}

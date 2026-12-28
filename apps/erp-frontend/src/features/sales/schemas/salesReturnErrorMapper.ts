import axios from 'axios';
import {
  type ErrorFeedback,
  formatApiErrorText,
  formatFriendlyApiErrorMessage,
  formatRuntimeModeMismatchMessage,
  formatTransportErrorMessage,
  getApiErrorTitle,
  getRuntimeModeMismatchKind,
  getServerSupportTraceId,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
  queryErrorFeedback,
  sanitizeRawUuids,
} from '../../../lib/api/errorFormatting';
import type { Path, UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import { SalesReturnAttemptConflictError } from '../hooks/useSalesReturns';
import type { SalesReturnFormValues } from './salesReturnSchema';

const LINE_FIELD_PATTERN = /^lines(?:\[(\d+)\]|\.(\d+))\.([a-z_]+)$/;
const INVOICE_LINE_UUID_PHRASE_PATTERN =
  /\bfor\s+invoice\s+line\s+[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b/gi;
const INVOICE_LINE_SUBJECT_UUID_PATTERN =
  /\binvoice\s+line\s+[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b/gi;
const TO_INVOICE_UUID_PHRASE_PATTERN =
  /\bto\s+invoice\s+[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b/gi;

export function sanitizeSalesReturnIssue(rawIssue: string): string {
  const cleaned = formatApiErrorText(rawIssue, '');
  if (!cleaned) {
    return '';
  }
  const withoutPhrases = cleaned
    .replace(INVOICE_LINE_UUID_PHRASE_PATTERN, 'for this invoice line')
    .replace(INVOICE_LINE_SUBJECT_UUID_PATTERN, 'This invoice line')
    .replace(TO_INVOICE_UUID_PHRASE_PATTERN, 'to the selected invoice');
  return sanitizeRawUuids(withoutPhrases);
}

export function collectSelectedLineIndices(
  lines: readonly { selected: boolean }[]
): number[] {
  return lines.flatMap((line, index) => (line.selected ? [index] : []));
}

export interface SalesReturnErrorMappingContext {
  selectedLineIndices?: readonly number[];
  reasonChoice?: string;
  bannerOnly?: boolean;
}

export function mapSalesReturnErrorField(
  field: string,
  context: SalesReturnErrorMappingContext = {}
): Path<SalesReturnFormValues> | null {
  const normalized = normalizeWireFieldPath(field);
  switch (normalized) {
    case 'reason_code':
      return context.reasonChoice?.trim() === 'OTHER'
        ? 'custom_reason'
        : 'reason_code';
    case 'approved_by_employee_id':
    case 'issue_cash_refund':
    case 'lines':
      return normalized;
    default: {
      const match = LINE_FIELD_PATTERN.exec(normalized);
      if (!match) {
        return null;
      }

      const rawIndex = match[1] ?? match[2] ?? '';
      const subField = match[3] ?? '';
      const submittedIndex = Number.parseInt(rawIndex, 10);
      if (!Number.isInteger(submittedIndex) || submittedIndex < 0) {
        return null;
      }

      const formIndex = context.selectedLineIndices
        ? context.selectedLineIndices[submittedIndex]
        : submittedIndex;
      if (
        formIndex === undefined ||
        !Number.isInteger(formIndex) ||
        formIndex < 0
      ) {
        return null;
      }

      switch (subField) {
        case 'invoice_line_id':
          return `lines.${formIndex}.invoice_line_id`;
        case 'entered_uom_id':
          return `lines.${formIndex}.entered_uom_id`;
        case 'entered_qty':
        case 'quantity_base':
        case 'quantity':
          return `lines.${formIndex}.entered_qty`;
        case 'disposition':
          return `lines.${formIndex}.disposition`;
        default:
          return null;
      }
    }
  }
}

function requiresTopLevelBanner(error: ApiClientError): boolean {
  return (
    error.status === 400 ||
    error.status === 403 ||
    error.status === 404 ||
    error.status === 409 ||
    (error.status !== undefined && error.status >= 500) ||
    error.code === 'MALFORMED_REQUEST' ||
    error.code === 'FORBIDDEN' ||
    error.code === 'FORBIDDEN_BRANCH' ||
    error.code === 'NOT_FOUND' ||
    error.code === 'CONFLICT' ||
    error.code === 'INVALID_STATE_TRANSITION' ||
    error.code === 'IDEMPOTENCY_MISMATCH' ||
    error.code === 'EXPIRY_POLICY_VIOLATION' ||
    error.code === 'INTERNAL_SERVER_ERROR'
  );
}

export function getSalesReturnFormErrorTitle(
  error: unknown,
  defaultTitle = 'Could not post sales return'
): string {
  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch === 'branch-local-only') {
    return 'Branch terminal required';
  }
  if (runtimeMismatch === 'cloud-only') {
    return 'Central Office required';
  }

  if (error instanceof SalesReturnAttemptConflictError) {
    return 'Pending return conflict';
  }

  if (error instanceof ApiClientError) {
    if (error.code === 'EXPIRY_POLICY_VIOLATION') {
      return 'Batch cannot be restocked';
    }
    if (error.code === 'INVALID_STATE_TRANSITION') {
      return 'Invoice cannot be returned';
    }
    if (error.code === 'CONFLICT') {
      return 'Branch configuration conflict';
    }
    return getApiErrorTitle(error, defaultTitle, {
      notFoundTitle: 'Invoice not found',
    });
  }

  return defaultTitle;
}

/**
 * Maps backend `422` / `409` / `403` `error.details[]` entries directly onto
 * React Hook Form fields via `setError` (remapping filtered submitted line
 * indices and active reason fields), and returns a top-level alert message
 * for non-field errors (14-day window, branch access, conflicts, etc.).
 */
export function applySalesReturnFormApiError(
  error: unknown,
  setError: UseFormSetError<SalesReturnFormValues>,
  context: SalesReturnErrorMappingContext = {}
): string | null {
  if (error instanceof SalesReturnAttemptConflictError) {
    return error.message;
  }

  if (!(error instanceof ApiClientError)) {
    const fallback =
      'Unable to submit sales return. Check your connection and retry. Your request is protected against duplicate submission.';
    if (axios.isAxiosError(error)) {
      return formatTransportErrorMessage(error, fallback);
    }
    return fallback;
  }

  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch) {
    return formatRuntimeModeMismatchMessage(runtimeMismatch);
  }

  let mappedFieldError = false;
  const unmappedIssues: string[] = [];

  for (const detail of error.details) {
    const issue = sanitizeSalesReturnIssue(detail.issue);
    const trimmedField = normalizeWireFieldPath(detail.field ?? '');
    if (!trimmedField) {
      if (issue) {
        unmappedIssues.push(issue);
      }
      continue;
    }

    if (isTechnicalProtocolField(trimmedField)) {
      continue;
    }

    if (context.bannerOnly) {
      if (issue) {
        unmappedIssues.push(issue);
      }
      continue;
    }

    const targetPath = mapSalesReturnErrorField(trimmedField, context);
    if (targetPath) {
      const displayIssue =
        error.code === 'EXPIRY_POLICY_VIOLATION' &&
        targetPath.endsWith('.disposition')
          ? `Batch is expired/recalled — choose Quarantine or Scrap. ${issue}`.trim()
          : issue || 'Please review this value.';
      setError(targetPath, { type: 'server', message: displayIssue });
      mappedFieldError = true;
    } else if (issue) {
      unmappedIssues.push(issue);
    }
  }

  if (
    context.bannerOnly ||
    !mappedFieldError ||
    unmappedIssues.length > 0 ||
    requiresTopLevelBanner(error)
  ) {
    return formatFriendlyApiErrorMessage(
      error,
      'The request failed. Please try again.',
      unmappedIssues
    );
  }

  return null;
}

export function mapSalesReturnFormApiError(
  error: unknown,
  setError: UseFormSetError<SalesReturnFormValues>,
  context: SalesReturnErrorMappingContext = {}
): ErrorFeedback | null {
  const message = applySalesReturnFormApiError(error, setError, context);
  if (!message) {
    return null;
  }
  return {
    title: getSalesReturnFormErrorTitle(error),
    message,
    supportRef: getServerSupportTraceId(error),
  };
}

export interface SalesReturnQueryErrorOptions {
  fallbackTitle: string;
  fallbackMessage: string;
  resourceLabel?: string;
  notFoundTitle?: string;
  notFoundMessage?: string;
}

export function describeSalesReturnQueryError(
  error: unknown,
  options: SalesReturnQueryErrorOptions
): ErrorFeedback & { title: string; isRetryable: boolean } {
  const resource = options.resourceLabel ?? 'sales return records';
  return queryErrorFeedback(error, {
    fallbackTitle: options.fallbackTitle,
    fallbackMessage: options.fallbackMessage,
    notFoundTitle: options.notFoundTitle ?? 'Record not found',
    notFoundMessage: options.notFoundMessage,
    forbiddenBranchTitle: 'Branch access restricted',
    forbiddenBranchMessage: `You are not authorized to access this branch's ${resource}.`,
  });
}

export function formatSalesReturnQueryError(
  error: unknown,
  fallbackMessage: string
): string {
  if (error instanceof ApiClientError) {
    const details =
      error.code === 'VALIDATION_ERROR' || error.status === 422
        ? error.details
            .filter((detail) => !isTechnicalProtocolField(detail.field))
            .map((detail) => sanitizeSalesReturnIssue(detail.issue))
            .filter(Boolean)
        : undefined;
    const message = formatFriendlyApiErrorMessage(
      error,
      fallbackMessage,
      details
    );
    if (error.code === 'FORBIDDEN_BRANCH') {
      if (message.toLowerCase().includes('not authorized to access')) {
        return message;
      }
      return `You are not authorized to access this branch's sales return records. ${message}`;
    }
    if (error.status === 404 || error.code === 'NOT_FOUND') {
      if (getRuntimeModeMismatchKind(error)) {
        return message;
      }
      if (message.toLowerCase().startsWith('record not found')) {
        return message;
      }
      return `Record not found. ${message}`;
    }
    return message;
  }

  return formatTransportErrorMessage(error, fallbackMessage);
}

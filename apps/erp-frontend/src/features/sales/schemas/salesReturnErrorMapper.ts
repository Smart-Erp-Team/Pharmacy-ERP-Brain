import type { Path, UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import type { SalesReturnFormValues } from './salesReturnSchema';

const LINE_FIELD_PATTERN = /^lines(?:\[(\d+)\]|\.(\d+))\.([a-z_]+)$/;

export function mapSalesReturnErrorField(
  field: string
): Path<SalesReturnFormValues> | null {
  switch (field) {
    case 'reason_code':
    case 'approved_by_employee_id':
    case 'issue_cash_refund':
    case 'lines':
      return field;
    default: {
      const match = LINE_FIELD_PATTERN.exec(field);
      if (!match) {
        return null;
      }

      const rawIndex = match[1] ?? match[2] ?? '';
      const subField = match[3] ?? '';
      const index = Number.parseInt(rawIndex, 10);
      if (!Number.isInteger(index) || index < 0) {
        return null;
      }

      switch (subField) {
        case 'invoice_line_id':
          return `lines.${index}.invoice_line_id`;
        case 'quantity_base':
        case 'quantity':
          return `lines.${index}.quantity_base`;
        case 'disposition':
          return `lines.${index}.disposition`;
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
    error.code === 'INTERNAL_SERVER_ERROR'
  );
}

function formatBannerWithIssues(
  error: ApiClientError,
  unmappedIssues: readonly string[]
): string {
  const traceSuffix = error.trace_id ? ` (Trace: ${error.trace_id})` : '';
  if (unmappedIssues.length > 0) {
    const joined = unmappedIssues.join(' ');
    if (error.message && !joined.includes(error.message)) {
      return `${error.message} ${joined}${traceSuffix}`;
    }
    return `${joined}${traceSuffix}`;
  }
  return `${error.message}${traceSuffix}`;
}

/**
 * Maps backend `422` / `409` / `403` `error.details[]` entries directly onto
 * React Hook Form fields via `setError`, and returns a top-level alert message
 * for non-field errors (such as 14-day return window violations, branch access
 * denials, conflicts, idempotency mismatches, or transient failures).
 */
export function applySalesReturnFormApiError(
  error: unknown,
  setError: UseFormSetError<SalesReturnFormValues>
): string | null {
  if (!(error instanceof ApiClientError)) {
    return 'Unable to submit sales return. Check your connection and retry — your idempotency key is preserved to prevent duplicate refunds.';
  }

  let mappedFieldError = false;
  const unmappedIssues: string[] = [];

  for (const detail of error.details) {
    const trimmedField = detail.field?.trim() ?? '';
    if (!trimmedField) {
      if (detail.issue.trim()) {
        unmappedIssues.push(detail.issue.trim());
      }
      continue;
    }

    const targetPath = mapSalesReturnErrorField(trimmedField);
    if (targetPath) {
      setError(targetPath, { type: 'server', message: detail.issue });
      mappedFieldError = true;
    } else if (detail.issue.trim()) {
      unmappedIssues.push(detail.issue.trim());
    }
  }

  if (
    !mappedFieldError ||
    unmappedIssues.length > 0 ||
    requiresTopLevelBanner(error)
  ) {
    return formatBannerWithIssues(error, unmappedIssues);
  }

  return null;
}

export function formatSalesReturnQueryError(
  error: unknown,
  fallbackMessage: string
): string {
  if (error instanceof ApiClientError) {
    const traceSuffix = error.trace_id ? ` (Trace: ${error.trace_id})` : '';
    if (error.code === 'FORBIDDEN_BRANCH') {
      return `You are not authorized to access this branch's sales return records. ${error.message}${traceSuffix}`;
    }
    if (error.status === 404 || error.code === 'NOT_FOUND') {
      return `Record not found. ${error.message}${traceSuffix}`;
    }
    return `${error.message}${traceSuffix}`;
  }

  return fallbackMessage;
}

import type { Path, UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import type { SalesReturnFormValues } from './salesReturnSchema';

const LINE_FIELD_PATTERN = /^lines(?:\[(\d+)\]|\.(\d+))\.([a-z_]+)$/;

export function collectSelectedLineIndices(
  lines: readonly { selected: boolean }[]
): number[] {
  return lines.flatMap((line, index) => (line.selected ? [index] : []));
}

export interface SalesReturnErrorMappingContext {
  selectedLineIndices?: readonly number[];
  reasonChoice?: string;
}

export function mapSalesReturnErrorField(
  field: string,
  context: SalesReturnErrorMappingContext = {}
): Path<SalesReturnFormValues> | null {
  switch (field) {
    case 'reason_code':
      return context.reasonChoice?.trim() === 'OTHER'
        ? 'custom_reason'
        : 'reason_code';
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
 * React Hook Form fields via `setError` (remapping filtered submitted line
 * indices and active reason fields), and returns a top-level alert message
 * for non-field errors (14-day window, branch access, conflicts, etc.).
 */
export function applySalesReturnFormApiError(
  error: unknown,
  setError: UseFormSetError<SalesReturnFormValues>,
  context: SalesReturnErrorMappingContext = {}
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

    const targetPath = mapSalesReturnErrorField(trimmedField, context);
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

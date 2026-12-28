import {
  type ErrorFeedback,
  formatApiErrorText,
  formatFriendlyApiErrorMessage,
  formatRuntimeModeMismatchMessage,
  formatTransportErrorMessage,
  getApiErrorTitle,
  getRuntimeModeMismatchKind,
  getServerSupportTraceId,
  isRetryableApiError,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
  sanitizeRawUuids,
} from '../../../lib/api/errorFormatting';
import type { FieldValues, Path, UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import type {
  CancelSalesOrderFormValues,
  SalesOrderLinesFormValues,
} from './salesOrderSchema';

const LINE_FIELD_PATTERN = /^lines(?:\[(\d+)\]|\.(\d+))\.([a-z_]+)$/;

function mapSalesOrderLinesField(
  field: string
): Path<SalesOrderLinesFormValues> | null {
  const normalized = normalizeWireFieldPath(field);
  if (normalized === 'lines') {
    return 'lines';
  }

  const match = LINE_FIELD_PATTERN.exec(normalized);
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
    case 'product_id':
      return `lines.${index}.product_id`;
    case 'product_uom_id':
      return `lines.${index}.product_uom_id`;
    case 'entered_qty':
    case 'quantity':
      return `lines.${index}.entered_qty`;
    default:
      return null;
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
    error.code === 'INVALID_STATE_TRANSITION' ||
    error.code === 'IDEMPOTENCY_MISMATCH' ||
    error.code === 'OUT_OF_STOCK' ||
    error.code === 'CONFLICT' ||
    error.code === 'INTERNAL_SERVER_ERROR'
  );
}

function applyMappedApiError<TFieldValues extends FieldValues>(
  error: unknown,
  fallbackMessage: string,
  setError: UseFormSetError<TFieldValues>,
  mapField: (field: string) => Path<TFieldValues> | null
): string | null {
  if (!(error instanceof ApiClientError)) {
    return formatTransportErrorMessage(error, fallbackMessage);
  }

  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch) {
    return formatRuntimeModeMismatchMessage(runtimeMismatch);
  }

  let mappedFieldError = false;
  const unmappedIssues: string[] = [];

  for (const detail of error.details) {
    const normalizedField = normalizeWireFieldPath(detail.field);
    if (!normalizedField) {
      unmappedIssues.push(detail.issue);
      continue;
    }

    if (isTechnicalProtocolField(normalizedField)) {
      continue;
    }

    const targetPath = mapField(normalizedField);
    if (targetPath) {
      setError(targetPath, {
        type: 'server',
        message:
          sanitizeRawUuids(formatApiErrorText(detail.issue)) ||
          'Please review this value.',
      });
      mappedFieldError = true;
    } else {
      unmappedIssues.push(detail.issue);
    }
  }

  if (
    !mappedFieldError ||
    unmappedIssues.length > 0 ||
    requiresTopLevelBanner(error)
  ) {
    return formatFriendlyApiErrorMessage(
      error,
      fallbackMessage,
      unmappedIssues
    );
  }

  return null;
}

export function applySalesOrderLinesApiError(
  error: unknown,
  setError: UseFormSetError<SalesOrderLinesFormValues>,
  fallbackMessage = 'Unable to save sales order lines. Please try again.'
): string | null {
  return applyMappedApiError(
    error,
    fallbackMessage,
    setError,
    mapSalesOrderLinesField
  );
}

export function applyCancelOrderApiError(
  error: unknown,
  setError: UseFormSetError<CancelSalesOrderFormValues>,
  custom: boolean
): string | null {
  const isReason = (field?: string | null) =>
    normalizeWireFieldPath(field ?? '') === 'reason';
  if (
    !custom &&
    error instanceof ApiClientError &&
    error.status === 422 &&
    error.details.length === 1
  ) {
    const issue = error.details[0];
    if (issue && isReason(issue.field) && issue.issue.trim()) {
      return formatApiErrorText(issue.issue);
    }
  }
  return applyMappedApiError(
    error,
    'Unable to cancel this draft order. Please try again.',
    setError,
    (field) => (custom && isReason(field) ? 'custom_reason' : null)
  );
}

export function formatSalesOrderMutationErrorFeedback(
  error: unknown,
  message: string | null,
  fallbackTitle: string
): ErrorFeedback | null {
  if (!message) {
    return null;
  }
  const title =
    error instanceof ApiClientError && error.code === 'INVALID_STATE_TRANSITION'
      ? 'Order state changed'
      : getApiErrorTitle(error, fallbackTitle);
  return {
    title,
    message,
    supportRef: getServerSupportTraceId(error),
  };
}

export interface SalesOrderErrorPresentation {
  readonly supportRef?: string;
  readonly title: string;
  readonly message: string;
  readonly retryable: boolean;
}

export function formatSalesOrderQueryError(
  error: unknown,
  fallbackTitle = 'Unable to load sales order'
): SalesOrderErrorPresentation {
  if (!(error instanceof ApiClientError)) {
    return {
      title: fallbackTitle,
      message: formatTransportErrorMessage(
        error,
        'An unexpected error occurred. Please retry.'
      ),
      retryable: isRetryableApiError(error),
    };
  }

  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch) {
    return {
      title:
        runtimeMismatch === 'cloud-only'
          ? 'Central Office required'
          : 'Branch terminal required',
      message: formatRuntimeModeMismatchMessage(runtimeMismatch),
      retryable: false,
    };
  }

  const nonProtocolIssues = error.details
    .filter((detail) => !isTechnicalProtocolField(detail.field))
    .map((detail) => detail.issue);

  const banner = formatFriendlyApiErrorMessage(
    error,
    'The request failed. Please try again.',
    error.code === 'VALIDATION_ERROR' || error.status === 422
      ? nonProtocolIssues
      : undefined
  );

  if (error.code === 'FORBIDDEN_BRANCH') {
    return {
      title: 'Branch access restricted',
      message: banner,
      retryable: false,
    };
  }

  if (error.code === 'FORBIDDEN' || error.status === 403) {
    return {
      title: 'Access denied',
      message: banner,
      retryable: false,
    };
  }

  if (error.code === 'NOT_FOUND' || error.status === 404) {
    return {
      title: 'Sales order not found',
      message: banner,
      retryable: false,
    };
  }

  if (error.code === 'MALFORMED_REQUEST' || error.status === 400) {
    return {
      title: 'Invalid request',
      message: banner,
      retryable: false,
    };
  }

  if (error.code === 'INVALID_STATE_TRANSITION') {
    return {
      title: 'Order state changed',
      message: banner,
      retryable: true,
    };
  }

  if (error.code === 'IDEMPOTENCY_MISMATCH') {
    return {
      title: 'Conflicting submission',
      message: banner,
      retryable: false,
    };
  }

  if (error.status === 409) {
    return {
      title: 'Order conflict',
      message: banner,
      retryable: false,
    };
  }

  if (error.code === 'VALIDATION_ERROR' || error.status === 422) {
    return {
      title: 'Invalid request parameters',
      message: banner,
      retryable: false,
    };
  }

  return {
    title: fallbackTitle,
    supportRef: getServerSupportTraceId(error),
    message: banner,
    retryable: isRetryableApiError(error),
  };
}

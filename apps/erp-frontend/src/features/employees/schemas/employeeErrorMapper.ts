import {
  formatApiErrorText,
  formatFriendlyApiErrorMessage,
  getApiErrorTitle,
  getRuntimeModeMismatchKind,
  getServerSupportTraceId,
  isRetryableApiError,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import type { UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import type { EmployeeFormValues } from './employeeSchema';

const EMPLOYEE_FORM_FIELDS = new Set<string>([
  'branch_id',
  'employee_no',
  'full_name',
  'job_title',
  'email',
  'phone',
  'hired_on',
  'is_active',
  'address.line1',
  'address.line2',
  'address.city',
  'address.region',
  'address.postal_code',
  'address.country_code',
]);

type EmployeeFieldPath =
  | 'branch_id'
  | 'employee_no'
  | 'full_name'
  | 'job_title'
  | 'email'
  | 'phone'
  | 'hired_on'
  | 'is_active'
  | 'address.line1'
  | 'address.line2'
  | 'address.city'
  | 'address.region'
  | 'address.postal_code'
  | 'address.country_code';

export interface ApplyEmployeeFormApiErrorOptions {
  readonly isEdit?: boolean;
  readonly isDeactivating?: boolean;
}

export interface EmployeeActionErrorOptions {
  readonly isDeactivating?: boolean;
  readonly defaultTitle?: string;
}

const DUPLICATE_EMPLOYEE_NO_PATTERN =
  /employee.*number|employee_no|already exists in this branch/i;

function isEmployeeFieldPath(
  field: string | undefined
): field is EmployeeFieldPath {
  return typeof field === 'string' && EMPLOYEE_FORM_FIELDS.has(field);
}

function resolveEmployeeFieldPath(
  field: string | undefined,
  isEdit: boolean
): EmployeeFieldPath | null {
  if (typeof field !== 'string') {
    return null;
  }
  const normalized = normalizeWireFieldPath(field);
  if (normalized === 'address') {
    return 'address.line1';
  }
  if (!isEdit && normalized === 'is_active') {
    return null;
  }
  return isEmployeeFieldPath(normalized) ? normalized : null;
}

function isDuplicateEmployeeNoConflict(error: ApiClientError): boolean {
  return (
    error.code === 'CONFLICT' &&
    DUPLICATE_EMPLOYEE_NO_PATTERN.test(error.message)
  );
}

function formatEmployeeDomainErrorMessage(
  error: ApiClientError,
  fallback: string,
  unmappedIssues: readonly string[],
  options: { isEdit?: boolean; isDeactivating?: boolean }
): string {
  if (getRuntimeModeMismatchKind(error)) {
    return formatFriendlyApiErrorMessage(error, fallback);
  }

  if (error.code === 'FORBIDDEN_BRANCH') {
    return 'You do not have access to this branch.';
  }

  if (error.code === 'FORBIDDEN' || error.status === 403) {
    if (options.isDeactivating) {
      return 'You do not have permission to deactivate this employee. Employees linked to organization-wide Admin accounts cannot be deactivated.';
    }
    return formatFriendlyApiErrorMessage(
      error,
      'You do not have permission to perform this action.',
      unmappedIssues
    );
  }

  if (error.code === 'NOT_FOUND' || error.status === 404) {
    return options.isEdit
      ? 'This employee or the selected home branch could not be found or is inactive.'
      : 'The selected home branch could not be found or is inactive.';
  }

  return formatFriendlyApiErrorMessage(error, fallback, unmappedIssues);
}

export function applyEmployeeFormApiError(
  error: unknown,
  setError: UseFormSetError<EmployeeFormValues>,
  options: ApplyEmployeeFormApiErrorOptions = {}
): string | null {
  if (!(error instanceof ApiClientError)) {
    return formatFriendlyApiErrorMessage(
      error,
      'Unable to save employee. Please try again.'
    );
  }

  const isEdit = options.isEdit ?? true;
  let mappedFieldError = false;
  const unmappedIssues: string[] = [];
  for (const detail of error.details) {
    if (isTechnicalProtocolField(detail.field)) {
      continue;
    }
    const fieldPath = resolveEmployeeFieldPath(detail.field, isEdit);
    if (fieldPath) {
      setError(fieldPath, {
        type: 'server',
        message: formatApiErrorText(detail.issue),
      });
      mappedFieldError = true;
    } else if (detail.issue.trim()) {
      unmappedIssues.push(detail.issue);
    }
  }

  if (error.details.length === 0 && isDuplicateEmployeeNoConflict(error)) {
    if (isEdit) {
      setError('branch_id', {
        type: 'server',
        message:
          'An employee with this number already exists in the selected branch.',
      });
    } else {
      setError('employee_no', {
        type: 'server',
        message: 'An employee with this number already exists in this branch.',
      });
    }
    mappedFieldError = true;
  }

  const isConflict =
    error.code === 'CONFLICT' ||
    error.code === 'IDEMPOTENCY_MISMATCH' ||
    error.code === 'INVALID_STATE_TRANSITION' ||
    error.status === 409;
  const isMalformed =
    error.code === 'MALFORMED_REQUEST' || error.status === 400;
  const isValidation =
    error.code === 'VALIDATION_ERROR' || error.status === 422;

  if (isValidation && mappedFieldError && unmappedIssues.length === 0) {
    return null;
  }

  if (
    !mappedFieldError ||
    unmappedIssues.length > 0 ||
    isConflict ||
    isMalformed ||
    !isValidation
  ) {
    return formatEmployeeDomainErrorMessage(
      error,
      'The request failed. Please try again.',
      unmappedIssues,
      options
    );
  }

  return null;
}

export function buildEmployeeFormErrorFeedback(
  error: unknown,
  setError: UseFormSetError<EmployeeFormValues>,
  options: ApplyEmployeeFormApiErrorOptions & {
    readonly defaultTitle?: string;
  } = {}
): ErrorFeedback | null {
  const message = applyEmployeeFormApiError(error, setError, options);
  if (!message) {
    return null;
  }
  const fallbackTitle = options.isDeactivating
    ? 'Could not deactivate employee'
    : (options.defaultTitle ?? 'Could not save employee');
  return {
    title: getApiErrorTitle(error, fallbackTitle, {
      notFoundTitle: options.isEdit ? 'Employee not found' : 'Branch not found',
    }),
    message,
    supportRef: getServerSupportTraceId(error),
    isRetryable: isRetryableApiError(error),
  };
}

export function formatEmployeeActionError(
  error: unknown,
  fallback: string,
  options: EmployeeActionErrorOptions = {}
): ErrorFeedback {
  const defaultTitle =
    options.defaultTitle ??
    (options.isDeactivating
      ? 'Could not deactivate employee'
      : 'Could not update employee');

  if (!(error instanceof ApiClientError)) {
    return {
      title: defaultTitle,
      message: formatFriendlyApiErrorMessage(error, fallback),
      supportRef: getServerSupportTraceId(error),
      isRetryable: isRetryableApiError(error),
    };
  }

  const nonProtocolIssues = error.details
    .filter((detail) => !isTechnicalProtocolField(detail.field))
    .map((detail) => detail.issue);

  return {
    title: getApiErrorTitle(error, defaultTitle, {
      notFoundTitle: 'Employee not found',
    }),
    message: formatEmployeeDomainErrorMessage(
      error,
      fallback,
      nonProtocolIssues,
      { isEdit: true, isDeactivating: options.isDeactivating }
    ),
    supportRef: getServerSupportTraceId(error),
    isRetryable: isRetryableApiError(error),
  };
}

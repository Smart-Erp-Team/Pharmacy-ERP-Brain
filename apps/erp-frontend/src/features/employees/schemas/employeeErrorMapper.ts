import {
  formatApiErrorText,
  formatErrorWithUnmappedDetails,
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

function isEmployeeFieldPath(
  field: string | undefined
): field is EmployeeFieldPath {
  return typeof field === 'string' && EMPLOYEE_FORM_FIELDS.has(field);
}

function resolveEmployeeFieldPath(
  field: string | undefined
): EmployeeFieldPath | null {
  if (typeof field !== 'string') {
    return null;
  }
  const trimmed = field.trim();
  if (trimmed === 'address') {
    return 'address.line1';
  }
  return isEmployeeFieldPath(trimmed) ? trimmed : null;
}

export function applyEmployeeFormApiError(
  error: unknown,
  setError: UseFormSetError<EmployeeFormValues>
): string | null {
  if (!(error instanceof ApiClientError)) {
    return 'Unable to save employee. Please try again.';
  }

  let mappedFieldError = false;
  const unmappedIssues: string[] = [];
  for (const detail of error.details) {
    const fieldPath = resolveEmployeeFieldPath(detail.field);
    if (fieldPath) {
      setError(fieldPath, {
        type: 'server',
        message: formatApiErrorText(detail.issue),
      });
      mappedFieldError = true;
    } else {
      unmappedIssues.push(detail.issue);
    }
  }

  const isConflict = error.code === 'CONFLICT' || error.status === 409;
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
    return formatErrorWithUnmappedDetails(
      error,
      'The request failed. Please try again.',
      unmappedIssues
    );
  }

  return null;
}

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
import type { FieldValues, Path, UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import type { BranchScope } from '../../../types/api';
import type {
  CreateUserFormValues,
  EditUserFormValues,
  PasswordResetFormValues,
} from './userSchema';

export interface UserFormErrorOptions {
  readonly branchScope?: BranchScope;
}

const EMPLOYEE_ALREADY_LINKED_PATTERN = /already has a user account/i;
const DUPLICATE_USERNAME_PATTERN = /username/i;

function isBranchIdsField(field: string): boolean {
  return (
    field === 'branch_ids' ||
    field.startsWith('branch_ids[') ||
    field.startsWith('branch_ids.')
  );
}

function mapCreateUserField(
  field: string,
  branchScope?: BranchScope
): Path<CreateUserFormValues> | null {
  if (isBranchIdsField(field)) {
    return branchScope === 'ALL' ? null : 'branch_ids';
  }
  switch (field) {
    case 'employee_id':
    case 'username':
    case 'password':
    case 'role':
    case 'branch_scope':
      return field;
    default:
      return null;
  }
}

function mapEditUserField(
  field: string,
  branchScope?: BranchScope
): Path<EditUserFormValues> | null {
  if (isBranchIdsField(field)) {
    return branchScope === 'ALL' ? null : 'branch_ids';
  }
  switch (field) {
    case 'role':
    case 'branch_scope':
    case 'is_active':
      return field;
    default:
      return null;
  }
}

function mapPasswordResetField(
  field: string
): Path<PasswordResetFormValues> | null {
  switch (field) {
    case 'new_password':
      return 'new_password';
    default:
      return null;
  }
}

function isBannerRequiredError(error: ApiClientError): boolean {
  return (
    (error.status !== undefined && error.status >= 500) ||
    error.code === 'CONFLICT' ||
    error.code === 'IDEMPOTENCY_MISMATCH' ||
    error.code === 'INVALID_STATE_TRANSITION' ||
    error.status === 409 ||
    error.code === 'FORBIDDEN' ||
    error.code === 'FORBIDDEN_BRANCH' ||
    error.status === 403 ||
    error.code === 'NOT_FOUND' ||
    error.status === 404 ||
    error.code === 'UNAUTHORIZED' ||
    error.status === 401 ||
    error.code === 'MALFORMED_REQUEST' ||
    error.status === 400
  );
}

function formatUserDomainErrorMessage(
  error: ApiClientError,
  fallback: string,
  unmappedIssues: readonly string[],
  notFoundFallback: string
): string {
  if (getRuntimeModeMismatchKind(error)) {
    return formatFriendlyApiErrorMessage(error, fallback);
  }

  if (error.code === 'FORBIDDEN_BRANCH') {
    return 'You do not have access to this branch.';
  }

  if (error.code === 'NOT_FOUND' || error.status === 404) {
    return notFoundFallback;
  }

  return formatFriendlyApiErrorMessage(error, fallback, unmappedIssues);
}

function applyMappedApiError<TFieldValues extends FieldValues>(
  error: unknown,
  fallbackMessage: string,
  notFoundFallback: string,
  setError: UseFormSetError<TFieldValues>,
  mapField: (field: string) => Path<TFieldValues> | null,
  onConflictWithoutDetails?: (error: ApiClientError) => void
): string | null {
  if (!(error instanceof ApiClientError)) {
    return formatFriendlyApiErrorMessage(error, fallbackMessage);
  }

  let mappedFieldError = false;
  const unmappedIssues: string[] = [];
  for (const detail of error.details) {
    const normalizedField = normalizeWireFieldPath(detail.field);
    if (!normalizedField) {
      if (detail.issue.trim()) {
        unmappedIssues.push(detail.issue);
      }
      continue;
    }
    if (isTechnicalProtocolField(normalizedField)) {
      continue;
    }
    const targetPath = mapField(normalizedField);
    if (targetPath) {
      setError(targetPath, {
        type: 'server',
        message: formatApiErrorText(detail.issue),
      });
      mappedFieldError = true;
    } else if (detail.issue.trim()) {
      unmappedIssues.push(detail.issue);
    }
  }

  if (error.details.length === 0 && error.code === 'CONFLICT') {
    onConflictWithoutDetails?.(error);
  }

  if (
    !mappedFieldError ||
    unmappedIssues.length > 0 ||
    isBannerRequiredError(error)
  ) {
    return formatUserDomainErrorMessage(
      error,
      fallbackMessage,
      unmappedIssues,
      notFoundFallback
    );
  }

  return null;
}

export function applyCreateUserFormApiError(
  error: unknown,
  setError: UseFormSetError<CreateUserFormValues>,
  options: UserFormErrorOptions = {}
): string | null {
  return applyMappedApiError(
    error,
    'Unable to create user account. Please try again.',
    'The selected employee could not be found or is inactive.',
    setError,
    (field) => mapCreateUserField(field, options.branchScope),
    (conflictError) => {
      if (EMPLOYEE_ALREADY_LINKED_PATTERN.test(conflictError.message)) {
        setError('employee_id', {
          type: 'server',
          message: 'This employee already has a login account.',
        });
      } else if (DUPLICATE_USERNAME_PATTERN.test(conflictError.message)) {
        setError('username', {
          type: 'server',
          message: 'That username is already taken — please choose another.',
        });
      }
    }
  );
}

export function applyEditUserFormApiError(
  error: unknown,
  setError: UseFormSetError<EditUserFormValues>,
  options: UserFormErrorOptions = {}
): string | null {
  return applyMappedApiError(
    error,
    'Unable to update user account. Please try again.',
    'The specified user account could not be found.',
    setError,
    (field) => mapEditUserField(field, options.branchScope)
  );
}

export function applyPasswordResetFormApiError(
  error: unknown,
  setError: UseFormSetError<PasswordResetFormValues>
): string | null {
  return applyMappedApiError(
    error,
    'Unable to reset user password. Please try again.',
    'The specified user account could not be found.',
    setError,
    mapPasswordResetField
  );
}

export function buildUserFormErrorFeedback(
  error: unknown,
  message: string | null,
  defaultTitle: string,
  notFoundTitle = 'User not found'
): ErrorFeedback | null {
  if (!message) {
    return null;
  }
  return {
    title: getApiErrorTitle(error, defaultTitle, { notFoundTitle }),
    message,
    supportRef: getServerSupportTraceId(error),
    isRetryable: isRetryableApiError(error),
  };
}

export function formatUserActionError(
  error: unknown,
  fallback: string,
  defaultTitle: string
): ErrorFeedback {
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
      notFoundTitle: 'User not found',
    }),
    message: formatUserDomainErrorMessage(
      error,
      fallback,
      nonProtocolIssues,
      'The specified user account could not be found.'
    ),
    supportRef: getServerSupportTraceId(error),
    isRetryable: isRetryableApiError(error),
  };
}

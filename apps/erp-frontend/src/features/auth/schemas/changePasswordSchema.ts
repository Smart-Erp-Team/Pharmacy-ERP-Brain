import {
  formatApiErrorText,
  formatApiErrorMessage,
} from '../../../lib/api/errorFormatting';
import { isAxiosError } from 'axios';
import type { UseFormSetError } from 'react-hook-form';
import { z } from 'zod';
import { ApiClientError } from '../../../lib/api/client';
import type { ChangePasswordRequest } from '../../../types/api';

export const MIN_NEW_PASSWORD_LENGTH = 12;

export const changePasswordSchema = z
  .object({
    current_password: z.string().min(1, 'Current password is required'),
    new_password: z
      .string()
      .min(
        MIN_NEW_PASSWORD_LENGTH,
        `New password must be at least ${MIN_NEW_PASSWORD_LENGTH} characters`
      )
      .refine((value) => value.trim().length > 0, {
        message: 'New password cannot be whitespace only',
      }),
    confirm_password: z.string().min(1, 'Please confirm your new password'),
  })
  .superRefine((values, ctx) => {
    if (
      values.current_password.length > 0 &&
      values.new_password === values.current_password
    ) {
      ctx.addIssue({
        code: 'custom',
        path: ['new_password'],
        message: 'New password must differ from current password',
      });
    }

    if (values.confirm_password !== values.new_password) {
      ctx.addIssue({
        code: 'custom',
        path: ['confirm_password'],
        message: 'Passwords do not match',
      });
    }
  });

export type ChangePasswordFormValues = z.infer<typeof changePasswordSchema>;

export function toChangePasswordPayload(
  values: ChangePasswordFormValues
): ChangePasswordRequest {
  return {
    current_password: values.current_password,
    new_password: values.new_password,
  };
}

type ServerPasswordField = 'current_password' | 'new_password';

function mapChangePasswordField(field: string): ServerPasswordField | null {
  if (field === 'current_password' || field === 'new_password') {
    return field;
  }
  return null;
}

function isTopLevelBannerError(error: ApiClientError): boolean {
  const status = error.status;
  return (
    status === 400 ||
    status === 403 ||
    status === 404 ||
    status === 409 ||
    (status !== undefined && status >= 500) ||
    error.code === 'MALFORMED_REQUEST' ||
    error.code === 'FORBIDDEN' ||
    error.code === 'NOT_FOUND' ||
    error.code === 'CONFLICT' ||
    error.code === 'IDEMPOTENCY_MISMATCH'
  );
}

export function applyChangePasswordServerErrors(
  error: unknown,
  setError: UseFormSetError<ChangePasswordFormValues>
): string | null {
  if (error instanceof ApiClientError) {
    let mappedFieldError = false;
    const unmappedIssues: string[] = [];

    for (const detail of error.details) {
      const targetField = detail.field
        ? mapChangePasswordField(detail.field)
        : null;
      if (targetField) {
        setError(targetField, {
          type: 'server',
          message: formatApiErrorText(detail.issue),
        });
        mappedFieldError = true;
      } else {
        const formattedIssue = formatApiErrorText(detail.issue).trim();
        if (formattedIssue.length > 0) {
          unmappedIssues.push(formattedIssue);
        }
      }
    }

    if (unmappedIssues.length > 0) {
      const baseMessage = formatApiErrorMessage(
        error,
        'Unable to update password.'
      );
      const uniqueIssues = Array.from(new Set(unmappedIssues)).filter(
        (issue) => !baseMessage.includes(issue)
      );
      return uniqueIssues.length > 0
        ? `${baseMessage} ${uniqueIssues.join(' ')}`
        : baseMessage;
    }

    if (!mappedFieldError || isTopLevelBannerError(error)) {
      return formatApiErrorMessage(error, 'Unable to update password.');
    }

    return null;
  }

  if (isAxiosError(error)) {
    return error.code === 'ECONNABORTED'
      ? 'The request timed out. Please try again.'
      : 'Cannot reach the server. Check your connection and try again.';
  }

  return 'Unable to change password. Please try again.';
}

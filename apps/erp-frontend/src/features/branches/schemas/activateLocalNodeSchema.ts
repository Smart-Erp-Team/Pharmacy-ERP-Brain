import {
  formatApiErrorText,
  formatApiErrorMessage,
  getServerSupportTraceId,
} from '../../../lib/api/errorFormatting';
import type { UseFormSetError } from 'react-hook-form';
import { z } from 'zod';
import { ApiClientError } from '../../../lib/api/client';
import type { ActivateLocalNodeRequest } from '../../../types/api';

function isValidHttpUrl(value: string): boolean {
  try {
    const parsed = new URL(value);
    return parsed.protocol === 'http:' || parsed.protocol === 'https:';
  } catch {
    return false;
  }
}

export const activateLocalNodeSchema = z.object({
  token: z.string().trim().min(1, 'Device activation code is required'),
  cloud_base_url: z
    .string()
    .trim()
    .refine(
      (value) => value.length === 0 || isValidHttpUrl(value),
      'Server address must be a valid http:// or https:// URL'
    ),
});

export type ActivateLocalNodeFormValues = z.infer<
  typeof activateLocalNodeSchema
>;

export function toActivateLocalNodePayload(
  values: ActivateLocalNodeFormValues
): ActivateLocalNodeRequest {
  const trimmedUrl = values.cloud_base_url.trim().replace(/\/+$/, '');
  return {
    token: values.token.trim(),
    ...(trimmedUrl.length > 0 ? { cloud_base_url: trimmedUrl } : {}),
  };
}

export interface ActivateLocalNodeServerError {
  title: string;
  supportRef?: string;
  message: string;
  isRetryable: boolean;
}

type ActivateLocalNodeField = 'token' | 'cloud_base_url';

function isActivateLocalNodeField(
  field: string | undefined
): field is ActivateLocalNodeField {
  return field === 'token' || field === 'cloud_base_url';
}

const ALREADY_INITIALIZED_CONFLICT_PATTERN =
  /already enrolled|initialized with local branch data|\/local-node\/reauthorize/i;

/**
 * Maps `POST /api/v1/local-node/activate` server errors onto React Hook Form
 * fields (`token`, `cloud_base_url`) and returns a structured banner error
 * with an `isRetryable` hint for transient / Cloud-unreachable failures.
 */
export function applyActivateLocalNodeServerErrors(
  error: unknown,
  setError: UseFormSetError<ActivateLocalNodeFormValues>
): ActivateLocalNodeServerError {
  if (!(error instanceof ApiClientError)) {
    return {
      title: 'Activation failed',
      message:
        'Unable to reach the Branch Terminal. Check that the local terminal service is running and try again.',
      isRetryable: true,
    };
  }

  for (const detail of error.details) {
    if (isActivateLocalNodeField(detail.field)) {
      setError(detail.field, {
        type: 'server',
        message: formatApiErrorText(detail.issue),
      });
    }
  }

  if (error.status === 422 || error.code === 'VALIDATION_ERROR') {
    return {
      title: 'Check activation details',
      message: formatApiErrorMessage(
        error,
        'The request failed. Please try again.'
      ),
      isRetryable: false,
    };
  }

  if (error.status === 401 || error.code === 'UNAUTHORIZED') {
    return {
      title: 'Invalid or expired activation code',
      message:
        'This activation code is invalid, expired, or has already been activated. Get a fresh one-time code from Central Office and try again.',
      isRetryable: false,
    };
  }

  if (error.status === 403 || error.code === 'FORBIDDEN') {
    return {
      title: 'Activation not permitted',
      message: formatApiErrorMessage(
        error,
        'The request failed. Please try again.'
      ),
      isRetryable: false,
    };
  }

  if (error.status === 404 || error.code === 'NOT_FOUND') {
    return {
      title: 'Branch Terminal unavailable',
      message:
        'Device activation is only available on a Branch Terminal. Switch to Branch Terminal mode and try again.',
      isRetryable: false,
    };
  }

  if (error.status === 409 || error.code === 'CONFLICT') {
    const isAlreadyInitialized =
      ALREADY_INITIALIZED_CONFLICT_PATTERN.test(error.message) ||
      error.details.some((detail) =>
        ALREADY_INITIALIZED_CONFLICT_PATTERN.test(detail.issue)
      );

    if (isAlreadyInitialized) {
      return {
        title: 'Terminal already initialized',
        message: formatApiErrorMessage(
          error,
          'This terminal is already enrolled or initialized with local branch data. Re-authorize the same branch or reset the terminal as an Admin.'
        ),
        isRetryable: false,
      };
    }

    return {
      title: 'Could not reach Central Office',
      message: formatApiErrorMessage(
        error,
        'The request failed. Please try again.'
      ),
      isRetryable: true,
    };
  }

  if (error.status === 400 || error.code === 'MALFORMED_REQUEST') {
    return {
      title: 'Malformed activation request',
      message: formatApiErrorMessage(
        error,
        'The request failed. Please try again.'
      ),
      isRetryable: false,
    };
  }

  return {
    supportRef: getServerSupportTraceId(error),
    title: 'Activation failed',
    message: formatApiErrorMessage(
      error,
      'The request failed. Please try again.'
    ),
    isRetryable: true,
  };
}

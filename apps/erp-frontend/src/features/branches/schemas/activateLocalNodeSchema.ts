import {
  formatApiErrorText,
  formatFriendlyApiErrorMessage,
  formatTransportErrorMessage,
  getServerSupportTraceId,
  isRetryableApiError,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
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
      message: formatTransportErrorMessage(
        error,
        'Unable to reach the Branch Terminal. Check that the local terminal service is running and try again.',
        'Activation timed out while contacting Central Office. Refresh terminal status before retrying.'
      ),
      isRetryable: true,
    };
  }

  const unmappedIssues: string[] = [];
  for (const detail of error.details) {
    const normalizedField = normalizeWireFieldPath(detail.field);
    if (isActivateLocalNodeField(normalizedField)) {
      setError(normalizedField, {
        type: 'server',
        message: formatApiErrorText(detail.issue),
      });
    } else if (!isTechnicalProtocolField(normalizedField)) {
      const cleaned = formatApiErrorText(detail.issue, '').trim();
      if (cleaned) {
        unmappedIssues.push(cleaned);
      }
    }
  }

  if (error.status === 422 || error.code === 'VALIDATION_ERROR') {
    return {
      title: 'Check activation details',
      message: formatFriendlyApiErrorMessage(
        error,
        'Check the activation code and server address, then try again.',
        unmappedIssues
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

  if (error.code === 'FORBIDDEN_BRANCH') {
    return {
      title: 'Branch access restricted',
      message:
        'This activation code is not permitted for the target branch. Verify the branch in Central Office and try again.',
      isRetryable: false,
    };
  }

  if (error.status === 403 || error.code === 'FORBIDDEN') {
    return {
      title: 'Activation not permitted',
      message: formatFriendlyApiErrorMessage(
        error,
        'You do not have permission to activate this terminal.'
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
        message:
          'This terminal is already enrolled or initialized with local branch data. Re-authorize the same branch or reset the terminal as an Admin.',
        isRetryable: false,
      };
    }

    const raw = error.message.toLowerCase();

    if (raw.includes('initial branch bootstrap')) {
      return {
        title: 'Terminal linked — initial sync interrupted',
        message:
          'This terminal was linked to its branch, but the initial data download was interrupted. Refresh terminal status or wait a moment for background sync to finish.',
        isRetryable: false,
      };
    }

    if (
      raw.includes('unreachable') ||
      raw.includes('temporarily unavailable')
    ) {
      return {
        title: 'Could not reach Central Office',
        message:
          'Central Office is temporarily unreachable. Verify the Central Office server is running and try again.',
        isRetryable: true,
      };
    }

    if (raw.includes('cloud erp rejected')) {
      return {
        title: 'Central Office rejected activation',
        message: formatFriendlyApiErrorMessage(
          error,
          'Central Office rejected the activation request. Verify the server address and activation code, then try again.'
        ),
        isRetryable: false,
      };
    }

    return {
      title: 'Could not reach Central Office',
      message: formatFriendlyApiErrorMessage(
        error,
        'The request failed. Please try again.'
      ),
      isRetryable: true,
    };
  }

  if (error.status === 400 || error.code === 'MALFORMED_REQUEST') {
    return {
      title: 'Malformed activation request',
      message: formatFriendlyApiErrorMessage(
        error,
        'The request could not be processed. Please review your entries and try again.'
      ),
      isRetryable: false,
    };
  }

  return {
    supportRef: getServerSupportTraceId(error),
    title: 'Activation failed',
    message: formatFriendlyApiErrorMessage(
      error,
      'The request failed. Please try again.'
    ),
    isRetryable: isRetryableApiError(error),
  };
}

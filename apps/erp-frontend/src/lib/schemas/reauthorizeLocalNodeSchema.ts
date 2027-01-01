import type { UseFormSetError } from 'react-hook-form';
import { z } from 'zod';
import { ApiClientError } from '../api/client';
import {
  formatApiErrorText,
  formatFriendlyApiErrorMessage,
  formatRuntimeModeMismatchMessage,
  formatTransportErrorMessage,
  getRuntimeModeMismatchKind,
  getServerSupportTraceId,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
} from '../api/errorFormatting';
import type { ReauthorizeLocalNodeRequest } from '../../types/api';

export const reauthorizeLocalNodeSchema = z.object({
  token: z.string().trim().min(1, 'New activation code is required'),
});

export type ReauthorizeLocalNodeFormValues = z.infer<
  typeof reauthorizeLocalNodeSchema
>;

export function toReauthorizeLocalNodePayload(
  values: ReauthorizeLocalNodeFormValues,
  pinnedCloudBaseUrl: string | null | undefined
): ReauthorizeLocalNodeRequest {
  const trimmedUrl = pinnedCloudBaseUrl?.trim().replace(/\/+$/, '') ?? '';
  return {
    token: values.token.trim(),
    ...(trimmedUrl.length > 0 ? { cloud_base_url: trimmedUrl } : {}),
  };
}

export interface ReauthorizeLocalNodeServerError {
  readonly title: string;
  readonly message: string;
  readonly supportRef?: string;
}

export function applyReauthorizeLocalNodeServerErrors(
  error: unknown,
  setError: UseFormSetError<ReauthorizeLocalNodeFormValues>
): ReauthorizeLocalNodeServerError {
  if (!(error instanceof ApiClientError)) {
    return {
      title: 'Re-authorization failed',
      message: formatTransportErrorMessage(
        error,
        'Unable to reach the Branch Terminal. Check that the local terminal service is running and try again.',
        'The re-authorization request timed out while contacting Central Office. Verify terminal status and try again.'
      ),
    };
  }

  let hasCloudUrlMismatch = false;
  const unmappedIssues: string[] = [];

  for (const detail of error.details) {
    const normalizedField = normalizeWireFieldPath(detail.field);
    if (normalizedField === 'token') {
      setError('token', {
        type: 'server',
        message: formatApiErrorText(detail.issue),
      });
    } else if (normalizedField === 'cloud_base_url') {
      hasCloudUrlMismatch = true;
    } else if (!isTechnicalProtocolField(normalizedField)) {
      const cleaned = formatApiErrorText(detail.issue, '').trim();
      if (cleaned) {
        unmappedIssues.push(cleaned);
      }
    }
  }

  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch || error.status === 404 || error.code === 'NOT_FOUND') {
    return {
      title: 'Branch terminal required',
      message: formatRuntimeModeMismatchMessage(
        runtimeMismatch ?? 'branch-local-only'
      ),
    };
  }

  if (error.status === 422 || error.code === 'VALIDATION_ERROR') {
    if (hasCloudUrlMismatch) {
      return {
        title: 'Central Office server mismatch',
        message:
          'Re-authorization must use the same Central Office server this terminal is linked to. To connect to a different server, reset this terminal first.',
      };
    }
    return {
      title: 'Re-authorization details invalid',
      message: formatFriendlyApiErrorMessage(
        error,
        'Check the activation code and try again.',
        unmappedIssues
      ),
    };
  }

  if (error.status === 409 || error.code === 'CONFLICT') {
    const raw = error.message.toLowerCase();

    if (raw.includes('static') || raw.includes('enrollmenttoken')) {
      return {
        title: 'Static enrollment cannot be re-authorized',
        message:
          'This terminal uses a static server credential configured by your administrator and cannot be rotated from the UI.',
      };
    }

    if (raw.includes('not enrolled')) {
      return {
        title: 'Terminal is not activated yet',
        message:
          'This terminal is not linked to a branch yet. Complete initial branch activation instead of re-authorizing.',
      };
    }

    if (raw.includes('cloudbaseurl') || raw.includes('pinned')) {
      return {
        title: 'Central Office address not configured',
        message:
          'This terminal does not have a valid Central Office server address configured. Contact your administrator.',
      };
    }

    if (
      raw.includes('unreachable') ||
      raw.includes('temporarily unavailable')
    ) {
      return {
        title: 'Could not reach Central Office',
        message:
          'Central Office is temporarily unreachable. Check the connection and try again.',
      };
    }

    if (
      raw.includes('different organization') ||
      raw.includes('different branch') ||
      raw.includes('belongs to a different')
    ) {
      return {
        title: 'Activation code belongs to another branch',
        message:
          'Generate a fresh activation code for this exact pharmacy branch in Central Office and try again.',
      };
    }

    if (raw.includes('cloud erp rejected')) {
      return {
        title: 'Central Office rejected re-authorization',
        message: formatFriendlyApiErrorMessage(
          error,
          'Central Office rejected the re-authorization request. Verify the activation code and try again.'
        ),
      };
    }

    return {
      title: 'Re-authorization blocked',
      message: formatFriendlyApiErrorMessage(
        error,
        'Generate a fresh activation code for this exact pharmacy branch in Central Office and try again.'
      ),
    };
  }

  if (error.status === 401 || error.code === 'UNAUTHORIZED') {
    return {
      title: 'Invalid or expired activation code',
      message:
        'This activation code is invalid, expired, or already used. Generate a new code in Central Office for this branch.',
    };
  }

  if (error.code === 'FORBIDDEN_BRANCH') {
    return {
      title: 'Branch access restricted',
      message:
        'You do not have access to this terminal’s enrolled branch. Sign in with an Admin account assigned to this branch.',
    };
  }

  if (error.status === 403 || error.code === 'FORBIDDEN') {
    return {
      title: 'Admin access required',
      message:
        'Only an Admin with access to this branch can re-authorize this terminal.',
    };
  }

  if (error.status === 400 || error.code === 'MALFORMED_REQUEST') {
    return {
      title: 'Malformed re-authorization request',
      message: formatFriendlyApiErrorMessage(
        error,
        'The re-authorization request could not be processed. Check the activation code and try again.'
      ),
    };
  }

  return {
    title: 'Re-authorization failed',
    message: formatFriendlyApiErrorMessage(
      error,
      'Could not re-authorize this terminal. Please try again.'
    ),
    supportRef: getServerSupportTraceId(error),
  };
}

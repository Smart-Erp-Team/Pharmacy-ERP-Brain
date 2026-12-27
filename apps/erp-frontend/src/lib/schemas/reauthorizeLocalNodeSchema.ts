import type { UseFormSetError } from 'react-hook-form';
import { z } from 'zod';
import { ApiClientError } from '../api/client';
import {
  formatApiErrorMessage,
  formatApiErrorText,
  getServerSupportTraceId,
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
      message:
        'Unable to reach the Branch Terminal. Check that the local terminal service is running and try again.',
    };
  }

  for (const detail of error.details) {
    if (detail.field === 'token') {
      setError('token', {
        type: 'server',
        message: formatApiErrorText(detail.issue),
      });
    }
  }

  const unmappedIssues = error.details
    .filter((detail) => detail.field !== 'token' && detail.issue.trim())
    .map((detail) => formatApiErrorText(detail.issue));

  if (error.status === 422 || error.code === 'VALIDATION_ERROR') {
    const baseMessage = formatApiErrorMessage(
      error,
      'Check the activation code and server details, then try again.'
    );
    return {
      title: 'Re-authorization details invalid',
      message:
        unmappedIssues.length > 0
          ? `${baseMessage} ${unmappedIssues.join(' ')}`
          : baseMessage,
    };
  }

  if (error.status === 409 || error.code === 'CONFLICT') {
    const raw = error.message.toLowerCase();
    const isStatic = raw.includes('static');
    const isBranchMismatch =
      raw.includes('branch') || raw.includes('organization');
    return {
      title: isStatic
        ? 'Static enrollment cannot be re-authorized'
        : isBranchMismatch
          ? 'Activation code belongs to another branch'
          : 'Re-authorization blocked',
      message: formatApiErrorMessage(
        error,
        isStatic
          ? 'This terminal uses a static server credential configured by your administrator and cannot be rotated from the UI.'
          : 'Generate a fresh activation code for this exact pharmacy branch in Central Office and try again.'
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

  if (error.status === 403 || error.code === 'FORBIDDEN') {
    return {
      title: 'Admin access required',
      message: formatApiErrorMessage(
        error,
        'Only an Admin with access to this branch can re-authorize this terminal.'
      ),
    };
  }

  return {
    title: 'Re-authorization failed',
    message: formatApiErrorMessage(
      error,
      'Could not re-authorize this terminal. Please try again.'
    ),
    supportRef: getServerSupportTraceId(error),
  };
}

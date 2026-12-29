/**
 * Pharmacy ERP — Standalone Brain Error & ActionResult Formatter
 *
 * Maps live `BrainClientError` envelopes, empty-`details` `503`s, plain-text
 * `500`s, and `BrainActionResult.error_code` values to plain pharmacy copy.
 * Never depends on ERP's `ApiClientError`. Exposes `supportRef` strictly on
 * HTTP `5xx` responses with a `trace_id`, and strips raw UUIDs from text.
 */

import { isBrainClientError, type BrainClientError } from './brainClient';
import type { BrainActionResult } from './brainSchemas';
import { formatShortSupportRef, sanitizeRawUuids } from './errorFormatting';

export type BrainErrorContext =
  'general' | 'forecast' | 'approve' | 'reject' | 'create_proposal';

export interface BrainErrorFeedback {
  readonly title: string;
  readonly message: string;
  readonly supportRef?: string;
  readonly isRetryable: boolean;
  readonly issueCode?: string;
}

export interface FormatBrainErrorOptions {
  readonly context?: BrainErrorContext;
  readonly fallbackTitle?: string;
  readonly fallbackMessage?: string;
}

export function getBrainSupportRef(error: unknown): string | undefined {
  if (!isBrainClientError(error)) {
    return undefined;
  }
  if (
    error.status === undefined ||
    !Number.isInteger(error.status) ||
    error.status < 500 ||
    error.status >= 600 ||
    !error.trace_id
  ) {
    return undefined;
  }
  const formatted = formatShortSupportRef(error.trace_id);
  return formatted.length > 0 ? formatted : undefined;
}

export function getPrimaryBrainIssue(error: unknown): string | undefined {
  if (!isBrainClientError(error)) {
    return undefined;
  }
  for (const detail of error.details) {
    const trimmed = detail.issue.trim();
    if (trimmed.length > 0) {
      return trimmed;
    }
  }
  return undefined;
}

function cleanBrainMessage(message: string, fallback: string): string {
  const cleaned = sanitizeRawUuids(message).trim();
  return cleaned.length > 0 ? cleaned : fallback;
}

function mapIssueFeedback(
  issue: string,
  context: BrainErrorContext,
  supportRef: string | undefined
): BrainErrorFeedback | null {
  switch (issue) {
    case 'token_verification_not_configured':
    case 'unknown_signing_key':
    case 'unsupported_algorithm':
      return {
        title: 'AI service not configured',
        message:
          'AI service is not configured yet — ERP operations are unaffected.',
        supportRef,
        isRetryable: false,
        issueCode: issue,
      };
    case 'signing_keys_unavailable':
      return {
        title: 'AI authentication temporarily unavailable',
        message:
          'The AI service could not verify sessions right now — ERP operations are unaffected.',
        supportRef,
        isRetryable: true,
        issueCode: issue,
      };
    case 'token_expired':
      return {
        title: 'Session refresh required',
        message:
          'Your Cloud session expired while contacting the AI service. Please try again or sign in again.',
        supportRef,
        isRetryable: true,
        issueCode: issue,
      };
    case 'missing_token':
    case 'malformed_token':
    case 'invalid_token':
    case 'missing_identity_claims':
    case 'missing_branch_scope':
    case 'invalid_branch_ids':
      return {
        title: 'AI authentication error',
        message:
          'Could not verify your session with the AI service. Sign out and sign back in if this persists.',
        supportRef,
        isRetryable: false,
        issueCode: issue,
      };
    case 'TENANT_NOT_ACTIVE':
      return {
        title: 'AI insights not activated',
        message: 'AI insights are not activated for this pharmacy yet.',
        supportRef,
        isRetryable: false,
        issueCode: issue,
      };
    case 'branch_not_assigned':
      return {
        title: 'Branch access restricted',
        message: 'You do not have access to AI data for this branch.',
        supportRef,
        isRetryable: false,
        issueCode: issue,
      };
    case 'proposal_not_found':
      return {
        title: 'Suggestion not found',
        message:
          'This suggestion could not be found or is not accessible for your assigned branches.',
        supportRef,
        isRetryable: false,
        issueCode: issue,
      };
    case 'recommendation_not_found':
      return {
        title: 'Suggestion not found',
        message: 'This AI suggestion could not be found.',
        supportRef,
        isRetryable: false,
        issueCode: issue,
      };
    case 'HASH_MISMATCH':
      return {
        title: 'Suggestion values changed',
        message:
          'The suggested reorder levels changed before your decision. Reviewing the latest values now.',
        supportRef,
        isRetryable: true,
        issueCode: issue,
      };
    case 'PROPOSAL_EXPIRED':
      return {
        title: 'Suggestion expired',
        message:
          'This suggestion expired before a decision was recorded. Check for a newer AI suggestion.',
        supportRef,
        isRetryable: false,
        issueCode: issue,
      };
    case 'EXECUTION_IN_PROGRESS':
      return {
        title: 'Update already in progress',
        message:
          context === 'approve'
            ? 'This reorder rule update is already being sent to ERP. Check Reorder Levels before retrying.'
            : 'This suggestion is currently being processed. Please wait a moment and refresh.',
        supportRef,
        isRetryable: true,
        issueCode: issue,
      };
    case 'ALREADY_DECIDED':
      return {
        title: 'Already decided',
        message: 'A decision has already been recorded for this suggestion.',
        supportRef,
        isRetryable: false,
        issueCode: issue,
      };
    case 'RECOMMENDATION_NOT_ACTIVE':
      return {
        title: 'Suggestion no longer active',
        message:
          'This AI suggestion is no longer active and cannot be turned into an approval proposal.',
        supportRef,
        isRetryable: false,
        issueCode: issue,
      };
    case 'INVALID_RECOMMENDATION':
      return {
        title: 'Invalid suggestion',
        message:
          'This AI suggestion is missing valid reorder values and cannot be applied.',
        supportRef,
        isRetryable: false,
        issueCode: issue,
      };
    case 'TOOL_NOT_AVAILABLE':
      return {
        title: 'Action not supported yet',
        message:
          'Only reorder level updates can be approved directly from AI right now.',
        supportRef,
        isRetryable: false,
        issueCode: issue,
      };
    default:
      if (issue.startsWith('missing_scope:')) {
        return {
          title: 'Access restricted',
          message: 'Your role does not have permission for this AI action.',
          supportRef,
          isRetryable: false,
          issueCode: issue,
        };
      }
      return null;
  }
}

function formatBrainClientError(
  error: BrainClientError,
  options: FormatBrainErrorOptions
): BrainErrorFeedback {
  const context = options.context ?? 'general';
  const supportRef = getBrainSupportRef(error);
  const issue = getPrimaryBrainIssue(error);

  if (issue) {
    const mapped = mapIssueFeedback(issue, context, supportRef);
    if (mapped) {
      return mapped;
    }
  }

  if (error.code === 'BRANCH_LOCAL_BLOCKED') {
    return {
      title: 'Central Office required',
      message:
        'AI features are only available while connected to Central Office (Cloud).',
      isRetryable: false,
    };
  }

  if (error.code === 'INVALID_RESPONSE') {
    return {
      title: 'AI service response invalid',
      message:
        'Received an unexpected response from the AI service. Core ERP operations are unaffected.',
      supportRef,
      isRetryable: true,
    };
  }

  if (error.code === 'TIMEOUT') {
    return {
      title: 'AI service timed out',
      message:
        context === 'approve'
          ? 'The approval request timed out. The reorder rule may already have been saved in ERP — check Reorder Levels before retrying.'
          : 'The AI service took too long to respond. Please try again.',
      supportRef,
      isRetryable: true,
    };
  }

  if (error.code === 'NETWORK_ERROR') {
    return {
      title: 'AI service unreachable',
      message:
        context === 'approve'
          ? 'Could not reach the AI service to confirm the update. Check Reorder Levels before retrying.'
          : 'Could not reach the AI service right now. Core ERP operations are unaffected.',
      isRetryable: true,
    };
  }

  if (error.code === 'DEPENDENCY_UNAVAILABLE' || error.status === 503) {
    return {
      title: 'AI service temporarily unavailable',
      message:
        context === 'approve'
          ? 'The AI service could not confirm saving your decision. The reorder rule may already have been updated in ERP — check Reorder Levels before retrying.'
          : 'The AI service is temporarily unavailable. Core ERP operations are unaffected.',
      supportRef,
      isRetryable: true,
      issueCode: issue,
    };
  }

  if (
    error.code === 'INTERNAL_ERROR' ||
    (error.status !== undefined && error.status >= 500)
  ) {
    return {
      title: 'AI service error',
      message:
        context === 'approve'
          ? 'The AI service encountered an error while applying this update. Check Reorder Levels before retrying.'
          : 'The AI service encountered an unexpected error. Core ERP operations are unaffected.',
      supportRef,
      isRetryable: true,
      issueCode: issue,
    };
  }

  if (error.code === 'NOT_FOUND' || error.status === 404) {
    if (context === 'forecast') {
      return {
        title: 'No forecast available yet',
        message:
          'There is no demand forecast for this medicine at the selected branch yet.',
        isRetryable: false,
        issueCode: issue,
      };
    }
    return {
      title: 'Not found',
      message: cleanBrainMessage(
        error.message,
        'The requested AI data could not be found.'
      ),
      isRetryable: false,
      issueCode: issue,
    };
  }

  if (error.code === 'FORBIDDEN' || error.status === 403) {
    return {
      title: 'Access restricted',
      message: cleanBrainMessage(
        error.message,
        'You do not have permission to access this AI feature.'
      ),
      isRetryable: false,
      issueCode: issue,
    };
  }

  if (error.code === 'UNAUTHORIZED' || error.status === 401) {
    return {
      title: 'AI authentication error',
      message:
        'Could not verify your session with the AI service. Core ERP operations are unaffected.',
      isRetryable: false,
      issueCode: issue,
    };
  }

  if (error.code === 'CONFLICT' || error.code === 'IDEMPOTENCY_CONFLICT') {
    return {
      title: 'Conflicting AI update',
      message: cleanBrainMessage(
        error.message,
        'This AI suggestion changed before your request completed. Refresh and try again.'
      ),
      isRetryable: false,
      issueCode: issue,
    };
  }

  if (error.code === 'VALIDATION_ERROR' || error.status === 400) {
    return {
      title: 'Invalid request',
      message: cleanBrainMessage(
        error.message,
        'The AI request could not be validated. Please review and try again.'
      ),
      isRetryable: false,
      issueCode: issue,
    };
  }

  return {
    title: options.fallbackTitle ?? 'AI service unavailable',
    message: cleanBrainMessage(
      error.message,
      options.fallbackMessage ??
        'Something went wrong while contacting the AI service. Core ERP operations are unaffected.'
    ),
    supportRef,
    isRetryable: true,
    issueCode: issue,
  };
}

export function formatBrainError(
  error: unknown,
  options: FormatBrainErrorOptions = {}
): BrainErrorFeedback {
  if (isBrainClientError(error)) {
    return formatBrainClientError(error, options);
  }

  return {
    title: options.fallbackTitle ?? 'AI service unavailable',
    message:
      options.fallbackMessage ??
      'Could not load AI information right now. Core ERP operations are unaffected.',
    isRetryable: true,
  };
}

export function formatBrainActionErrorCode(
  errorCode: string | null | undefined
): string {
  const normalized = errorCode?.trim() ?? '';
  if (!normalized) {
    return 'Could not complete the ERP reorder rule update. Check Reorder Levels to verify the current rule.';
  }

  switch (normalized) {
    case 'TIMEOUT':
      return 'The ERP update timed out before a response returned. Check Reorder Levels before retrying — the rule may already be saved.';
    case 'DEPENDENCY_UNAVAILABLE':
      return 'Could not reach ERP to save the reorder rule. Check Reorder Levels and try again shortly.';
    case 'UNREADABLE_RESPONSE':
      return 'Received an unreadable response from ERP after submitting the update. Check Reorder Levels to confirm whether it was saved.';
    case 'ATTEMPT_ABANDONED':
      return 'The previous update attempt did not finish cleanly. Check Reorder Levels before retrying.';
    case 'UNAUTHORIZED':
      return 'ERP rejected your session while applying the reorder rule. Sign in again and retry.';
    case 'FORBIDDEN_BRANCH':
      return 'You do not have permission to update reorder rules for this branch.';
    case 'VALIDATION_ERROR':
      return 'ERP rejected the suggested reorder values as invalid. Update the rule manually in Reorder Levels.';
    case 'HTTP_5xx':
      return 'ERP encountered a temporary server error while saving the reorder rule. Check Reorder Levels before retrying.';
    case 'HTTP_4xx':
      return 'ERP rejected this reorder rule update. Review and update it manually in Reorder Levels.';
    default:
      if (/^HTTP_5\d\d$/i.test(normalized)) {
        return 'ERP encountered a temporary server error while saving the reorder rule. Check Reorder Levels before retrying.';
      }
      if (/^HTTP_4\d\d$/i.test(normalized)) {
        return 'ERP rejected this reorder rule update. Review and update it manually in Reorder Levels.';
      }
      return 'Could not complete the ERP reorder rule update. Check Reorder Levels to verify the current rule.';
  }
}

export function formatBrainActionResultMessage(
  result: BrainActionResult
): string {
  if (result.outcome === 'succeeded') {
    return 'Reorder rule updated in ERP successfully.';
  }
  if (result.outcome === 'uncertain') {
    return formatBrainActionErrorCode(result.error_code);
  }
  return formatBrainActionErrorCode(result.error_code);
}

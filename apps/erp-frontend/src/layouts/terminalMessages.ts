import axios from 'axios';
import {
  formatFriendlyApiErrorMessage,
  formatRuntimeModeMismatchMessage,
  formatTransportErrorMessage,
  getServerSupportTraceId,
} from '../lib/api/errorFormatting';
import { ApiClientError } from '../lib/api/client';
import type { LocalNodeResetResult, LocalNodeStatus } from '../types/api';

export function getTerminalResetPreflightBlock(
  status: LocalNodeStatus
): { title: string; body: string } | null {
  if (status.auth_failed) {
    return {
      title: 'Re-authorize before resetting',
      body: 'Terminal sync authorization has expired. Re-authorize this terminal above so pending updates can sync before resetting.',
    };
  }
  if (status.parked_outbox_count > 0) {
    return {
      title: 'Reset blocked by parked updates',
      body: `${status.parked_outbox_count} parked update${status.parked_outbox_count === 1 ? '' : 's'} must be retried or discarded from Central Office (Audit & Settings → Sync Issues & Reviews) before this terminal can be reset.`,
    };
  }
  if (status.conflict_halted) {
    return {
      title: 'Reset blocked by sync conflict',
      body: 'Sync is halted by a conflict. Resolve the blocked update in Central Office first so no local data is lost.',
    };
  }
  return null;
}

export function resetSummary(result: LocalNodeResetResult): string {
  const count = result.synced_operations_count;
  if (result.is_enrolled) {
    const cleanedMessage = result.message
      .replace(
        /note that ENROLLED_BRANCH_ID is still set via static configuration\.?/gi,
        'this terminal remains linked to its server-configured branch.'
      )
      .trim();
    const needsSuffix =
      !/static enrollment|server-configured branch|configured branch/i.test(
        cleanedMessage
      );
    return (
      cleanedMessage +
      (needsSuffix
        ? ' This terminal remains linked to its configured branch.'
        : '') +
      (count ? ' Synced ' + count + ' operation(s).' : '')
    );
  }
  return count
    ? 'Synced ' + count + ' operation(s) and unlinked terminal.'
    : 'Local branch data cleared and terminal unlinked.';
}

function sanitizeResetCopy(raw: string): string {
  return raw
    .replace(/\bin SYNC_OUTBOX\b/gi, 'on this terminal')
    .replace(/\bvia POST \/api\/v1\/local-node\/reauthorize\b/gi, 'above')
    .replace(
      /\bPOST \/api\/v1\/local-node\/reauthorize\b/gi,
      'Re-authorize Terminal'
    )
    .replace(/[ \t]{2,}/g, ' ')
    .trim();
}

export function resetFailure(error: Error | null) {
  const api = error instanceof ApiClientError ? error : null;

  if (!api) {
    const message = !error
      ? undefined
      : axios.isAxiosError(error)
        ? formatTransportErrorMessage(
            error,
            'Unable to verify the branch terminal.',
            'The reset request timed out. Verify terminal status before retrying.'
          )
        : error.message || 'Unable to verify the branch terminal.';
    return {
      title: 'Outcome uncertain. Verify terminal status before retrying.',
      message,
      supportRef: undefined,
      issue: undefined,
      unavailable: false,
    };
  }

  if (api.status === 404 || api.code === 'NOT_FOUND') {
    return {
      title: 'Unavailable on Central Office',
      message: formatRuntimeModeMismatchMessage('branch-local-only'),
      supportRef: undefined,
      issue: undefined,
      unavailable: true,
    };
  }

  if (api.code === 'FORBIDDEN_BRANCH') {
    return {
      title: 'Branch access denied',
      message: 'You do not have access to reset this branch terminal.',
      supportRef: undefined,
      issue: undefined,
      unavailable: true,
    };
  }

  if (api.status === 403 || api.code === 'FORBIDDEN') {
    return {
      title: 'Admin access required',
      message: 'Only an Admin can reset this terminal.',
      supportRef: undefined,
      issue: undefined,
      unavailable: true,
    };
  }

  if (api.status === 401 || api.code === 'UNAUTHORIZED') {
    return {
      title: 'Sign-in required',
      message:
        'Your session expired. Sign in again as an Admin to reset this terminal.',
      supportRef: undefined,
      issue: undefined,
      unavailable: false,
    };
  }

  if (api.status === 409 || api.code === 'CONFLICT') {
    const authDetail = api.details.find((d) => d.field === 'auth_failed');
    const parkedDetail = api.details.find(
      (d) => d.field === 'parked_outbox_count'
    );
    const conflictDetail = api.details.find(
      (d) => d.field === 'conflict_halted'
    );
    const pendingDetail = api.details.find(
      (d) => d.field === 'pending_outbox_count'
    );
    const rawMsg = api.message.toLowerCase();

    const cleanDetailIssue = (
      detail: { issue: string } | undefined,
      message: string
    ): string | undefined => {
      if (!detail?.issue.trim()) return undefined;
      const cleaned = sanitizeResetCopy(detail.issue);
      if (!cleaned) return undefined;
      if (message.toLowerCase().includes(cleaned.toLowerCase())) {
        return undefined;
      }
      return cleaned;
    };

    if (
      authDetail ||
      rawMsg.includes('re-authorize') ||
      rawMsg.includes('credential expired')
    ) {
      return {
        title: 'Re-authorize terminal before resetting',
        message:
          'Terminal sync authorization expired or was revoked. Re-authorize this terminal above so pending updates can sync before resetting.',
        supportRef: undefined,
        issue: undefined,
        unavailable: false,
      };
    }

    if (parkedDetail || rawMsg.includes('parked')) {
      const message = sanitizeResetCopy(
        formatFriendlyApiErrorMessage(
          api,
          'Parked updates must be retried or discarded in Central Office before this terminal can be reset.'
        )
      );
      return {
        title: 'Resolve parked updates in Central Office first',
        message,
        supportRef: undefined,
        issue: cleanDetailIssue(parkedDetail, message),
        unavailable: false,
      };
    }

    if (conflictDetail || rawMsg.includes('conflict')) {
      const message = sanitizeResetCopy(
        formatFriendlyApiErrorMessage(
          api,
          'Automatic sync paused due to a conflict. Resolve the blocked update in Central Office before resetting this terminal.'
        )
      );
      const secondaryDetail = conflictDetail ?? pendingDetail;
      const alreadyMentionsCount = /\b\d+\s+(?:pending|unsynced)\b/i.test(
        message
      );
      return {
        title: 'Sync conflict must be resolved before resetting',
        message,
        supportRef: undefined,
        issue: alreadyMentionsCount
          ? undefined
          : cleanDetailIssue(secondaryDetail, message),
        unavailable: false,
      };
    }

    if (
      rawMsg.includes('could not be reached') ||
      rawMsg.includes('unreachable') ||
      rawMsg.includes('cloud unavailable')
    ) {
      const message = sanitizeResetCopy(
        formatFriendlyApiErrorMessage(
          api,
          'Pending updates could not sync because Central Office is unreachable. Check your connection and try again.'
        )
      );
      const alreadyMentionsCount = /\b\d+\s+(?:pending|unsynced)\b/i.test(
        message
      );
      return {
        title: 'Central Office could not be reached',
        message,
        supportRef: undefined,
        issue: alreadyMentionsCount
          ? undefined
          : cleanDetailIssue(pendingDetail, message),
        unavailable: false,
      };
    }

    if (!pendingDetail && !rawMsg.includes('pending offline operation')) {
      return {
        title: 'Reset blocked by safety check',
        message: sanitizeResetCopy(
          formatFriendlyApiErrorMessage(
            api,
            'Terminal reset was blocked by a safety check. Verify terminal status before retrying.'
          )
        ),
        supportRef: undefined,
        issue: undefined,
        unavailable: false,
      };
    }

    const message = sanitizeResetCopy(
      formatFriendlyApiErrorMessage(
        api,
        'Unsynced updates still remain on this terminal. Wait for sync to finish, then try resetting again.'
      )
    );
    const alreadyMentionsCount = /\b\d+\s+(?:pending|unsynced)\b/i.test(
      message
    );
    return {
      title: 'Pending updates must sync before resetting',
      message,
      supportRef: undefined,
      issue: alreadyMentionsCount
        ? undefined
        : cleanDetailIssue(pendingDetail, message),
      unavailable: false,
    };
  }

  return {
    title: 'Outcome uncertain. Verify terminal status before retrying.',
    message: formatFriendlyApiErrorMessage(
      api,
      'Unable to verify the branch terminal.'
    ),
    supportRef: getServerSupportTraceId(api),
    issue: undefined,
    unavailable: false,
  };
}

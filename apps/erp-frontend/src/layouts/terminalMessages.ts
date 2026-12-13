import { ApiClientError } from '../lib/api/client';
import type {
  LocalNodeResetResult,
  LocalNodeSyncNowResult,
} from '../types/api';
export function resetSummary(result: LocalNodeResetResult): string {
  const count = result.synced_operations_count;
  if (result.is_enrolled)
    return (
      result.message +
      (result.message.includes('ENROLLED_BRANCH_ID')
        ? ''
        : ' ENROLLED_BRANCH_ID keeps this terminal linked.') +
      (count ? ' Synced ' + count + ' operation(s).' : '')
    );
  return count
    ? 'Synced ' + count + ' operation(s) and unlinked terminal.'
    : 'Local branch data cleared and terminal unlinked.';
}
export function resetFailure(error: Error | null) {
  const api = error instanceof ApiClientError ? error : null;
  const issue = api?.details.find(
    (detail) => detail.field === 'pending_outbox_count'
  )?.issue;
  let title = 'Outcome uncertain. Verify terminal status before retrying.';
  if (api?.status === 404) title = 'Unavailable on Cloud';
  if (api?.status === 403)
    title =
      api.code === 'FORBIDDEN_BRANCH'
        ? 'Branch access denied'
        : 'Admin access required';
  if (api?.status === 409) title = 'Pending operations block reset';
  return {
    title,
    issue,
    unavailable: api?.status === 403 || api?.status === 404,
  };
}

export function syncNotice(result: LocalNodeSyncNowResult): {
  level: 'success' | 'warning';
  message: string;
} {
  if (result.conflict_halted)
    return {
      level: 'warning',
      message:
        'Sync halted on conflict; resolve head-of-line operation from Cloud Sync Admin.',
    };
  if (result.had_transient_failure)
    return {
      level: 'warning',
      message: 'Cloud temporarily unreachable; pending items remain queued.',
    };
  return {
    level: 'success',
    message:
      'Synced ' +
      result.synced_operations_count +
      ' operation(s); ' +
      result.pending_outbox_count +
      ' pending.',
  };
}

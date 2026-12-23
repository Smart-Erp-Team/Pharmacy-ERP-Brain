import {
  formatApiErrorMessage,
  formatApiErrorText,
  getServerSupportTraceId,
} from '../lib/api/errorFormatting';
import { ApiClientError } from '../lib/api/client';
import type { LocalNodeResetResult } from '../types/api';
export function resetSummary(result: LocalNodeResetResult): string {
  const count = result.synced_operations_count;
  if (result.is_enrolled)
    return (
      result.message +
      (result.message.includes('ENROLLED_BRANCH_ID')
        ? ''
        : ' This terminal remains linked to its configured branch.') +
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
  if (api?.status === 409) title = 'Pending updates must sync before resetting';
  return {
    title,
    message: api
      ? formatApiErrorMessage(api, 'Unable to verify the local node.')
      : error?.message,
    supportRef: getServerSupportTraceId(api),
    issue: issue ? formatApiErrorText(issue, '') : undefined,
    unavailable: api?.status === 403 || api?.status === 404,
  };
}

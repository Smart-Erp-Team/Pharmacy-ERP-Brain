import { Link } from 'react-router-dom';
import { Alert, type AlertVariant } from '../../../components/ui/Alert';
import {
  formatBrainActionResultMessage,
  type BrainErrorFeedback,
} from '../../../lib/api/brainErrorFormatting';
import type { BrainActionResult } from '../../../lib/api/brainSchemas';

export interface ProposalOutcomeBannerProps {
  readonly actionResult?: BrainActionResult | null;
  readonly errorFeedback?: BrainErrorFeedback | null;
  readonly rejectedDone?: boolean;
  readonly isRefreshingHash?: boolean;
  readonly isPendingExpired?: boolean;
  readonly hasBranchAccess?: boolean;
  readonly isUnsupportedTool?: boolean;
  readonly reorderLevelsHref?: string | null;
}

const WARNING_ISSUES = new Set([
  'HASH_MISMATCH',
  'PROPOSAL_EXPIRED',
  'EXECUTION_IN_PROGRESS',
  'ALREADY_DECIDED',
]);

function isTransientUncertainError(feedback: BrainErrorFeedback): boolean {
  return (
    feedback.issueCode === 'EXECUTION_IN_PROGRESS' ||
    /unavailable|timed out|unreachable|AI service error/i.test(feedback.title)
  );
}

function getErrorVariant(feedback: BrainErrorFeedback): AlertVariant {
  if (feedback.issueCode && WARNING_ISSUES.has(feedback.issueCode)) {
    return 'warning';
  }
  return /unavailable|timed out|unreachable/i.test(feedback.title)
    ? 'warning'
    : 'danger';
}

function ReorderLevelsLink({ href }: { readonly href: string }) {
  return (
    <div className="mt-1.5">
      <Link
        to={href}
        className="text-primary hover:text-primary-hover text-body-sm font-semibold underline underline-offset-2"
      >
        Open Reorder Levels →
      </Link>
    </div>
  );
}

/**
 * Inline status & recovery alert banner for `ReorderProposalModal` covering
 * `ActionResult` (`succeeded`, `uncertain`, `failed`), `409`/`503` conflict
 * states, branch access revocation, and unsupported non-live tools.
 */
export function ProposalOutcomeBanner({
  actionResult,
  errorFeedback,
  rejectedDone = false,
  isRefreshingHash = false,
  isPendingExpired = false,
  hasBranchAccess = true,
  isUnsupportedTool = false,
  reorderLevelsHref,
}: ProposalOutcomeBannerProps) {
  if (!hasBranchAccess) {
    return (
      <Alert variant="warning" title="Branch access restricted">
        You do not have permission to update reorder rules for this branch.
      </Alert>
    );
  }
  if (isUnsupportedTool) {
    return (
      <Alert variant="info" title="Action not supported yet">
        Only reorder level updates can be approved directly from AI right now.
      </Alert>
    );
  }
  if (rejectedDone) {
    return (
      <Alert variant="info" title="Suggestion rejected">
        This AI suggestion was rejected and no changes were made in ERP.
      </Alert>
    );
  }
  if (actionResult) {
    if (actionResult.outcome === 'succeeded') {
      return (
        <Alert variant="success" title="Reorder rule updated">
          {formatBrainActionResultMessage(actionResult)}
        </Alert>
      );
    }
    const isUncertain = actionResult.outcome === 'uncertain';
    return (
      <Alert
        variant={isUncertain ? 'warning' : 'danger'}
        title={isUncertain ? 'Update status uncertain' : 'Update failed'}
      >
        <p>{formatBrainActionResultMessage(actionResult)}</p>
        {reorderLevelsHref ? (
          <ReorderLevelsLink href={reorderLevelsHref} />
        ) : null}
      </Alert>
    );
  }
  if (errorFeedback) {
    return (
      <Alert
        variant={getErrorVariant(errorFeedback)}
        title={errorFeedback.title}
        supportRef={errorFeedback.supportRef}
      >
        <p>{errorFeedback.message}</p>
        {isRefreshingHash ? (
          <p className="text-text-muted mt-1">
            Refreshing latest suggestion values...
          </p>
        ) : null}
        {reorderLevelsHref && isTransientUncertainError(errorFeedback) ? (
          <ReorderLevelsLink href={reorderLevelsHref} />
        ) : null}
      </Alert>
    );
  }
  if (isPendingExpired) {
    return (
      <Alert variant="warning" title="Suggestion expired">
        This pending suggestion has expired. Check for a newer AI suggestion.
      </Alert>
    );
  }
  return null;
}

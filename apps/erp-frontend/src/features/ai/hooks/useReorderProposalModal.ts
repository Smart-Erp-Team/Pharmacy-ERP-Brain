import { useEffect, useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import {
  formatBrainError,
  type BrainErrorFeedback,
} from '../../../lib/api/brainErrorFormatting';
import type {
  BrainActionProposal,
  BrainActionResult,
  BrainApprovalRequest,
  BrainRecommendation,
  BrainRejectionReasonCode,
} from '../../../lib/api/brainSchemas';
import {
  useProductLookupQuery,
  useReorderRuleLookupQuery,
} from '../../../lib/api/catalogLookup';
import {
  findCachedProposalForRecommendation,
  useBrainAccess,
  useCreateProposalMutation,
  useDecideProposalMutation,
  useRefreshBrainProposal,
} from '../../../lib/api/useBrain';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import {
  BRAIN_REJECTION_REASON_OPTIONS,
  formatRelativeExpiry,
  getBrainProposalStatusMeta,
} from '../../../lib/formatters/brainLabels';
import { toast } from '../../../lib/toast';
import type { Product } from '../../../types/api';
import { useBranchQuery } from '../../branches';

export interface UseReorderProposalModalParams {
  readonly open: boolean;
  readonly proposal?: BrainActionProposal | null;
  readonly recommendation?: BrainRecommendation | null;
  readonly product?: Product | null;
  readonly branchLabel?: string | null;
  readonly productsPath?: string;
  readonly onApproved?: () => void;
}

interface ModalTransientState {
  readonly targetKey: string | null;
  readonly createdProposal: BrainActionProposal | null;
  readonly refreshedProposal: BrainActionProposal | null;
  readonly actionResult: BrainActionResult | null;
  readonly errorFeedback: BrainErrorFeedback | null;
  readonly rejectedDone: boolean;
  readonly definitiveFailureObserved: boolean;
  readonly isTerminalConflict: boolean;
  readonly isRefreshingHash: boolean;
  readonly rejectReason: '' | BrainRejectionReasonCode;
  readonly activeDecision: 'approved' | 'rejected' | null;
}

const EMPTY_TRANSIENT: ModalTransientState = {
  targetKey: null,
  createdProposal: null,
  refreshedProposal: null,
  actionResult: null,
  errorFeedback: null,
  rejectedDone: false,
  definitiveFailureObserved: false,
  isTerminalConflict: false,
  isRefreshingHash: false,
  rejectReason: '',
  activeDecision: null,
};

function parseRejectionReasonValue(
  value: string
): '' | BrainRejectionReasonCode {
  return (
    BRAIN_REJECTION_REASON_OPTIONS.find((option) => option.value === value)
      ?.value ?? ''
  );
}

export function useReorderProposalModal({
  open,
  proposal,
  recommendation,
  product,
  branchLabel,
  productsPath,
  onApproved,
}: UseReorderProposalModalParams) {
  const queryClient = useQueryClient();
  const access = useBrainAccess();
  const createProposalMutation = useCreateProposalMutation();
  const decideMutation = useDecideProposalMutation();
  const refreshProposal = useRefreshBrainProposal();

  const [openedAtMs, setOpenedAtMs] = useState(0);
  const [transient, setTransient] =
    useState<ModalTransientState>(EMPTY_TRANSIENT);

  const submitLockRef = useRef(false);
  const activeTargetRef = useRef<string | null>(null);
  const requestedRecIdRef = useRef<string | null>(null);
  const { mutate: createProposalMutate } = createProposalMutation;

  const targetRecId =
    open && !proposal && recommendation ? recommendation.id : null;
  const targetKey = open ? (proposal?.id ?? recommendation?.id ?? null) : null;

  const cachedProposal =
    targetRecId && recommendation?.recommendation_type === 'upsert_reorder_rule'
      ? findCachedProposalForRecommendation(queryClient, targetRecId)
      : null;

  const currentTransient =
    open && transient.targetKey === targetKey ? transient : EMPTY_TRANSIENT;

  function patchTransient(patch: Partial<ModalTransientState>): void {
    setTransient((prev) => {
      const base = prev.targetKey === targetKey ? prev : EMPTY_TRANSIENT;
      return { ...base, ...patch, targetKey };
    });
  }

  useEffect(() => {
    let cancelled = false;

    if (!open) {
      activeTargetRef.current = null;
      requestedRecIdRef.current = null;
      submitLockRef.current = false;
      queueMicrotask(() => {
        if (!cancelled) {
          setTransient(EMPTY_TRANSIENT);
        }
      });
      return () => {
        cancelled = true;
      };
    }

    queueMicrotask(() => {
      if (!cancelled) {
        setOpenedAtMs(Date.now());
      }
    });

    if (activeTargetRef.current !== targetKey) {
      activeTargetRef.current = targetKey;
      requestedRecIdRef.current = null;
      submitLockRef.current = false;
    }

    if (
      !targetRecId ||
      !recommendation ||
      recommendation.recommendation_type !== 'upsert_reorder_rule'
    ) {
      return () => {
        cancelled = true;
      };
    }

    const existing = findCachedProposalForRecommendation(
      queryClient,
      targetRecId
    );
    if (existing) {
      return () => {
        cancelled = true;
      };
    }

    if (requestedRecIdRef.current === targetRecId) {
      return () => {
        cancelled = true;
      };
    }

    requestedRecIdRef.current = targetRecId;
    createProposalMutate(targetRecId, {
      onSuccess: (created) => {
        if (activeTargetRef.current === targetRecId) {
          setTransient((prev) => {
            const base =
              prev.targetKey === targetRecId ? prev : EMPTY_TRANSIENT;
            return {
              ...base,
              targetKey: targetRecId,
              createdProposal: created,
            };
          });
        }
      },
      onError: (err) => {
        if (activeTargetRef.current === targetRecId) {
          setTransient((prev) => {
            const base =
              prev.targetKey === targetRecId ? prev : EMPTY_TRANSIENT;
            return {
              ...base,
              targetKey: targetRecId,
              errorFeedback: formatBrainError(err, {
                context: 'create_proposal',
              }),
            };
          });
        }
      },
    });

    return () => {
      cancelled = true;
    };
  }, [
    open,
    targetKey,
    targetRecId,
    recommendation,
    queryClient,
    createProposalMutate,
  ]);

  const activeProposal =
    currentTransient.refreshedProposal ??
    proposal ??
    currentTransient.createdProposal ??
    cachedProposal;

  const reorderArgs =
    activeProposal?.tool_name === 'upsert_reorder_rule'
      ? activeProposal.arguments
      : null;

  const branchId = reorderArgs?.branch_id ?? recommendation?.branch_id;
  const productId = reorderArgs?.product_id ?? recommendation?.product_id;

  const productQuery = useProductLookupQuery(productId, {
    enabled: open && !product && Boolean(productId),
  });
  const resolvedProduct = product ?? productQuery.data ?? null;

  const branchQuery = useBranchQuery(branchId, {
    enabled: open && !branchLabel && Boolean(branchId),
  });
  const resolvedBranchLabel =
    branchLabel?.trim() ||
    (branchQuery.data
      ? formatBranchLabel(branchQuery.data, 'Selected branch')
      : undefined);

  const reorderRuleQuery = useReorderRuleLookupQuery(branchId, productId, {
    enabled: open && Boolean(branchId && productId),
  });

  const isUnsupportedTool =
    (activeProposal !== null &&
      activeProposal.tool_name !== 'upsert_reorder_rule') ||
    (activeProposal === null &&
      recommendation !== null &&
      recommendation !== undefined &&
      recommendation.recommendation_type !== 'upsert_reorder_rule');

  const isPendingExpired =
    activeProposal?.status === 'pending' &&
    openedAtMs > 0 &&
    Date.parse(activeProposal.expires_at) <= openedAtMs;

  const hasBranchAccess = !branchId || access.canAccessBranch(branchId);

  const isBusy =
    createProposalMutation.isPending ||
    decideMutation.isPending ||
    currentTransient.isRefreshingHash;

  const isDecidedSuccess =
    currentTransient.actionResult?.outcome === 'succeeded' ||
    currentTransient.rejectedDone;

  const canApprove =
    Boolean(activeProposal) &&
    !isUnsupportedTool &&
    hasBranchAccess &&
    access.canApproveProposals &&
    !isDecidedSuccess &&
    !currentTransient.isTerminalConflict &&
    !currentTransient.isRefreshingHash &&
    ((activeProposal?.status === 'pending' && !isPendingExpired) ||
      (activeProposal?.status === 'failed' &&
        !currentTransient.definitiveFailureObserved));

  const canReject =
    Boolean(activeProposal) &&
    !isUnsupportedTool &&
    hasBranchAccess &&
    access.canApproveProposals &&
    !isDecidedSuccess &&
    !currentTransient.isTerminalConflict &&
    !currentTransient.isRefreshingHash &&
    activeProposal?.status === 'pending' &&
    !isPendingExpired;

  const reorderLevelsHref = (() => {
    if (!productsPath || !productId) {
      return null;
    }
    const params = new URLSearchParams({ productId, tab: 'reorder' });
    if (branchId) {
      params.set('branchId', branchId);
    }
    return `${productsPath}?${params.toString()}`;
  })();

  const statusMeta = activeProposal
    ? getBrainProposalStatusMeta(activeProposal.status)
    : null;
  const expiry =
    activeProposal && openedAtMs > 0
      ? formatRelativeExpiry(activeProposal.expires_at, openedAtMs)
      : null;
  const approveLabel =
    activeProposal?.status === 'failed'
      ? 'Verify & Retry Failed Update'
      : 'Approve & Update ERP';
  const contextParts = [resolvedProduct?.name, resolvedBranchLabel].filter(
    (part): part is string => Boolean(part && part.trim())
  );
  const contextLine =
    contextParts.length > 0 ? contextParts.join(' · ') : 'Reorder level update';

  async function handleDecisionConflict(
    current: BrainActionProposal,
    feedback: BrainErrorFeedback
  ): Promise<void> {
    if (feedback.issueCode === 'HASH_MISMATCH') {
      patchTransient({ isRefreshingHash: true });
      try {
        const latest = await refreshProposal(current.id);
        if (activeTargetRef.current === targetKey) {
          patchTransient({
            refreshedProposal: latest,
            isRefreshingHash: false,
          });
        }
      } catch (refreshError: unknown) {
        if (activeTargetRef.current === targetKey) {
          patchTransient({
            errorFeedback: formatBrainError(refreshError, {
              context: 'general',
            }),
            isRefreshingHash: false,
          });
        }
      }
      return;
    }

    if (feedback.issueCode === 'PROPOSAL_EXPIRED') {
      patchTransient({ refreshedProposal: { ...current, status: 'expired' } });
      return;
    }

    if (feedback.issueCode === 'EXECUTION_IN_PROGRESS') {
      patchTransient({
        refreshedProposal: { ...current, status: 'executing' },
      });
      return;
    }

    if (feedback.issueCode === 'ALREADY_DECIDED') {
      patchTransient({ isTerminalConflict: true });
    }
  }

  async function handleApprove(): Promise<void> {
    if (submitLockRef.current || !activeProposal || !canApprove) {
      return;
    }
    submitLockRef.current = true;
    patchTransient({
      activeDecision: 'approved',
      errorFeedback: null,
      actionResult: null,
    });

    try {
      const payload: BrainApprovalRequest = {
        decision: 'approved',
        seen_arguments_sha256: activeProposal.arguments_sha256,
      };
      const result = await decideMutation.mutateAsync({
        proposalId: activeProposal.id,
        payload,
        branchId,
        productId,
      });

      if (activeTargetRef.current !== targetKey) {
        return;
      }

      if (result) {
        if (result.outcome === 'succeeded') {
          patchTransient({
            actionResult: result,
            refreshedProposal: { ...activeProposal, status: 'succeeded' },
          });
          toast.success('Reorder rule updated in ERP.');
          onApproved?.();
        } else if (result.outcome === 'uncertain') {
          patchTransient({
            actionResult: result,
            refreshedProposal: { ...activeProposal, status: 'failed' },
          });
          onApproved?.();
        } else {
          patchTransient({
            actionResult: result,
            definitiveFailureObserved: true,
            refreshedProposal: { ...activeProposal, status: 'failed' },
          });
        }
      }
    } catch (error: unknown) {
      if (activeTargetRef.current !== targetKey) {
        return;
      }
      const feedback = formatBrainError(error, { context: 'approve' });
      patchTransient({ errorFeedback: feedback });
      await handleDecisionConflict(activeProposal, feedback);
    } finally {
      submitLockRef.current = false;
      patchTransient({ activeDecision: null });
    }
  }

  async function handleReject(): Promise<void> {
    if (submitLockRef.current || !activeProposal || !canReject) {
      return;
    }
    submitLockRef.current = true;
    patchTransient({
      activeDecision: 'rejected',
      errorFeedback: null,
      actionResult: null,
    });

    try {
      const payload: BrainApprovalRequest = currentTransient.rejectReason
        ? {
            decision: 'rejected',
            seen_arguments_sha256: activeProposal.arguments_sha256,
            reason_code: currentTransient.rejectReason,
          }
        : {
            decision: 'rejected',
            seen_arguments_sha256: activeProposal.arguments_sha256,
          };

      await decideMutation.mutateAsync({
        proposalId: activeProposal.id,
        payload,
        branchId,
        productId,
      });

      if (activeTargetRef.current !== targetKey) {
        return;
      }

      patchTransient({
        rejectedDone: true,
        refreshedProposal: { ...activeProposal, status: 'rejected' },
      });
      toast.info('AI suggestion rejected.');
    } catch (error: unknown) {
      if (activeTargetRef.current !== targetKey) {
        return;
      }
      const feedback = formatBrainError(error, { context: 'reject' });
      patchTransient({ errorFeedback: feedback });
      await handleDecisionConflict(activeProposal, feedback);
    } finally {
      submitLockRef.current = false;
      patchTransient({ activeDecision: null });
    }
  }

  return {
    activeProposal,
    reorderArgs,
    resolvedProduct,
    contextLine,
    statusMeta,
    expiry,
    approveLabel,
    reorderRuleQuery,
    actionResult: currentTransient.actionResult,
    errorFeedback: currentTransient.errorFeedback,
    rejectedDone: currentTransient.rejectedDone,
    isRefreshingHash: currentTransient.isRefreshingHash,
    isUnsupportedTool,
    isPendingExpired,
    hasBranchAccess,
    isBusy,
    isCreatingProposal: createProposalMutation.isPending,
    isApproving:
      decideMutation.isPending &&
      currentTransient.activeDecision === 'approved',
    isRejecting:
      decideMutation.isPending &&
      currentTransient.activeDecision === 'rejected',
    canApprove,
    canReject,
    rejectReason: currentTransient.rejectReason,
    onRejectReasonChange: (value: string) =>
      patchTransient({ rejectReason: parseRejectionReasonValue(value) }),
    reorderLevelsHref,
    handleApprove,
    handleReject,
  };
}

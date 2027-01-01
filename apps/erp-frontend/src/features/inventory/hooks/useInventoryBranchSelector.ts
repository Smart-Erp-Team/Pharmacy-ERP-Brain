import { useMemo } from 'react';
import type { BadgeVariant } from '../../../components/ui/Badge';
import { useAuth } from '../../../hooks/useAuth';
import {
  queryErrorFeedback,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import { useCapabilitiesQuery } from '../../../lib/auth/capabilities';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import { useDashboardOverviewQuery } from '../../../lib/dashboardCache';
import type {
  BatchQualityStatus,
  LocationType,
  RuntimeMode,
} from '../../../types/api';
import { useAllBranchesQuery, type Branch } from '../../branches';

export interface InventoryBranchOption {
  value: string;
  label: string;
}

export interface UseInventoryBranchStateResult {
  branches: readonly Branch[];
  branchOptions: readonly InventoryBranchOption[];
  branchId: string;
  branchName: string;
  isBranchesLoading: boolean;
  isRetryingBranches: boolean;
  branchesError: string | null;
  branchesErrorFeedback: ErrorFeedback | null;
  branchesSupportRef?: string;
  onSelectBranch: (nextBranchId: string) => void;
  onRetryBranches: () => void;
  canReadBalances: boolean;
  canReadLedger: boolean;
  canWriteLocations: boolean;
  canWriteAdjustments: boolean;
  isAdmin: boolean;
  runtime: RuntimeMode | null;
}

export const LOCATION_TYPE_BADGE_VARIANT: Record<LocationType, BadgeVariant> = {
  SELLABLE: 'success',
  QUARANTINE: 'warning',
  DAMAGED: 'danger',
  SCRAP: 'danger',
};

export const BATCH_QUALITY_BADGE_VARIANT: Record<
  BatchQualityStatus,
  BadgeVariant
> = {
  AVAILABLE: 'success',
  QUARANTINED: 'warning',
  EXPIRED: 'danger',
  RECALLED: 'danger',
};

export function useInventoryBranchState(): UseInventoryBranchStateResult {
  const {
    activeBranchId,
    branchScope,
    branchIds,
    runtime,
    hasRole,
    hasAnyRole,
    can,
    canAccessBranch,
    setActiveBranch,
  } = useAuth();

  const isAdmin = hasRole('Admin');
  const branchesQuery = useAllBranchesQuery({ include_inactive: false });

  const branches = useMemo<readonly Branch[]>(() => {
    return (branchesQuery.data ?? []).filter(
      (branch) => branch.is_active && canAccessBranch(branch.branch_id)
    );
  }, [branchesQuery.data, canAccessBranch]);

  const branchOptions = useMemo<readonly InventoryBranchOption[]>(() => {
    if (branches.length > 0) {
      return branches.map((branch) => ({
        value: branch.branch_id,
        label: `${branch.name} (${branch.branch_code})`,
      }));
    }

    const candidateIds: string[] = [];
    if (branchScope === 'ASSIGNED' || !isAdmin) {
      for (const id of branchIds) {
        const trimmed = id.trim();
        if (
          trimmed &&
          canAccessBranch(trimmed) &&
          !candidateIds.includes(trimmed)
        ) {
          candidateIds.push(trimmed);
        }
      }
    }

    if (
      activeBranchId &&
      canAccessBranch(activeBranchId) &&
      !candidateIds.includes(activeBranchId)
    ) {
      candidateIds.unshift(activeBranchId);
    }

    return candidateIds.map((id) => ({
      value: id,
      label: formatFallbackEntityLabel('branch', id).label,
    }));
  }, [
    branches,
    branchScope,
    isAdmin,
    branchIds,
    activeBranchId,
    canAccessBranch,
  ]);

  const branchId = useMemo(() => {
    const allowedSet = new Set(branchOptions.map((option) => option.value));
    if (activeBranchId && allowedSet.has(activeBranchId)) {
      return activeBranchId;
    }
    return branchOptions[0]?.value ?? '';
  }, [branchOptions, activeBranchId]);

  const branchName = useMemo(() => {
    if (!branchId) return 'Unavailable';
    const matchedBranch = branches.find((item) => item.branch_id === branchId);
    if (matchedBranch) {
      return `${matchedBranch.name} (${matchedBranch.branch_code})`;
    }
    const matchedOption = branchOptions.find((item) => item.value === branchId);
    return (
      matchedOption?.label ??
      formatFallbackEntityLabel('branch', branchId).label
    );
  }, [branchId, branches, branchOptions]);

  const onSelectBranch = (nextBranchId: string) => {
    const trimmed = nextBranchId.trim();
    if (!trimmed || !canAccessBranch(trimmed)) return;
    setActiveBranch(trimmed);
  };

  const onRetryBranches = () => {
    void branchesQuery.refetch();
  };

  const branchesErrorFeedback = branchesQuery.isError
    ? queryErrorFeedback(branchesQuery.error, {
        fallbackTitle: 'Could not load branches',
        fallbackMessage: 'Unable to load branches.',
      })
    : null;

  return {
    branches,
    branchOptions,
    branchId,
    branchName,
    isBranchesLoading: branchesQuery.isLoading,
    isRetryingBranches: branchesQuery.isFetching,
    branchesError: branchesErrorFeedback?.message ?? null,
    branchesErrorFeedback,
    branchesSupportRef: branchesErrorFeedback?.supportRef,
    onSelectBranch,
    onRetryBranches,
    canReadBalances: can('inventory:read'),
    canReadLedger: hasAnyRole(['Admin', 'Pharmacist']) && can('inventory:read'),
    canWriteLocations:
      hasAnyRole(['Admin', 'Pharmacist']) &&
      can('inventory:write') &&
      runtime === 'Cloud',
    canWriteAdjustments:
      hasAnyRole(['Admin', 'Pharmacist']) &&
      can('inventory:write') &&
      runtime === 'BranchLocal',
    isAdmin,
    runtime,
  };
}

// Inventory is available on Stage 1. The dashboard and stock-status filters require Stage 2.
export function useBranchStockOverview(branchId: string, enabled = true) {
  const active = enabled && Boolean(branchId.trim());
  const capabilities = useCapabilitiesQuery({ enabled: active });
  const supported = (capabilities.data?.stage ?? 0) >= 2;
  const overview = useDashboardOverviewQuery(branchId, {
    enabled: active && supported,
  });
  const legacy = capabilities.data?.stage === 1;
  const error = capabilities.isError || (supported && overview.isError);
  return {
    supported,
    legacy,
    data: supported && !error ? overview.data : undefined,
    isLoading: capabilities.isLoading || (supported && overview.isLoading),
    isError: error,
    error: capabilities.error ?? (supported ? overview.error : null),
    retry: () => {
      if (capabilities.isError) void capabilities.refetch();
      else if (supported && overview.isError) void overview.refetch();
    },
  };
}

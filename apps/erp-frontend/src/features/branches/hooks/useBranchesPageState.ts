import { ApiClientError } from '../../../lib/api/client';
import {
  formatFriendlyApiErrorMessage,
  formatRuntimeModeMismatchMessage,
  getRuntimeModeMismatchKind,
  getServerSupportTraceId,
  isRetryableApiError,
  queryErrorFeedback,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import { useEffect, useMemo, useState } from 'react';
import { toast } from '../../../lib/toast';
import { useAuth } from '../../../hooks/useAuth';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import {
  DEFAULT_PAGE,
  DEFAULT_PAGE_SIZE,
  hasNextNumberedPage,
  MAX_PAGE_SIZE,
} from '../../../lib/api/pagination';
import type { Branch, EnrollmentToken } from '../../../types/api';
import type { BranchStatusFilter } from '../components/BranchesFilterBar';
import {
  useBranchesQuery,
  useCreateEnrollmentTokenMutation,
  usePatchBranchMutation,
} from './useBranches';

export const BRANCHES_PAGE_SIZE = DEFAULT_PAGE_SIZE;

export function useBranchesPageState() {
  const {
    runtime,
    branchScope,
    branchIds,
    activeBranchId,
    setActiveBranch,
    hasRole,
    canAccessBranch,
  } = useAuth();
  const isAdmin = hasRole('Admin');
  const isCloud = runtime === 'Cloud';
  const canCreateBranch = isAdmin && branchScope === 'ALL' && isCloud;
  const canToggleBranchStatus = isAdmin && branchScope === 'ALL' && isCloud;
  const canEditBranch = (branchId: string): boolean =>
    isAdmin && isCloud && canAccessBranch(branchId);
  const canIssueEnrollmentToken = (branchId: string): boolean =>
    isAdmin && isCloud && canAccessBranch(branchId);

  const [searchTerm, setSearchTerm] = useState('');
  const [statusFilter, setStatusFilter] =
    useState<BranchStatusFilter>('active');
  const debouncedSearch = useDebouncedValue(
    searchTerm.trim(),
    DEFAULT_DEBOUNCE_DELAY_MS
  );
  const scopeKey = `${debouncedSearch}|${statusFilter}`;
  const [paging, setPaging] = useState<{ scope: string; page: number }>({
    scope: scopeKey,
    page: DEFAULT_PAGE,
  });
  const effectivePage = paging.scope === scopeKey ? paging.page : DEFAULT_PAGE;

  // Reset stored page whenever the filter scope changes so clearing back to a
  // prior filter never restores a stale page > 1 (without render-phase setState).
  useEffect(() => {
    return () => {
      setPaging((current) =>
        current.page === DEFAULT_PAGE
          ? current
          : { scope: '', page: DEFAULT_PAGE }
      );
    };
  }, [scopeKey]);
  const [formModalState, setFormModalState] = useState<{
    open: boolean;
    branch: Branch | null;
  }>({ open: false, branch: null });
  const [tokenModalState, setTokenModalState] = useState<{
    open: boolean;
    branch: Branch | null;
    tokenData: EnrollmentToken | null;
    isLoading: boolean;
    errorTitle?: string;
    errorMessage: string | null;
    isErrorRetryable?: boolean;
    supportRef?: string;
  }>({
    open: false,
    branch: null,
    tokenData: null,
    isLoading: false,
    errorMessage: null,
  });
  const [togglingBranchIds, setTogglingBranchIds] = useState<string[]>([]);
  const [pendingStatusChange, setPendingStatusChange] = useState<{
    branch: Branch;
    nextActive: boolean;
  } | null>(null);
  const [statusChangeError, setStatusChangeError] =
    useState<ErrorFeedback | null>(null);
  const [generatingTokenBranchId, setGeneratingTokenBranchId] = useState<
    string | null
  >(null);

  const isInactiveOnly = statusFilter === 'inactive';
  const branchesQuery = useBranchesQuery({
    page: isInactiveOnly ? DEFAULT_PAGE : effectivePage,
    page_size: isInactiveOnly ? MAX_PAGE_SIZE : BRANCHES_PAGE_SIZE,
    include_inactive: statusFilter !== 'active',
    ...(debouncedSearch.length > 0 ? { search: debouncedSearch } : {}),
  });
  const isUpdating = useDelayedLoading(branchesQuery.isPlaceholderData);
  const rawBranches = useMemo(
    () => branchesQuery.data?.items ?? [],
    [branchesQuery.data?.items]
  );
  const inactiveBranches = useMemo(
    () => (isInactiveOnly ? rawBranches.filter((b) => !b.is_active) : []),
    [isInactiveOnly, rawBranches]
  );
  const branches = useMemo(() => {
    if (!isInactiveOnly) return rawBranches;
    const start = (effectivePage - 1) * BRANCHES_PAGE_SIZE;
    return inactiveBranches.slice(start, start + BRANCHES_PAGE_SIZE);
  }, [effectivePage, inactiveBranches, isInactiveOnly, rawBranches]);
  const totalCount = isInactiveOnly
    ? inactiveBranches.length
    : (branchesQuery.data?.total_count ?? 0);
  const pageSize = isInactiveOnly
    ? BRANCHES_PAGE_SIZE
    : (branchesQuery.data?.page_size ?? BRANCHES_PAGE_SIZE);
  const hasNextPage = isInactiveOnly
    ? effectivePage * BRANCHES_PAGE_SIZE < inactiveBranches.length
    : hasNextNumberedPage(branchesQuery.data);

  useEffect(() => {
    if (
      branchesQuery.isSuccess &&
      !branchesQuery.isPlaceholderData &&
      effectivePage > DEFAULT_PAGE &&
      branches.length === 0 &&
      totalCount > 0
    ) {
      const clampedPage = Math.max(
        DEFAULT_PAGE,
        Math.ceil(totalCount / Math.max(1, pageSize))
      );
      if (clampedPage < effectivePage) {
        const timer = window.setTimeout(
          () => setPaging({ scope: scopeKey, page: clampedPage }),
          0
        );
        return () => window.clearTimeout(timer);
      }
    }
  }, [
    branches.length,
    branchesQuery.isPlaceholderData,
    branchesQuery.isSuccess,
    effectivePage,
    pageSize,
    scopeKey,
    totalCount,
  ]);
  const queryError = branchesQuery.isError
    ? queryErrorFeedback(branchesQuery.error, {
        fallbackTitle: 'Could not load branches',
        fallbackMessage: 'Unable to load branches.',
      })
    : null;
  const queryErrorMessage = queryError?.message ?? null;
  const accessNotice =
    runtime !== 'Cloud'
      ? {
          title: 'Read-only mode',
          body: 'Branch changes and device activation codes require Central Office.',
        }
      : !isAdmin
        ? {
            title: 'Read-only access',
            body: 'Only administrators can create, edit, or issue device activation codes for branches.',
          }
        : branchScope === 'ASSIGNED'
          ? {
              title: 'Assigned branch scope',
              body: 'You can edit and issue device activation codes for your assigned branches. Creating branches or changing branch active status requires organization-wide (All branches) access.',
            }
          : null;
  const patchBranchMutation = usePatchBranchMutation();
  const enrollmentTokenMutation = useCreateEnrollmentTokenMutation();

  const handleSearchChange = (nextSearch: string) => {
    setSearchTerm(nextSearch);
  };

  const handleStatusChange = (nextValue: BranchStatusFilter) => {
    setStatusFilter(nextValue);
    setPaging({
      scope: `${debouncedSearch}|${nextValue}`,
      page: DEFAULT_PAGE,
    });
  };

  const resetFilters = () => {
    setSearchTerm('');
    setStatusFilter('active');
    setPaging({
      scope: '|active',
      page: DEFAULT_PAGE,
    });
  };

  const handlePageChange = (nextPage: number) => {
    if (nextPage < DEFAULT_PAGE) {
      return;
    }
    setPaging({ scope: scopeKey, page: nextPage });
  };

  const requestStatusChange = (branch: Branch, nextActive: boolean) => {
    if (
      !canToggleBranchStatus ||
      togglingBranchIds.includes(branch.branch_id)
    ) {
      return;
    }
    setStatusChangeError(null);
    setPendingStatusChange({ branch, nextActive });
  };

  const cancelStatusChange = () => {
    if (
      pendingStatusChange &&
      togglingBranchIds.includes(pendingStatusChange.branch.branch_id)
    ) {
      return;
    }
    setPendingStatusChange(null);
    setStatusChangeError(null);
  };

  const confirmStatusChange = async () => {
    if (!pendingStatusChange) return;
    const { branch, nextActive } = pendingStatusChange;
    if (
      !canToggleBranchStatus ||
      togglingBranchIds.includes(branch.branch_id)
    ) {
      return;
    }
    setStatusChangeError(null);
    setTogglingBranchIds((prev) => [...prev, branch.branch_id]);
    try {
      await patchBranchMutation.mutateAsync({
        branchId: branch.branch_id,
        payload: { is_active: nextActive },
      });
      if (!nextActive && activeBranchId === branch.branch_id) {
        setActiveBranch(null);
      }
      toast.success(
        `${branch.name} marked ${nextActive ? 'active' : 'inactive'}`
      );
      setPendingStatusChange(null);
    } catch (error: unknown) {
      const message =
        error instanceof ApiClientError && error.code === 'FORBIDDEN_BRANCH'
          ? 'You do not have access to update this branch.'
          : formatFriendlyApiErrorMessage(
              error,
              'Unable to update branch status.'
            );
      setStatusChangeError({
        title: nextActive
          ? 'Could not restore branch'
          : 'Could not deactivate branch',
        message,
        supportRef: getServerSupportTraceId(error),
      });
    } finally {
      setTogglingBranchIds((prev) =>
        prev.filter((id) => id !== branch.branch_id)
      );
    }
  };

  const requestEnrollmentToken = async (branch: Branch) => {
    if (
      !canIssueEnrollmentToken(branch.branch_id) ||
      generatingTokenBranchId === branch.branch_id
    ) {
      return;
    }
    const pending = {
      open: true,
      branch,
      tokenData: null,
      isLoading: true,
      errorMessage: null,
    };
    setGeneratingTokenBranchId(branch.branch_id);
    setTokenModalState(pending);
    try {
      const tokenData = await enrollmentTokenMutation.mutateAsync({
        branchId: branch.branch_id,
      });
      setTokenModalState((current) =>
        current === pending
          ? { ...pending, isLoading: false, tokenData }
          : current
      );
    } catch (error: unknown) {
      const runtimeMismatch = getRuntimeModeMismatchKind(error);
      let errorTitle = 'Could not generate activation code';
      let message: string;
      if (runtimeMismatch) {
        errorTitle = 'Central Office required';
        message = formatRuntimeModeMismatchMessage(runtimeMismatch);
      } else if (
        error instanceof ApiClientError &&
        (error.status === 404 || error.code === 'NOT_FOUND')
      ) {
        errorTitle = 'Branch unavailable';
        message =
          'Activation codes can only be issued for an active branch. Verify that this branch is active and refresh the list.';
      } else if (
        error instanceof ApiClientError &&
        error.code === 'FORBIDDEN_BRANCH'
      ) {
        errorTitle = 'Branch access restricted';
        message =
          'You do not have access to issue activation codes for this branch.';
      } else if (
        error instanceof ApiClientError &&
        (error.code === 'FORBIDDEN' || error.status === 403)
      ) {
        errorTitle = 'Access denied';
        message = 'Only administrators can generate device activation codes.';
      } else {
        message = formatFriendlyApiErrorMessage(
          error,
          'Unable to generate device activation code.'
        );
      }
      setTokenModalState((current) =>
        current === pending
          ? {
              ...pending,
              isLoading: false,
              errorTitle,
              errorMessage: message,
              isErrorRetryable: isRetryableApiError(error),
              supportRef: getServerSupportTraceId(error),
            }
          : current
      );
    } finally {
      setGeneratingTokenBranchId((current) =>
        current === branch.branch_id ? null : current
      );
    }
  };

  return {
    runtime,
    branchScope,
    branchIds,
    isAdmin,
    canCreateBranch,
    canToggleBranchStatus,
    canEditBranch,
    canIssueEnrollmentToken,
    searchTerm,
    statusFilter,
    page: effectivePage,
    pageSize,
    totalCount,
    hasNextPage,
    branches,
    branchesQuery,
    isUpdating,
    queryErrorTitle: queryError?.title,
    queryErrorMessage,
    querySupportRef: queryError?.supportRef,
    isQueryErrorRetryable: queryError?.isRetryable ?? true,
    accessNotice,
    formModalState,
    setFormModalState,
    tokenModalState,
    setTokenModalState,
    togglingBranchIds,
    pendingStatusChange,
    statusChangeError,
    generatingTokenBranchId,
    handleSearchChange,
    handleStatusChange,
    resetFilters,
    handlePageChange,
    requestStatusChange,
    confirmStatusChange,
    cancelStatusChange,
    requestEnrollmentToken,
  };
}

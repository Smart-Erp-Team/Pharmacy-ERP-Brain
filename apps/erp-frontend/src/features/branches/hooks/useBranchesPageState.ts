import { useState } from 'react';
import { toast } from 'react-toastify';
import { useAuth } from '../../../hooks/useAuth';
import { useDebouncedValue } from '../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { ApiClientError } from '../../../lib/api/client';
import { DEFAULT_PAGE, DEFAULT_PAGE_SIZE } from '../../../lib/api/pagination';
import type { Branch, EnrollmentToken } from '../../../types/api';
import type { BranchStatusFilter } from '../components/BranchesFilterBar';
import {
  useBranchesQuery,
  useCreateEnrollmentTokenMutation,
  usePatchBranchMutation,
} from './useBranches';

export const BRANCHES_PAGE_SIZE = DEFAULT_PAGE_SIZE;

export function useBranchesPageState() {
  const { runtime, branchScope, hasRole, canAccessBranch } = useAuth();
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
  const debouncedSearch = useDebouncedValue(searchTerm.trim());
  const scopeKey = `${debouncedSearch}|${statusFilter}`;
  const [paging, setPaging] = useState<{ scope: string; page: number }>({
    scope: scopeKey,
    page: DEFAULT_PAGE,
  });
  if (paging.scope !== scopeKey) {
    setPaging({ scope: scopeKey, page: DEFAULT_PAGE });
  }
  const effectivePage = paging.scope === scopeKey ? paging.page : DEFAULT_PAGE;
  const [formModalState, setFormModalState] = useState<{
    open: boolean;
    branch: Branch | null;
  }>({ open: false, branch: null });
  const [tokenModalState, setTokenModalState] = useState<{
    open: boolean;
    branch: Branch | null;
    tokenData: EnrollmentToken | null;
    errorMessage: string | null;
  }>({ open: false, branch: null, tokenData: null, errorMessage: null });
  const [togglingBranchId, setTogglingBranchId] = useState<string | null>(null);

  const branchesQuery = useBranchesQuery({
    page: effectivePage,
    page_size: BRANCHES_PAGE_SIZE,
    include_inactive: statusFilter === 'all',
    ...(debouncedSearch.length > 0 ? { search: debouncedSearch } : {}),
  });
  const isUpdating = useDelayedLoading(branchesQuery.isPlaceholderData);
  const queryErrorMessage = branchesQuery.isError
    ? branchesQuery.error instanceof ApiClientError
      ? branchesQuery.error.message
      : 'Unable to load branches.'
    : null;
  const accessNotice =
    runtime !== 'Cloud'
      ? {
          title: 'Read-only mode',
          body: 'Branch changes and enrollment tokens require the Cloud deployment.',
        }
      : !isAdmin
        ? {
            title: 'Read-only access',
            body: 'Only administrators can create, edit, or issue enrollment tokens for branches.',
          }
        : branchScope === 'ASSIGNED'
          ? {
              title: 'Assigned branch scope',
              body: 'You can edit and issue enrollment tokens for your assigned branches. Creating branches or changing branch active status requires organization-wide (ALL) access.',
            }
          : null;
  const patchBranchMutation = usePatchBranchMutation();
  const enrollmentTokenMutation = useCreateEnrollmentTokenMutation();

  const handleSearchChange = (nextSearch: string) => {
    setSearchTerm(nextSearch);
  };

  const handleStatusChange = (nextValue: string) => {
    const nextFilter: BranchStatusFilter =
      nextValue === 'all' ? 'all' : 'active';
    setStatusFilter(nextFilter);
    setPaging({
      scope: `${debouncedSearch}|${nextFilter}`,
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

  const handleToggleActive = async (branch: Branch, nextActive: boolean) => {
    if (!canToggleBranchStatus) {
      return;
    }
    setTogglingBranchId(branch.branch_id);
    try {
      await patchBranchMutation.mutateAsync({
        branchId: branch.branch_id,
        payload: { is_active: nextActive },
      });
      toast.success(
        `${branch.name} marked ${nextActive ? 'active' : 'inactive'}`
      );
    } catch (error: unknown) {
      toast.error(
        error instanceof ApiClientError
          ? error.message
          : 'Unable to update branch status.'
      );
    } finally {
      setTogglingBranchId(null);
    }
  };

  const requestEnrollmentToken = async (branch: Branch) => {
    if (!canIssueEnrollmentToken(branch.branch_id)) {
      return;
    }
    setTokenModalState({
      open: true,
      branch,
      tokenData: null,
      errorMessage: null,
    });
    try {
      const tokenData = await enrollmentTokenMutation.mutateAsync({
        branchId: branch.branch_id,
      });
      setTokenModalState({
        open: true,
        branch,
        tokenData,
        errorMessage: null,
      });
    } catch (error: unknown) {
      const message =
        error instanceof ApiClientError
          ? error.message
          : 'Unable to generate enrollment token.';
      setTokenModalState({
        open: true,
        branch,
        tokenData: null,
        errorMessage: message,
      });
      toast.error(message);
    }
  };

  return {
    runtime,
    branchScope,
    isAdmin,
    canCreateBranch,
    canToggleBranchStatus,
    canEditBranch,
    canIssueEnrollmentToken,
    searchTerm,
    statusFilter,
    page: effectivePage,
    branches: branchesQuery.data?.items ?? [],
    branchesQuery,
    isUpdating,
    queryErrorMessage,
    accessNotice,
    formModalState,
    setFormModalState,
    tokenModalState,
    setTokenModalState,
    togglingBranchId,
    isGeneratingToken: enrollmentTokenMutation.isPending,
    handleSearchChange,
    handleStatusChange,
    resetFilters,
    handlePageChange,
    handleToggleActive,
    requestEnrollmentToken,
  };
}

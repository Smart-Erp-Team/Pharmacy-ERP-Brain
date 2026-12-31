import { useCallback, useRef } from 'react';
import { useSearchParams } from 'react-router-dom';
import { usePosKeyShortcut } from './usePosKeyShortcut';
import { useQuickPosController } from './useQuickPosController';
import { useSalesOrdersQuery } from './useSalesOrders';

export interface UseQuickPosWorkspaceParams {
  userId: string;
  organizationId: string | null;
  branchId: string;
  isBranchActive: boolean;
}

export function useQuickPosWorkspace({
  userId,
  organizationId,
  branchId,
  isBranchActive,
}: UseQuickPosWorkspaceParams) {
  const [searchParams, setSearchParams] = useSearchParams();
  const searchInputRef = useRef<HTMLInputElement | null>(null);
  const resumeOrderId = searchParams.get('resume')?.trim() || null;

  const focusSearch = useCallback(() => {
    searchInputRef.current?.focus();
  }, []);

  const onResumeConsumed = useCallback(() => {
    setSearchParams(
      (prev) => {
        if (!prev.has('resume')) return prev;
        const next = new URLSearchParams(prev);
        next.delete('resume');
        return next;
      },
      { replace: true }
    );
  }, [setSearchParams]);

  const pos = useQuickPosController({
    userId,
    organizationId,
    branchId,
    isBranchActive,
    resumeOrderId,
    onResumeConsumed,
    focusSearch,
  });

  const heldCountQuery = useSalesOrdersQuery(
    {
      branch_id: branchId || undefined,
      status: 'DRAFT',
      page: 1,
      page_size: 1,
    },
    { enabled: Boolean(branchId) }
  );
  const heldCount = heldCountQuery.data?.total_count ?? 0;

  const canOpenPayment =
    isBranchActive &&
    !pos.isBusy &&
    pos.items.length > 0 &&
    !pos.previewTotals.hasUnavailablePrices &&
    (pos.previewTotals.grandTotal ?? 0) > 0 &&
    !pos.isPaymentOpen &&
    !pos.isHeldDrawerOpen &&
    !pos.isClearModalOpen;

  const { setIsPaymentOpen } = pos;
  const openPayment = useCallback(
    () => setIsPaymentOpen(true),
    [setIsPaymentOpen]
  );
  usePosKeyShortcut('F2', canOpenPayment, openPayment);

  return { pos, searchInputRef, heldCount, openPayment };
}

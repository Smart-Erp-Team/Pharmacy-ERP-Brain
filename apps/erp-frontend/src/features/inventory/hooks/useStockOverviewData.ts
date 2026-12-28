import { useMemo, useState } from 'react';
import { useAuth } from '../../../hooks/useAuth';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { hasNextNumberedPage } from '../../../lib/api/pagination';
import type { StockBalance } from '../../../types/api';
import { useBranchStockOverview } from './useInventoryBranchSelector';
import {
  useAllInventoryLocationsQuery,
  useInventoryBalancesQuery,
} from './useInventoryQueries';
import {
  isBatchExpired,
  STOCK_BALANCES_PAGE_SIZE,
} from './useStockBalancesState';

const ALERT_PAGE_SIZE = 5;

export function useStockOverviewData(branchId: string) {
  const { can, canAccessBranch } = useAuth();
  const canReadOverview =
    Boolean(branchId.trim()) &&
    can('inventory:read') &&
    canAccessBranch(branchId);

  const [page, setPage] = useState(1);
  const dashboard = useBranchStockOverview(branchId, canReadOverview);
  const balances = useInventoryBalancesQuery(
    {
      branch_id: branchId,
      page,
      page_size: STOCK_BALANCES_PAGE_SIZE,
    },
    { enabled: canReadOverview }
  );
  const locations = useAllInventoryLocationsQuery(
    {
      branch_id: branchId,
      include_inactive: true,
    },
    { enabled: canReadOverview }
  );
  const preview = { branch_id: branchId, page: 1, page_size: ALERT_PAGE_SIZE };
  const expired = useInventoryBalancesQuery(
    { ...preview, stock_status: 'EXPIRED' },
    { enabled: canReadOverview && dashboard.supported }
  );
  const near = useInventoryBalancesQuery(
    { ...preview, stock_status: 'NEAR_EXPIRY' },
    { enabled: canReadOverview && dashboard.supported }
  );

  const pageRows =
    balances.isError || balances.isPlaceholderData
      ? undefined
      : balances.data?.items;
  const businessDate = dashboard.data?.as_of_business_date;
  const expiredItems = expired.data?.items;
  const nearItems = near.data?.items;

  const flaggedRows = useMemo(() => {
    const map = new Map<string, { balance: StockBalance; reason: string }>();
    const addFlag = (balance: StockBalance, reason: string) => {
      if (balance.branch_id !== branchId || balance.on_hand_qty_base <= 0) {
        return;
      }
      const key = `${balance.location_id}|${balance.batch_id}`;
      const held =
        balance.quality_status === 'QUARANTINED' ||
        balance.quality_status === 'RECALLED';
      map.set(key, {
        balance,
        reason:
          held && balance.quality_status !== reason
            ? `${reason} · ${balance.quality_status}`
            : reason,
      });
    };

    for (const row of pageRows ?? []) {
      if (
        row.quality_status === 'QUARANTINED' ||
        row.quality_status === 'RECALLED'
      ) {
        addFlag(row, row.quality_status);
      }
      if (
        row.quality_status === 'EXPIRED' ||
        (dashboard.legacy && isBatchExpired(row))
      ) {
        addFlag(row, 'Expired');
      }
    }
    if (dashboard.supported) {
      for (const row of nearItems ?? []) addFlag(row, 'Expiring soon');
      for (const row of expiredItems ?? []) addFlag(row, 'Expired');
    }
    return [...map.values()];
  }, [
    branchId,
    dashboard.legacy,
    dashboard.supported,
    expiredItems,
    nearItems,
    pageRows,
  ]);

  const flaggedBatches = useMemo(() => {
    const ids = new Set<string>();
    for (const row of pageRows ?? []) {
      if (row.on_hand_qty_base <= 0) continue;
      if (
        row.quality_status !== 'AVAILABLE' ||
        (businessDate && isBatchExpired(row, businessDate)) ||
        (dashboard.legacy && isBatchExpired(row))
      ) {
        ids.add(row.batch_id);
      }
    }
    return ids;
  }, [businessDate, dashboard.legacy, pageRows]);

  const queries = [
    balances,
    locations,
    ...(dashboard.supported ? [expired, near] : []),
  ];
  const firstError =
    queries.find((q) => q.isError)?.error ??
    (dashboard.isError ? dashboard.error : null);
  const hasPreviewError = queries.some((q) => q.isError) || dashboard.isError;
  const isPreviewLoading =
    queries.some((q) => q.isLoading) ||
    balances.isPlaceholderData ||
    dashboard.isLoading;
  const total = balances.data?.total_count;
  const partial = page > 1 || hasNextNumberedPage(balances.data);

  const previewErrorFeedback = hasPreviewError
    ? queryErrorFeedback(firstError, {
        fallbackTitle: 'Could not load inventory overview',
        fallbackMessage: 'Some branch counts or alerts could not be retrieved.',
      })
    : null;
  const isRetrying = queries.some((q) => q.isFetching);

  return {
    kpis: {
      overview: dashboard.data,
      loading: dashboard.isLoading,
      legacy: dashboard.legacy,
      activeLocations: locations.isError
        ? undefined
        : locations.data?.filter((l) => l.is_active).length,
      balances: pageRows,
      flaggedCount:
        pageRows && (businessDate || dashboard.legacy)
          ? flaggedBatches.size
          : undefined,
      partial,
    },
    pagination: partial
      ? {
          page,
          pageSize: STOCK_BALANCES_PAGE_SIZE,
          itemCount: total,
          hasNextPage: hasNextNumberedPage(balances.data),
          isDisabled: balances.isPlaceholderData,
          onPageChange: setPage,
        }
      : null,
    flaggedRows,
    hasPreviewError,
    previewErrorFeedback,
    previewErrorMessage: previewErrorFeedback?.message ?? null,
    previewSupportRef: previewErrorFeedback?.supportRef,
    isRetrying,
    isPreviewLoading,
    previewLimit: ALERT_PAGE_SIZE,
    retry: () => {
      dashboard.retry();
      for (const query of queries) if (query.isError) void query.refetch();
    },
  };
}

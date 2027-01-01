import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import {
  formatLocalTimestamp,
  formatUtcTimestamp,
  historyDateFields,
  utcDayBoundary,
} from '../../../lib/dateUtils';
export { formatLocalTimestamp, formatUtcTimestamp };
import { useCallback, useMemo, useState, type ChangeEvent } from 'react';
import {
  useAllEmployeesQuery,
  type Employee,
} from '../../../features/employees';
import { useAllProductsQuery, type Product } from '../../../features/products';
import { useAuth } from '../../../hooks/useAuth';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { isInventoryTransactionType } from '../../../lib/api/catalogInventoryNormalizers';
import {
  hasNextNumberedPage,
  DEFAULT_PAGE_SIZE,
} from '../../../lib/api/pagination';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import { humanizeEnumCode } from '../../../lib/formatters/enumLabels';
import type {
  InventoryLocation,
  InventoryTransactionStatus,
  InventoryTransactionType,
  InventoryTxn,
} from '../../../types/api';
import {
  formatNumericDisplay,
  formatUnitCost,
} from '../schemas/inventoryAdjustmentSchema';
import {
  useAllInventoryLocationsQuery,
  useInventoryTransactionsQuery,
} from './useInventoryQueries';

export const LEDGER_PAGE_SIZE = DEFAULT_PAGE_SIZE;

export const LEDGER_HEADERS = [
  'Transaction No',
  'Type',
  'Status',
  'Reason',
  'Posted at',
  'Created by',
] as const;

export const NUMERIC_LINE_HEADERS = [
  'Entered qty',
  'Conversion',
  'Delta (base)',
  'Unit cost (base)',
] as const;

export const LEDGER_TXN_TYPE_OPTIONS = [
  { value: '', label: 'All types' },
  { value: 'OPENING_BALANCE', label: 'Opening Stock' },
  { value: 'ADJUSTMENT_IN', label: 'Stock Added' },
  { value: 'ADJUSTMENT_OUT', label: 'Stock Removed' },
  { value: 'SALE_ISSUE', label: 'Sale' },
  { value: 'SALES_RETURN_IN', label: 'Customer Return' },
  { value: 'PURCHASE_RECEIPT', label: 'Purchase Receipt' },
  { value: 'VENDOR_RETURN_OUT', label: 'Supplier Return' },
  { value: 'SCRAP_OUT', label: 'Disposed' },
  { value: 'REVERSAL', label: 'Reversal' },
] as const;

export function formatSignedDelta(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return 'Unavailable';
  }
  const formatted = formatNumericDisplay(value);
  if (formatted === 'Unavailable') {
    return 'Unavailable';
  }
  return value > 0 ? `+${formatted}` : formatted;
}

export function getTxnStatusBadgeVariant(
  status: InventoryTransactionStatus
): 'success' | 'neutral' {
  switch (status) {
    case 'POSTED':
      return 'success';
    case 'DRAFT':
    case 'CANCELLED':
      return 'neutral';
    default: {
      const exhaustive: never = status;
      return exhaustive;
    }
  }
}

export function getTxnTypeBadgeVariant(
  txnType: InventoryTransactionType
): 'neutral' | 'success' | 'warning' | 'danger' | 'info' {
  switch (txnType) {
    case 'OPENING_BALANCE':
    case 'SALES_RETURN_IN':
      return 'info';
    case 'ADJUSTMENT_IN':
    case 'PURCHASE_RECEIPT':
      return 'success';
    case 'ADJUSTMENT_OUT':
    case 'VENDOR_RETURN_OUT':
      return 'warning';
    case 'REVERSAL':
    case 'SCRAP_OUT':
      return 'danger';
    case 'SALE_ISSUE':
      return 'neutral';
    default: {
      const exhaustive: never = txnType;
      return exhaustive;
    }
  }
}

export interface LedgerLookupFormatters {
  getProductLabel: (productId: string) => string;
  getLocationLabel: (locationId: string) => string;
  getEmployeeLabel: (employeeId?: string | null) => string;
  getUomLabel: (productId: string, uomId: string) => string;
}

export function buildLedgerTxnMetaRows(
  txn: {
    reason_code?: string | null;
    posted_at?: string | null;
    created_by_employee_id?: string;
    note?: string | null;
    reverses_inventory_txn_id?: string | null;
  },
  getEmployeeLabel: (employeeId?: string | null) => string,
  txnNumbersById?: ReadonlyMap<string, string>
) {
  const rows: Array<{
    label: string;
    value: string;
    title?: string;
    wrapClass?: string;
    valueClass: string;
  }> = [
    {
      label: 'Reason',
      value: txn.reason_code?.trim() ? humanizeEnumCode(txn.reason_code) : '—',
      valueClass: 'text-body-sm text-text mt-1',
    },
    {
      label: 'Posted at',
      value: txn.posted_at
        ? formatLocalTimestamp(txn.posted_at)
        : 'Unavailable',
      title: txn.posted_at
        ? formatUtcTimestamp(txn.posted_at, '') || undefined
        : undefined,
      valueClass: 'text-body-sm text-text mt-1 tabular-nums',
    },
    {
      label: 'Created by',
      value: getEmployeeLabel(txn.created_by_employee_id),
      valueClass: 'text-body-sm text-text mt-1',
    },
    {
      label: 'Note',
      value: txn.note?.trim() || 'None',
      valueClass: 'text-body-sm text-text mt-1',
    },
  ];

  if (txn.reverses_inventory_txn_id) {
    const targetId = txn.reverses_inventory_txn_id;
    const resolvedNo = txnNumbersById?.get(targetId);
    rows.push({
      label: 'Undoes entry',
      value: resolvedNo ?? 'Previous entry',
      title: targetId,
      wrapClass: 'col-span-2',
      valueClass: 'text-body-sm text-text mt-1 font-mono',
    });
  }

  return rows;
}

export function formatLedgerTxnLines(
  txn: InventoryTxn,
  lookups: LedgerLookupFormatters
) {
  return txn.lines.map((line) => ({
    id: line.inventory_txn_line_id,
    product: lookups.getProductLabel(line.product_id),
    location: lookups.getLocationLabel(line.location_id),
    batch: line.batch_number.trim() || '—',
    entered: `${formatNumericDisplay(line.entered_qty)} ${lookups.getUomLabel(
      line.product_id,
      line.product_uom_id
    )}`,
    conversion: formatNumericDisplay(line.conversion_snapshot),
    delta: formatSignedDelta(line.quantity_delta_base),
    deltaValue: line.quantity_delta_base,
    cost: formatUnitCost(line.unit_cost_base),
  }));
}

export interface UseLedgerHistoryStateOptions {
  branchId: string;
  pageSize?: number;
  onRequestReversal?: (txn: InventoryTxn) => void;
}

export function useLedgerHistoryState({
  branchId,
  pageSize = DEFAULT_PAGE_SIZE,
  onRequestReversal,
}: UseLedgerHistoryStateOptions) {
  const { hasRole, hasAnyRole, can, runtime, canAccessBranch } = useAuth();
  const canReadLedger =
    hasAnyRole(['Admin', 'Pharmacist']) &&
    can('inventory:read') &&
    (!branchId || canAccessBranch(branchId));
  const canWriteAdjustments =
    runtime === 'BranchLocal' && canReadLedger && can('inventory:write');
  const isAdmin = canReadLedger && hasRole('Admin');

  const [prevBranchId, setPrevBranchId] = useState(branchId);
  const [transactionType, setTransactionType] = useState<
    InventoryTransactionType | ''
  >('');
  const [productId, setProductId] = useState('');
  const [fromDate, setFromDate] = useState('');
  const [toDate, setToDate] = useState('');
  const [page, setPage] = useState(1);
  const [selectedTxn, setSelectedTxn] = useState<InventoryTxn | null>(null);

  if (branchId !== prevBranchId) {
    setPrevBranchId(branchId);
    setPage(1);
    setSelectedTxn(null);
  }

  const normalizedFromDate = fromDate
    ? utcDayBoundary(fromDate, false)
    : undefined;
  const normalizedToDate = toDate ? utcDayBoundary(toDate, true) : undefined;

  const transactionsQuery = useInventoryTransactionsQuery(
    {
      branch_id: branchId,
      type: transactionType || undefined,
      product_id: productId || undefined,
      from_date: normalizedFromDate,
      to_date: normalizedToDate,
      page,
      page_size: pageSize,
    },
    { enabled: canReadLedger }
  );
  const showInitialSkeleton = useDelayedLoading(transactionsQuery.isLoading);
  const isUpdating = useDelayedLoading(transactionsQuery.isPlaceholderData);

  const productsQuery = useAllProductsQuery(
    { include_inactive: true },
    { enabled: canReadLedger }
  );

  const locationsQuery = useAllInventoryLocationsQuery(
    { branch_id: branchId, include_inactive: true },
    { enabled: canReadLedger }
  );

  const employeesQuery = useAllEmployeesQuery(
    { include_inactive: true },
    { enabled: isAdmin }
  );

  const transactions = useMemo(
    () => transactionsQuery.data?.items ?? [],
    [transactionsQuery.data?.items]
  );

  const products = useMemo(
    () => productsQuery.data ?? [],
    [productsQuery.data]
  );

  const productsById = useMemo(() => {
    const map = new Map<string, Product>();
    for (const item of products) {
      map.set(item.product_id, item);
    }
    return map;
  }, [products]);

  const locationsById = useMemo(() => {
    const map = new Map<string, InventoryLocation>();
    for (const loc of locationsQuery.data ?? []) {
      map.set(loc.location_id, loc);
    }
    return map;
  }, [locationsQuery.data]);

  const employeesById = useMemo(() => {
    const map = new Map<string, Employee>();
    for (const emp of employeesQuery.data ?? []) {
      map.set(emp.employee_id, emp);
    }
    return map;
  }, [employeesQuery.data]);

  const getProductLabel = (id: string): string => {
    const product = productsById.get(id);
    return product ? `${product.name} (${product.sku})` : 'Unavailable';
  };

  const getLocationLabel = (id: string): string => {
    const loc = locationsById.get(id);
    return loc ? `${loc.name} (${loc.location_code})` : 'Unavailable';
  };

  const getEmployeeLabel = useCallback(
    (id: string | null | undefined): string => {
      const trimmed = id?.trim() ?? '';
      if (!trimmed) {
        return 'Unavailable';
      }
      if (isAdmin) {
        const employee = employeesById.get(trimmed);
        if (employee) {
          return employee.full_name;
        }
      }
      return formatFallbackEntityLabel('employee', trimmed).label;
    },
    [employeesById, isAdmin]
  );

  const getUomLabel = (prodId: string, uomId: string): string => {
    const product = productsById.get(prodId);
    const uom = product?.uoms.find((u) => u.product_uom_id === uomId);
    if (uom) {
      return uom.uom_code;
    }
    return product?.base_uom_code ?? 'Unavailable';
  };

  const txnNumbersById = useMemo(() => {
    const map = new Map<string, string>();
    for (const txn of transactions) {
      map.set(txn.inventory_txn_id, txn.transaction_no);
    }
    return map;
  }, [transactions]);

  const hasLookupError =
    productsQuery.isError ||
    locationsQuery.isError ||
    (isAdmin && employeesQuery.isError);
  const firstLookupError =
    (productsQuery.isError ? productsQuery.error : null) ??
    (locationsQuery.isError ? locationsQuery.error : null) ??
    (isAdmin && employeesQuery.isError ? employeesQuery.error : null);
  const lookupErrorFeedback = hasLookupError
    ? queryErrorFeedback(firstLookupError, {
        fallbackTitle: 'Some lookup labels are unavailable',
        fallbackMessage:
          'Some ledger labels (products, locations, or employees) could not be loaded.',
      })
    : null;
  const lookupErrorMessage = lookupErrorFeedback?.message;
  const isRetryingLookups =
    productsQuery.isFetching ||
    locationsQuery.isFetching ||
    (isAdmin && employeesQuery.isFetching);
  const listErrorFeedback = transactionsQuery.isError
    ? queryErrorFeedback(transactionsQuery.error, {
        fallbackTitle: 'Could not load ledger history',
        fallbackMessage: 'Unable to load inventory ledger history.',
      })
    : null;
  const retryLookups = () => {
    if (productsQuery.isError) void productsQuery.refetch();
    if (locationsQuery.isError) void locationsQuery.refetch();
    if (isAdmin && employeesQuery.isError) void employeesQuery.refetch();
  };

  const handleTransactionTypeChange = (nextValue: string) => {
    setTransactionType(isInventoryTransactionType(nextValue) ? nextValue : '');
    setPage(1);
  };

  const handleProductChange = (nextProductId: string) => {
    setProductId(nextProductId);
    setPage(1);
  };

  const handleFromDateChange = (nextFrom: string) => {
    setFromDate(nextFrom);
    setPage(1);
  };

  const handleToDateChange = (nextTo: string) => {
    setToDate(nextTo);
    setPage(1);
  };

  const clearFilters = () => {
    setTransactionType('');
    setProductId('');
    setFromDate('');
    setToDate('');
    setPage(1);
  };

  const totalCount = transactionsQuery.data?.total_count ?? null;
  const hasNextPage = hasNextNumberedPage(transactionsQuery.data);

  const handlePageChange = (nextPage: number) => {
    if (nextPage < 1) {
      return;
    }
    if (nextPage > page && !hasNextPage) {
      return;
    }
    setPage(nextPage);
  };

  const hasActiveFilters = Boolean(
    transactionType || productId || fromDate || toDate
  );

  const productOptions = useMemo(
    () => [
      { value: '', label: 'All products' },
      ...products.map((p) => ({
        value: p.product_id,
        label: `${p.name} (${p.sku})`,
      })),
    ],
    [products]
  );

  const lookups: LedgerLookupFormatters = {
    getProductLabel,
    getLocationLabel,
    getEmployeeLabel,
    getUomLabel,
  };

  const filterSelects = [
    {
      label: 'Transaction type',
      options: LEDGER_TXN_TYPE_OPTIONS,
      value: transactionType,
      onChange: (e: ChangeEvent<HTMLSelectElement>) =>
        handleTransactionTypeChange(e.target.value),
    },
    {
      label: 'Product',
      options: productOptions,
      value: productId,
      onChange: (e: ChangeEvent<HTMLSelectElement>) =>
        handleProductChange(e.target.value),
    },
  ];

  const dates = historyDateFields(
    fromDate,
    toDate,
    handleFromDateChange,
    handleToDateChange
  );
  const filterDates = [
    { label: 'From date', ...dates.from },
    { label: 'To date', ...dates.to },
  ];

  const detailModalProps = {
    open: selectedTxn !== null,
    txn: selectedTxn,
    canWriteAdjustments:
      canWriteAdjustments && selectedTxn?.branch_id === branchId,
    lookups,
    txnNumbersById,
    onClose: () => setSelectedTxn(null),
    onReverseTransaction: (txn: InventoryTxn) => {
      setSelectedTxn(null);
      onRequestReversal?.(txn);
    },
  };

  const paginationProps = {
    page,
    pageSize,
    itemCount: totalCount,
    hasNextPage,
    isDisabled: transactionsQuery.isPlaceholderData,
    onPageChange: handlePageChange,
  };

  const tableRows = useMemo(
    () =>
      transactions.map((txn) => ({
        txn,
        createdByLabel: getEmployeeLabel(txn.created_by_employee_id),
      })),
    [transactions, getEmployeeLabel]
  );

  return {
    canReadLedger,
    canWriteAdjustments,
    page,
    pageSize,
    totalCount,
    hasNextPage,
    hasActiveFilters,
    transactionType,
    productId,
    fromDate,
    toDate,
    selectedTxn,
    transactions,
    tableRows,
    products,
    productOptions,
    filterSelects,
    filterDates,
    lookups,
    detailModalProps,
    paginationProps,
    transactionsQuery,
    showInitialSkeleton,
    isUpdating,
    hasLookupError,
    lookupErrorFeedback,
    lookupErrorMessage,
    lookupSupportRef: lookupErrorFeedback?.supportRef,
    isRetryingLookups,
    retryLookups,
    retryList: () => void transactionsQuery.refetch(),
    listErrorFeedback,
    listErrorMessage: listErrorFeedback?.message,
    emptyTitle: hasActiveFilters
      ? 'No matching ledger transactions'
      : 'No ledger transactions',
    emptyDescription: hasActiveFilters
      ? 'Adjust or clear the ledger filters to see transactions.'
      : 'No inventory ledger transactions have been recorded for this branch yet.',
    getProductLabel,
    getLocationLabel,
    getEmployeeLabel,
    getUomLabel,
    handleTransactionTypeChange,
    handleProductChange,
    handleFromDateChange,
    handleToDateChange,
    clearFilters,
    handlePageChange,
    openDetailModal: (txn: InventoryTxn) => setSelectedTxn(txn),
    closeDetailModal: () => setSelectedTxn(null),
  };
}

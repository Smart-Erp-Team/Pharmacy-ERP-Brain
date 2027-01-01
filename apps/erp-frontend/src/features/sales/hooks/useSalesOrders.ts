/**
 * Pharmacy ERP — Stage 2 POS Sales Orders TanStack Query Hooks
 *
 * Exposes all read and mutation hooks for POS Sales Orders:
 *  - `useSalesOrdersQuery`
 *  - `useSalesOrderQuery`
 *  - `useCreateSalesOrderMutation`
 *  - `useReplaceSalesOrderLinesMutation`
 *  - `useCompleteSalesOrderMutation`
 *  - `useCancelSalesOrderMutation`
 *
 * Idempotency-Key persistence:
 *  - Resolves durable `Idempotency-Key` values via `posSessionStorage` so retries
 *    after network drops, timeouts, 5xx errors, or browser refreshes replay the
 *    exact same key without double-creating orders or double-charging checkout.
 *  - Clears the stored attempt on 2xx success AND on definitive non-retryable 4xx
 *    `ApiClientError` responses (`400`, `403`, `404`, `409`, `422`), ensuring
 *    subsequent identical orders receive a fresh key.
 */

import {
  useMutation,
  useQuery,
  useQueryClient,
  type UseMutationResult,
  type UseQueryResult,
} from '@tanstack/react-query';
import { ApiClientError } from '../../../lib/api/client';
import { createIdempotencyKey } from '../../../lib/api/idempotency';
import { keepPreviousDataForSameBranch } from '../../../lib/api/pagination';
import { posSessionStorage } from '../../../lib/api/posSessionStorage';
import { localNodeKeys } from '../../../lib/api/useLocalNode';
import { invalidateDashboardOverviewQueries } from '../../../lib/dashboardCache';
import { invalidateInventoryAfterSalesMutation } from '../../../lib/inventoryCache';
import type {
  CancelSalesOrderRequest,
  CompleteSalesOrderRequest,
  CreateSalesOrderRequest,
  ListSalesOrdersParams,
  NormalizedCompleteSalesOrderResult,
  NormalizedSalesOrder,
  NormalizedSalesOrderSummary,
  PagedResult,
  ReplaceSalesOrderLinesRequest,
} from '../../../types/api';
import {
  cancelSalesOrder,
  completeSalesOrder,
  createSalesOrder,
  getSalesOrderById,
  listSalesOrders,
  replaceSalesOrderLines,
} from '../api/salesOrdersApi';
import { salesKeys } from './salesKeys';

type SalesOrderOperation =
  | 'sales-orders:create'
  | 'sales-orders:replace-lines'
  | 'sales-orders:complete'
  | 'sales-orders:cancel';

const DEFINITIVE_NON_RETRYABLE_STATUSES: ReadonlySet<number> = new Set([
  400, 403, 404, 409, 422,
]);

function isDefinitiveNonRetryableError(
  error: unknown,
  isReplay: boolean
): boolean {
  if (!(error instanceof ApiClientError) || error.status === undefined) {
    return false;
  }
  if (
    isReplay &&
    (error.status === 403 ||
      error.status === 404 ||
      error.code === 'IDEMPOTENCY_MISMATCH')
  ) {
    return false;
  }
  return DEFINITIVE_NON_RETRYABLE_STATUSES.has(error.status);
}

interface PendingAttemptDescriptor {
  readonly branchId: string;
  readonly operation: SalesOrderOperation;
  readonly entityId: string | null;
  readonly signature: string;
}

async function executeWithDurableIdempotency<TResult>(
  descriptor: PendingAttemptDescriptor,
  explicitIdempotencyKey: string | undefined,
  run: (idempotencyKey: string) => Promise<TResult>
): Promise<TResult> {
  const trimmedExplicitKey = explicitIdempotencyKey?.trim();
  const normalizedBranchId = descriptor.branchId.trim();
  const normalizedEntityId = descriptor.entityId?.trim() || null;

  let idempotencyKey: string;
  let managed = false;
  let isReplay = false;

  if (trimmedExplicitKey) {
    idempotencyKey = trimmedExplicitKey;
  } else if (normalizedBranchId) {
    const scope = {
      branchId: normalizedBranchId,
      operation: descriptor.operation,
      entityId: normalizedEntityId,
      signature: descriptor.signature,
    };
    const existingAttempt = posSessionStorage.getPendingAttempt(scope);
    isReplay = Boolean(existingAttempt);
    const attempt =
      existingAttempt ?? posSessionStorage.getOrCreatePendingAttempt(scope);
    idempotencyKey = attempt.idempotencyKey;
    managed = true;
  } else {
    idempotencyKey = createIdempotencyKey();
  }

  try {
    const result = await run(idempotencyKey);
    if (managed) {
      posSessionStorage.clearPendingAttempt({
        branchId: normalizedBranchId,
        operation: descriptor.operation,
        entityId: normalizedEntityId,
      });
    }
    return result;
  } catch (error: unknown) {
    if (managed && isDefinitiveNonRetryableError(error, isReplay)) {
      posSessionStorage.clearPendingAttempt({
        branchId: normalizedBranchId,
        operation: descriptor.operation,
        entityId: normalizedEntityId,
      });
    }
    throw error;
  }
}

export interface UseSalesOrderQueryOptions {
  readonly enabled?: boolean;
}

export interface CreateSalesOrderVariables {
  readonly payload: CreateSalesOrderRequest;
  readonly idempotencyKey?: string;
}

export interface ReplaceSalesOrderLinesVariables {
  readonly orderId: string;
  readonly branchId: string;
  readonly payload: ReplaceSalesOrderLinesRequest;
  readonly idempotencyKey?: string;
}

export interface CompleteSalesOrderVariables {
  readonly orderId: string;
  readonly branchId: string;
  readonly payload: CompleteSalesOrderRequest;
  readonly idempotencyKey?: string;
}

export interface CancelSalesOrderVariables {
  readonly orderId: string;
  readonly branchId: string;
  readonly payload?: CancelSalesOrderRequest;
  readonly idempotencyKey?: string;
}

export function useSalesOrdersQuery(
  params: ListSalesOrdersParams = {},
  options: UseSalesOrderQueryOptions = {}
): UseQueryResult<PagedResult<NormalizedSalesOrderSummary>, Error> {
  return useQuery({
    queryKey: salesKeys.orders.list(params),
    queryFn: () => listSalesOrders(params),
    placeholderData: keepPreviousDataForSameBranch(params.branch_id),
    enabled: options.enabled ?? true,
  });
}

export function useSalesOrderQuery(
  orderId: string | undefined,
  options: UseSalesOrderQueryOptions = {}
): UseQueryResult<NormalizedSalesOrder, Error> {
  const normalizedOrderId = orderId?.trim() ?? '';

  return useQuery({
    queryKey: salesKeys.orders.detail(normalizedOrderId),
    queryFn: () => getSalesOrderById(normalizedOrderId),
    enabled: Boolean(normalizedOrderId) && (options.enabled ?? true),
  });
}

export function useCreateSalesOrderMutation(): UseMutationResult<
  NormalizedSalesOrder,
  Error,
  CreateSalesOrderVariables
> {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: ({ payload, idempotencyKey }: CreateSalesOrderVariables) =>
      executeWithDurableIdempotency(
        {
          branchId: payload.branch_id,
          operation: 'sales-orders:create',
          entityId: null,
          signature: JSON.stringify(payload),
        },
        idempotencyKey,
        (resolvedKey) =>
          createSalesOrder(payload, { idempotencyKey: resolvedKey })
      ),
    onSuccess: async (order) => {
      queryClient.setQueryData(
        salesKeys.orders.detail(order.sales_order_id),
        order
      );
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: salesKeys.orders.lists() }),
        invalidateDashboardOverviewQueries(queryClient),
      ]);
    },
  });
}

export function useReplaceSalesOrderLinesMutation(): UseMutationResult<
  NormalizedSalesOrder,
  Error,
  ReplaceSalesOrderLinesVariables
> {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: ({
      orderId,
      branchId,
      payload,
      idempotencyKey,
    }: ReplaceSalesOrderLinesVariables) =>
      executeWithDurableIdempotency(
        {
          branchId,
          operation: 'sales-orders:replace-lines',
          entityId: orderId,
          signature: JSON.stringify(payload),
        },
        idempotencyKey,
        (resolvedKey) =>
          replaceSalesOrderLines(orderId, payload, {
            idempotencyKey: resolvedKey,
          })
      ),
    onSuccess: async (order, variables) => {
      const normalizedOrderId = variables.orderId.trim();
      const scopeBase = {
        branchId: variables.branchId.trim() || order.branch_id,
        entityId: normalizedOrderId,
      };
      posSessionStorage.clearPendingAttempt({
        ...scopeBase,
        operation: 'sales-orders:complete',
      });
      if (order.sales_order_id !== normalizedOrderId) {
        posSessionStorage.clearPendingAttempt({
          branchId: order.branch_id,
          entityId: order.sales_order_id,
          operation: 'sales-orders:complete',
        });
      }
      queryClient.setQueryData(
        salesKeys.orders.detail(normalizedOrderId),
        order
      );
      if (order.sales_order_id !== normalizedOrderId) {
        queryClient.setQueryData(
          salesKeys.orders.detail(order.sales_order_id),
          order
        );
      }
      await queryClient.invalidateQueries({
        queryKey: salesKeys.orders.lists(),
      });
    },
  });
}

export function useCompleteSalesOrderMutation(): UseMutationResult<
  NormalizedCompleteSalesOrderResult,
  Error,
  CompleteSalesOrderVariables
> {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: ({
      orderId,
      branchId,
      payload,
      idempotencyKey,
    }: CompleteSalesOrderVariables) =>
      executeWithDurableIdempotency(
        {
          branchId,
          operation: 'sales-orders:complete',
          entityId: orderId,
          signature: JSON.stringify(payload),
        },
        idempotencyKey,
        (resolvedKey) =>
          completeSalesOrder(orderId, payload, { idempotencyKey: resolvedKey })
      ),
    onSuccess: async (_result, variables) => {
      const normalizedOrderId = variables.orderId.trim();
      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: salesKeys.orders.detail(normalizedOrderId),
        }),
        queryClient.invalidateQueries({
          queryKey: salesKeys.orders.lists(),
        }),
        queryClient.invalidateQueries({
          queryKey: salesKeys.invoices.lists(),
        }),
        queryClient.invalidateQueries({
          queryKey: salesKeys.invoices.summaries(),
        }),
        invalidateInventoryAfterSalesMutation(queryClient),
        queryClient.invalidateQueries({
          queryKey: localNodeKeys.all,
        }),
        invalidateDashboardOverviewQueries(queryClient),
      ]);
    },
  });
}

export function useCancelSalesOrderMutation(): UseMutationResult<
  NormalizedSalesOrder,
  Error,
  CancelSalesOrderVariables
> {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: ({
      orderId,
      branchId,
      payload,
      idempotencyKey,
    }: CancelSalesOrderVariables) =>
      executeWithDurableIdempotency(
        {
          branchId,
          operation: 'sales-orders:cancel',
          entityId: orderId,
          signature: JSON.stringify(payload ?? {}),
        },
        idempotencyKey,
        (resolvedKey) =>
          cancelSalesOrder(orderId, payload, { idempotencyKey: resolvedKey })
      ),
    onSuccess: async (order, variables) => {
      const normalizedOrderId = variables.orderId.trim();
      const branchId = variables.branchId.trim() || order.branch_id;
      posSessionStorage.clearPendingAttempt({
        branchId,
        entityId: normalizedOrderId,
        operation: 'sales-orders:complete',
      });
      posSessionStorage.clearPendingAttempt({
        branchId,
        entityId: normalizedOrderId,
        operation: 'sales-orders:replace-lines',
      });
      queryClient.setQueryData(
        salesKeys.orders.detail(normalizedOrderId),
        order
      );
      if (order.sales_order_id !== normalizedOrderId) {
        posSessionStorage.clearPendingAttempt({
          branchId: order.branch_id,
          entityId: order.sales_order_id,
          operation: 'sales-orders:complete',
        });
        posSessionStorage.clearPendingAttempt({
          branchId: order.branch_id,
          entityId: order.sales_order_id,
          operation: 'sales-orders:replace-lines',
        });
        queryClient.setQueryData(
          salesKeys.orders.detail(order.sales_order_id),
          order
        );
      }
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: salesKeys.orders.lists() }),
        invalidateDashboardOverviewQueries(queryClient),
      ]);
    },
  });
}

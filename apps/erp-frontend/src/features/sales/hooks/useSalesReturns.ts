/**
 * Pharmacy ERP — Stage 2 Sales Returns & Refunds TanStack Query Hooks
 *
 * Exposes all read and write hooks for Sales Returns (`api-server-state`):
 *  - `useSalesReturnsQuery`         (`GET /sales-returns`)
 *  - `useSalesReturnQuery`          (`GET /sales-returns/{id}`)
 *  - `useCreateSalesReturnMutation` (`POST /sales-returns`)
 *
 * Mutation durability:
 *  - Persists pending `Idempotency-Key` attempts in `posSessionStorage` keyed by
 *    `(branchId, 'sales-returns:create', payload.invoice_id, JSON.stringify(payload))`.
 *  - Clears the pending attempt on success and on definitive non-retryable 4xx
 *    `ApiClientError` responses (`400`, `403`, `404`, `409`, `422`).
 *  - Preserves the pending attempt across network/timeout/5xx drops so retrying
 *    after a drop or browser refresh replays the identical `Idempotency-Key`
 *    without double-refunding or double-restocking.
 */

import {
  useMutation,
  useQuery,
  useQueryClient,
  type UseMutationResult,
  type UseQueryResult,
} from '@tanstack/react-query';
import { ApiClientError } from '../../../lib/api/client';
import { posSessionStorage } from '../../../lib/api/posSessionStorage';
import { invalidateInventoryAfterSalesMutation } from '../../../lib/inventoryCache';
import type {
  CreateSalesReturnRequest,
  ListSalesReturnsParams,
  NormalizedSalesReturn,
  NormalizedSalesReturnDetail,
  NormalizedSalesReturnSummary,
  PagedResult,
  Uuid,
} from '../../../types/api';
import {
  createSalesReturn,
  getSalesReturnById,
  listSalesReturns,
} from '../api/salesReturnsApi';
import { salesKeys } from './salesKeys';

export const CREATE_SALES_RETURN_OPERATION = 'sales-returns:create' as const;

const DEFINITIVE_NON_RETRYABLE_STATUSES: ReadonlySet<number> = new Set([
  400, 403, 404, 409, 422,
]);

function isDefinitiveNonRetryableError(error: unknown): boolean {
  return (
    error instanceof ApiClientError &&
    error.status !== undefined &&
    DEFINITIVE_NON_RETRYABLE_STATUSES.has(error.status)
  );
}

export interface UseSalesReturnsQueryOptions {
  enabled?: boolean;
}

export interface CreateSalesReturnVariables {
  branchId: Uuid;
  payload: CreateSalesReturnRequest;
  idempotencyKey?: string;
}

export function useSalesReturnsQuery(
  params?: ListSalesReturnsParams,
  options?: UseSalesReturnsQueryOptions
): UseQueryResult<PagedResult<NormalizedSalesReturnSummary>, Error> {
  return useQuery({
    queryKey: salesKeys.returns.list(params),
    queryFn: () => listSalesReturns(params),
    enabled: options?.enabled ?? true,
  });
}

export function useSalesReturnQuery(
  returnId: string | undefined,
  options?: UseSalesReturnsQueryOptions
): UseQueryResult<NormalizedSalesReturnDetail, Error> {
  const normalizedReturnId = returnId?.trim() ?? '';

  return useQuery({
    queryKey: salesKeys.returns.detail(returnId ?? ''),
    queryFn: () => {
      if (!normalizedReturnId) {
        return Promise.reject(new Error('returnId is required.'));
      }
      return getSalesReturnById(normalizedReturnId);
    },
    enabled: Boolean(normalizedReturnId) && (options?.enabled ?? true),
  });
}

export function useCreateSalesReturnMutation(): UseMutationResult<
  NormalizedSalesReturn,
  Error,
  CreateSalesReturnVariables
> {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: ({
      branchId,
      payload,
      idempotencyKey,
    }: CreateSalesReturnVariables): Promise<NormalizedSalesReturn> => {
      const explicitKey = idempotencyKey?.trim();
      const resolvedKey =
        explicitKey && explicitKey.length > 0
          ? explicitKey
          : posSessionStorage.getOrCreatePendingAttempt({
              branchId,
              operation: CREATE_SALES_RETURN_OPERATION,
              entityId: payload.invoice_id,
              signature: JSON.stringify(payload),
            }).idempotencyKey;

      return createSalesReturn(payload, { idempotencyKey: resolvedKey });
    },
    onSuccess: async (_data, variables) => {
      posSessionStorage.clearPendingAttempt({
        branchId: variables.branchId,
        operation: CREATE_SALES_RETURN_OPERATION,
        entityId: variables.payload.invoice_id,
      });

      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: salesKeys.returns.lists(),
        }),
        queryClient.invalidateQueries({
          queryKey: salesKeys.invoices.lists(),
        }),
        queryClient.invalidateQueries({
          queryKey: salesKeys.invoices.detail(variables.payload.invoice_id),
        }),
        invalidateInventoryAfterSalesMutation(queryClient),
      ]);
    },
    onError: (error, variables) => {
      if (isDefinitiveNonRetryableError(error)) {
        posSessionStorage.clearPendingAttempt({
          branchId: variables.branchId,
          operation: CREATE_SALES_RETURN_OPERATION,
          entityId: variables.payload.invoice_id,
        });
      }
    },
  });
}

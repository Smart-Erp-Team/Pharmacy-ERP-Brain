/**
 * Pharmacy ERP — Stage 2 Sales Returns & Refunds TanStack Query Hooks
 *
 * Exposes all read and write hooks for Sales Returns (`api-server-state`):
 *  - `useSalesReturnsQuery`         (`GET /sales-returns`)
 *  - `useSalesReturnQuery`          (`GET /sales-returns/{id}`)
 *  - `useCreateSalesReturnMutation` (`POST /sales-returns`)
 *
 * Mutation durability:
 *  - Stores one pending request per branch and invoice, including its exact body
 *    and key. Changed requests cannot replace an unresolved attempt.
 *  - Clears the attempt on success or definitive rejection; a replay conflict
 *    or loss of access cannot confirm the result of an earlier request.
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
import { createIdempotencyKey } from '../../../lib/api/idempotency';
import { keepPreviousDataForSameBranch } from '../../../lib/api/pagination';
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

export function salesReturnAttemptScope(branchId: string, invoiceId: string) {
  return {
    branchId,
    operation: CREATE_SALES_RETURN_OPERATION,
    entityId: invoiceId,
  };
}

const DEFINITIVE_NON_RETRYABLE_STATUSES: ReadonlySet<number> = new Set([
  400, 403, 404, 409, 422,
]);

function isDefinitiveRejection(error: unknown, replay: boolean): boolean {
  if (!(error instanceof ApiClientError) || error.status === undefined)
    return false;
  if (
    replay &&
    (error.status === 403 ||
      error.status === 404 ||
      error.code === 'IDEMPOTENCY_MISMATCH')
  )
    return false;
  return DEFINITIVE_NON_RETRYABLE_STATUSES.has(error.status);
}

export interface UseSalesReturnsQueryOptions {
  enabled?: boolean;
}

export interface CreateSalesReturnVariables {
  branchId: Uuid;
  payload: CreateSalesReturnRequest;
  idempotencyKey?: string;
  retryPendingKey?: string;
}

export function useSalesReturnsQuery(
  params?: ListSalesReturnsParams,
  options?: UseSalesReturnsQueryOptions
): UseQueryResult<PagedResult<NormalizedSalesReturnSummary>, Error> {
  return useQuery({
    queryKey: salesKeys.returns.list(params),
    queryFn: () => listSalesReturns(params),
    placeholderData: keepPreviousDataForSameBranch(params?.branch_id),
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
    mutationFn: async ({
      branchId,
      payload,
      idempotencyKey,
      retryPendingKey,
    }) => {
      const scope = salesReturnAttemptScope(branchId, payload.invoice_id);
      const pending = posSessionStorage.getPendingAttempt(scope);
      const signature = JSON.stringify(payload);
      const explicitKey = idempotencyKey?.trim();
      if (
        (retryPendingKey && pending?.idempotencyKey !== retryPendingKey) ||
        (pending &&
          (pending.signature !== signature ||
            (explicitKey && explicitKey !== pending.idempotencyKey)))
      ) {
        throw new Error(
          'Resolve the pending sales return before posting another.'
        );
      }
      const attempt =
        pending ??
        posSessionStorage.setPendingAttempt(
          { ...scope, signature },
          explicitKey || createIdempotencyKey()
        );
      const clearThisAttempt = () => {
        if (
          posSessionStorage.getPendingAttempt(scope)?.idempotencyKey ===
          attempt.idempotencyKey
        ) {
          posSessionStorage.clearPendingAttempt(scope);
        }
      };
      try {
        const result = await createSalesReturn(payload, {
          idempotencyKey: attempt.idempotencyKey,
        });
        clearThisAttempt();
        return result;
      } catch (error) {
        if (isDefinitiveRejection(error, Boolean(pending))) clearThisAttempt();
        throw error;
      }
    },
    onSuccess: async (_data, variables) => {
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
  });
}

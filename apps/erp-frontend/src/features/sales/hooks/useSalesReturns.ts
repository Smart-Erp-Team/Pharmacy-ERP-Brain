/**
 * Pharmacy ERP — Stage 2 Sales Returns & Refunds TanStack Query Hooks
 *
 * Exposes all read and write hooks for Sales Returns (`api-server-state`):
 *  - `useSalesReturnsQuery`             (`GET /sales-returns`)
 *  - `useSalesReturnQuery`              (`GET /sales-returns/{id}`)
 *  - `useEligibleReturnApproversQuery`  (`GET /sales-returns/eligible-approvers`)
 *  - `useCreateSalesReturnMutation`     (`POST /sales-returns`)
 *  - `useSettleSalesReturnRefundMutation` (`POST /sales-returns/{id}/refund`)
 *
 * Mutation durability:
 *  - Stores one pending request per branch, operation and invoice or return, including its exact body
 *    and key. Changed requests cannot replace an unresolved attempt.
 *  - Clears the attempt on success or definitive rejection; a replay conflict
 *    or loss of access cannot confirm the result of an earlier request.
 *  - Preserves the pending attempt across network/timeout/5xx drops so retrying
 *    after a drop or browser refresh replays the identical `Idempotency-Key`
 *    without double-refunding or double-restocking.
 */

import { useRef } from 'react';
import {
  useMutation,
  useQuery,
  useQueryClient,
  type QueryClient,
  type UseMutationResult,
  type UseQueryResult,
} from '@tanstack/react-query';
import { ApiClientError } from '../../../lib/api/client';
import { createIdempotencyKey } from '../../../lib/api/idempotency';
import { keepPreviousDataForSameBranch } from '../../../lib/api/pagination';
import {
  SETTLE_REFUND_OPERATION,
  posSessionStorage,
  type PosPendingAttemptScope,
} from '../../../lib/api/posSessionStorage';
import { localNodeKeys } from '../../../lib/api/useLocalNode';
import { invalidateDashboardOverviewQueries } from '../../../lib/dashboardCache';
import { invalidateInventoryAfterSalesMutation } from '../../../lib/inventoryCache';
import type {
  CreateSalesReturnRequest,
  ListSalesReturnsParams,
  NormalizedEligibleReturnApprover,
  NormalizedSalesReturn,
  NormalizedSalesReturnDetail,
  NormalizedSalesReturnSummary,
  PagedResult,
  SettleSalesReturnRefundRequest,
  Uuid,
} from '../../../types/api';
import {
  createSalesReturn,
  getSalesReturnById,
  listEligibleReturnApprovers,
  listSalesReturns,
  settleSalesReturnRefund,
} from '../api/salesReturnsApi';
import { salesKeys } from './salesKeys';

export const CREATE_SALES_RETURN_OPERATION = 'sales-returns:create' as const;

export class SalesReturnAttemptConflictError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'SalesReturnAttemptConflictError';
  }
}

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

export function pendingRefundNote(
  target: { branchId: Uuid; returnId: Uuid } | null
) {
  if (!target) return null;
  const attempt = posSessionStorage.getPendingAttempt(
    refundAttemptScope(target.branchId, target.returnId)
  );
  if (!attempt) return null;
  try {
    const body: unknown = JSON.parse(attempt.signature);
    if (
      body &&
      typeof body === 'object' &&
      'note' in body &&
      (typeof body.note === 'string' || body.note === null)
    )
      return body.note ?? '';
  } catch {
    /* Leave the attempt intact. Signature checks prevent replacement. */
  }
  return null;
}

export function refundAttemptScope(branchId: Uuid, returnId: Uuid) {
  return {
    branchId: branchId.trim(),
    operation: SETTLE_REFUND_OPERATION,
    entityId: returnId.trim(),
  };
}

async function submitReturnAttempt(
  scope: PosPendingAttemptScope,
  signature: string,
  submit: (key: string) => Promise<NormalizedSalesReturn>,
  idempotencyKey?: string,
  retryPendingKey?: string,
  conflictMessage = 'Resolve the pending sales return before posting another.'
) {
  const pending = posSessionStorage.getPendingAttempt(scope);

  const explicitKey = idempotencyKey?.trim();
  if (
    (retryPendingKey && pending?.idempotencyKey !== retryPendingKey) ||
    (pending &&
      (pending.signature !== signature ||
        (explicitKey && explicitKey !== pending.idempotencyKey)))
  ) {
    throw new SalesReturnAttemptConflictError(conflictMessage);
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
    const result = await submit(attempt.idempotencyKey);
    clearThisAttempt();
    return result;
  } catch (error) {
    if (isDefinitiveRejection(error, Boolean(pending))) clearThisAttempt();
    throw error;
  }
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

export interface SettleSalesReturnRefundVariables {
  branchId: Uuid;
  returnId: Uuid;
  invoiceId?: Uuid;
  payload?: SettleSalesReturnRefundRequest;
  idempotencyKey?: string;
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
    queryKey: salesKeys.returns.detail(normalizedReturnId),
    queryFn: () => {
      if (!normalizedReturnId) {
        return Promise.reject(new Error('returnId is required.'));
      }
      return getSalesReturnById(normalizedReturnId);
    },
    enabled: Boolean(normalizedReturnId) && (options?.enabled ?? true),
  });
}

export function useEligibleReturnApproversQuery(
  branchId: string | undefined,
  options?: UseSalesReturnsQueryOptions
): UseQueryResult<NormalizedEligibleReturnApprover[], Error> {
  const normalizedBranchId = branchId?.trim() ?? '';

  return useQuery({
    queryKey: salesKeys.returns.eligibleApprovers(normalizedBranchId),
    queryFn: () => {
      if (!normalizedBranchId) {
        return Promise.reject(new Error('branchId is required.'));
      }
      return listEligibleReturnApprovers(normalizedBranchId);
    },
    enabled: Boolean(normalizedBranchId) && (options?.enabled ?? true),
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
      return submitReturnAttempt(
        scope,
        JSON.stringify(payload),
        (key) => createSalesReturn(payload, { idempotencyKey: key }),
        idempotencyKey,
        retryPendingKey
      );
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
          queryKey: salesKeys.invoices.summaries(),
        }),
        queryClient.invalidateQueries({
          queryKey: salesKeys.invoices.detail(variables.payload.invoice_id),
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

async function invalidateSettledRefund(
  queryClient: QueryClient,
  data: NormalizedSalesReturn,
  variables: SettleSalesReturnRefundVariables
) {
  const normalizedReturnId = variables.returnId.trim();
  const normalizedInvoiceId = variables.invoiceId?.trim();
  const invalidations: Array<Promise<void>> = [
    queryClient.invalidateQueries({
      queryKey: salesKeys.returns.lists(),
    }),
    queryClient.invalidateQueries({
      queryKey: salesKeys.returns.detail(variables.returnId),
    }),
    queryClient.invalidateQueries({
      queryKey: salesKeys.invoices.lists(),
    }),
    queryClient.invalidateQueries({
      queryKey: salesKeys.invoices.summaries(),
    }),
    queryClient.invalidateQueries({
      queryKey: salesKeys.invoices.detail(data.invoice_id),
    }),
    queryClient.invalidateQueries({
      queryKey: localNodeKeys.all,
    }),
    invalidateDashboardOverviewQueries(queryClient),
  ];

  if (normalizedReturnId && normalizedReturnId !== variables.returnId) {
    invalidations.push(
      queryClient.invalidateQueries({
        queryKey: salesKeys.returns.detail(normalizedReturnId),
      })
    );
  }

  if (normalizedInvoiceId && normalizedInvoiceId !== data.invoice_id) {
    invalidations.push(
      queryClient.invalidateQueries({
        queryKey: salesKeys.invoices.detail(normalizedInvoiceId),
      })
    );
  }

  await Promise.all(invalidations);
}

export function useSettleSalesReturnRefundMutation(): UseMutationResult<
  NormalizedSalesReturn,
  Error,
  SettleSalesReturnRefundVariables
> {
  const queryClient = useQueryClient();

  const active = useRef<{
    identity: string;
    result: Promise<NormalizedSalesReturn>;
  } | null>(null);
  return useMutation({
    retry: false,
    mutationFn: async (variables) => {
      const { branchId, returnId, payload, idempotencyKey } = variables;
      const scope = refundAttemptScope(branchId, returnId);
      if (!scope.branchId || !scope.entityId)
        throw new Error('Branch and return are required.');
      const bodyKey = payload?.idempotency_key?.trim();
      if (
        bodyKey &&
        idempotencyKey?.trim() &&
        bodyKey !== idempotencyKey.trim()
      )
        throw new Error('Conflicting idempotency keys.');
      const request: SettleSalesReturnRefundRequest = {
        refund_method: payload?.refund_method ?? 'CASH',
        note: payload?.note ?? null,
      };
      const explicitKey = bodyKey || idempotencyKey?.trim();
      const identity = JSON.stringify([scope, request, explicitKey]);
      if (active.current) {
        if (active.current.identity === identity) return active.current.result;
        throw new SalesReturnAttemptConflictError(
          'Resolve the pending refund before submitting another.'
        );
      }
      const result = submitReturnAttempt(
        scope,
        JSON.stringify(request),
        async (key) => {
          const settled = await settleSalesReturnRefund(
            scope.entityId,
            request,
            { idempotencyKey: key }
          );
          if (settled.branch_id !== scope.branchId)
            throw new SalesReturnAttemptConflictError(
              'Settlement branch could not be verified.'
            );
          return settled;
        },
        explicitKey,
        undefined,
        'Resolve the pending refund before submitting another.'
      ).then(async (data) => {
        await invalidateSettledRefund(queryClient, data, variables);
        return data;
      });
      active.current = { identity, result };
      try {
        return await result;
      } finally {
        if (active.current?.result === result) active.current = null;
      }
    },
  });
}

import { useRef } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useAuth } from '../../../hooks/useAuth';
import {
  getStableAttemptKey,
  getStableMapAttemptKey,
  type AttemptKeyRecord,
} from '../../../lib/api/idempotency';
import { posSessionStorage } from '../../../lib/api/posSessionStorage';
import { invalidateInventoryMutationQueries } from '../../../lib/inventoryCache';
import type {
  CreateInventoryAdjustmentRequest,
  CreateInventoryLocationRequest,
  UpdateInventoryLocationRequest,
} from '../../../types/api';
import {
  createInventoryAdjustment,
  createInventoryLocation,
  patchInventoryLocation,
} from '../api/inventoryApi';
import { inventoryKeys } from './inventoryKeys';

const ADJUSTMENT_CREATE_OPERATION = 'inventory:adjustments:create';

export interface CreateInventoryLocationVariables {
  payload: CreateInventoryLocationRequest;
  idempotencyKey?: string;
}

export function useCreateInventoryLocationMutation() {
  const queryClient = useQueryClient();
  const attemptRef = useRef<AttemptKeyRecord | null>(null);

  return useMutation({
    mutationFn: ({
      payload,
      idempotencyKey,
    }: CreateInventoryLocationVariables) =>
      createInventoryLocation(payload, {
        idempotencyKey: getStableAttemptKey(
          attemptRef,
          JSON.stringify(payload),
          idempotencyKey
        ),
      }),
    onSuccess: async () => {
      attemptRef.current = null;
      await queryClient.invalidateQueries({
        queryKey: inventoryKeys.locationLists(),
      });
    },
  });
}

export interface PatchInventoryLocationVariables {
  locationId: string;
  payload: UpdateInventoryLocationRequest;
  idempotencyKey?: string;
}

export function usePatchInventoryLocationMutation() {
  const queryClient = useQueryClient();
  const attemptMapRef = useRef<Map<string, AttemptKeyRecord>>(new Map());

  return useMutation({
    mutationFn: ({
      locationId,
      payload,
      idempotencyKey,
    }: PatchInventoryLocationVariables) => {
      const normalizedId = locationId.trim();
      return patchInventoryLocation(normalizedId, payload, {
        idempotencyKey: getStableMapAttemptKey(
          attemptMapRef.current,
          normalizedId,
          JSON.stringify({ locationId: normalizedId, payload }),
          idempotencyKey
        ),
      });
    },
    onSuccess: async (_data, variables) => {
      attemptMapRef.current.delete(variables.locationId.trim());
      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: inventoryKeys.locationLists(),
        }),
        queryClient.invalidateQueries({
          queryKey: inventoryKeys.balanceLists(),
        }),
        queryClient.invalidateQueries({
          queryKey: inventoryKeys.summaries(),
        }),
      ]);
    },
  });
}

export interface CreateInventoryAdjustmentVariables {
  payload: CreateInventoryAdjustmentRequest;
  idempotencyKey?: string;
}

export function useCreateInventoryAdjustmentMutation() {
  const queryClient = useQueryClient();
  const { currentUser, runtime } = useAuth();
  const attemptRef = useRef<AttemptKeyRecord | null>(null);

  return useMutation({
    mutationFn: ({
      payload,
      idempotencyKey,
    }: CreateInventoryAdjustmentVariables) => {
      const signature = JSON.stringify(payload);
      const explicitKey = idempotencyKey?.trim();
      const branchId = payload.branch_id?.trim() ?? '';
      let resolvedKey: string;
      if (explicitKey) {
        resolvedKey = explicitKey;
      } else if (runtime === 'BranchLocal' && branchId) {
        resolvedKey = posSessionStorage.getOrCreatePendingAttempt({
          branchId,
          operation: ADJUSTMENT_CREATE_OPERATION,
          entityId: null,
          signature,
          userId: currentUser?.user_id,
          organizationId: currentUser?.organization_id,
        }).idempotencyKey;
      } else {
        resolvedKey = getStableAttemptKey(attemptRef, signature);
      }
      return createInventoryAdjustment(payload, {
        idempotencyKey: resolvedKey,
      });
    },
    onSuccess: async (_data, variables) => {
      attemptRef.current = null;
      const branchId = variables.payload.branch_id?.trim() ?? '';
      if (runtime === 'BranchLocal' && branchId) {
        posSessionStorage.clearPendingAttempt({
          branchId,
          operation: ADJUSTMENT_CREATE_OPERATION,
          entityId: null,
          userId: currentUser?.user_id,
          organizationId: currentUser?.organization_id,
        });
      }
      await invalidateInventoryMutationQueries(queryClient);
    },
  });
}

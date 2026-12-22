/**
 * Pharmacy ERP — Shared TanStack Query Client
 *
 * The single QueryClient for the whole app (STRUCTURE.md: `lib/queryClient.ts`).
 * Every server-data default lives here; screens never override retry/staleTime.
 *
 * Retry policy: a 4xx is the server's final answer (the request itself was wrong),
 * so it is never retried. Network and 5xx failures are retried a couple of times.
 * Mutations are never retried automatically: a write is retried by the user, with
 * the same `Idempotency-Key`, so the backend can replay it safely.
 */

import axios from 'axios';
import { tokenStorage } from './auth/tokenStorage';
import type { ApiNodeTarget } from '../types/ui';
import { QueryClient, type DefaultOptions } from '@tanstack/react-query';
import { ApiClientError } from './api/client';

const CLIENT_ERROR_MIN_STATUS = 400;
const CLIENT_ERROR_MAX_STATUS = 499;
const NETWORK_RETRY_LIMIT = 2;
const DEFAULT_STALE_TIME_MS = 30_000;

/**
 * Extracts the HTTP status of an error, whether it is the normalized
 * `ApiClientError` or a raw transport error that still carries a status.
 */
const getErrorStatus = (error: unknown): number | null => {
  if (error instanceof ApiClientError) {
    return error.status ?? null;
  }

  if (axios.isAxiosError(error)) {
    return error.response?.status ?? error.status ?? null;
  }

  if (typeof error !== 'object' || error === null || !('status' in error)) {
    return null;
  }

  const status: unknown = error.status;
  return typeof status === 'number' ? status : null;
};

/**
 * True when the error is a 4xx answer from the backend.
 */
export const isClientError = (error: unknown): boolean => {
  const status = getErrorStatus(error);
  return (
    status !== null &&
    status >= CLIENT_ERROR_MIN_STATUS &&
    status <= CLIENT_ERROR_MAX_STATUS
  );
};

// Browser connectivity does not tell us whether the branch server is reachable.
function optionsForNode(node: ApiNodeTarget): DefaultOptions {
  const networkMode = node === 'branchLocal' ? 'always' : 'online';
  return {
    queries: {
      networkMode,
      // 'always' otherwise disables automatic recovery of stale and failed reads.
      refetchOnReconnect: true,
      retry: (failureCount, error) => {
        if (
          error instanceof ApiClientError &&
          error.code === 'INVALID_RESPONSE'
        ) {
          return false;
        }
        if (isClientError(error)) {
          return false;
        }

        return failureCount < NETWORK_RETRY_LIMIT;
      },
      staleTime: DEFAULT_STALE_TIME_MS,
      // A POS terminal is shared and its window focus events are noisy.
      refetchOnWindowFocus: false,
    },
    mutations: { networkMode, retry: false },
  };
}
export const queryClient = new QueryClient({
  defaultOptions: optionsForNode(tokenStorage.getActiveNode()),
});
export function configureQueryNetwork(node: ApiNodeTarget): void {
  queryClient.setDefaultOptions(optionsForNode(node));
}

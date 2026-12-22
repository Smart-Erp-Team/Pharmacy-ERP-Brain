/**
 * Pharmacy ERP — Canonical Capabilities API & TanStack Query Hook
 *
 * Fetches `GET /api/v1/canonical/capabilities` to determine the active backend
 * ERP stage (1, 2 or 3), runtime mode (`Cloud` vs `BranchLocal`), and supported
 * canonical reads/writes.
 *
 * Server state stays exclusively in TanStack Query (never copied into Zustand).
 */

import {
  keepPreviousData,
  useQuery,
  type UseQueryResult,
} from '@tanstack/react-query';
import { apiClient, toInvalidResponseError } from '../api/client';
import {
  ContractValidationError,
  normalizeCanonicalCapabilities,
} from '../api/normalizers';
import type { NormalizedCanonicalCapabilities } from '../../types/api';

const CAPABILITIES_ENDPOINT = '/canonical/capabilities';

export const capabilitiesKeys = {
  all: ['canonical', 'capabilities'] as const,
};

/**
 * Fetches and runtime-validates `GET /api/v1/canonical/capabilities`.
 * Wraps contract schema mismatches into `ApiClientError` (`INVALID_RESPONSE`).
 */
export async function fetchCanonicalCapabilities(): Promise<NormalizedCanonicalCapabilities> {
  const response = await apiClient.get<unknown>(CAPABILITIES_ENDPOINT);

  try {
    return normalizeCanonicalCapabilities(response.data, CAPABILITIES_ENDPOINT);
  } catch (error: unknown) {
    if (error instanceof ContractValidationError) {
      throw toInvalidResponseError(error, response.status);
    }
    throw error;
  }
}

export interface UseCapabilitiesQueryOptions {
  readonly enabled?: boolean;
}

/**
 * TanStack Query v5 hook for server canonical capabilities.
 * Uses the central `queryClient` defaults for caching and retry policy.
 */
export function useCapabilitiesQuery(
  options?: UseCapabilitiesQueryOptions
): UseQueryResult<NormalizedCanonicalCapabilities, Error> {
  return useQuery<NormalizedCanonicalCapabilities, Error>({
    queryKey: capabilitiesKeys.all,
    queryFn: fetchCanonicalCapabilities,
    enabled: options?.enabled,
    staleTime: 5 * 60_000,
    placeholderData: keepPreviousData,
  });
}

/**
 * Pharmacy ERP — Auth Service (Stage 1)
 *
 * Communicates with backend authentication endpoints defined in Stage 1 contracts.
 * Validates responses via runtime normalizers and persists tokens + organization
 * code strictly through `tokenStorage`.
 */

import { CanceledError } from 'axios';
import {
  ApiClientError,
  apiClient,
  resolveApiBaseUrl,
} from '../../../lib/api/client';
import {
  buildMutationConfig,
  type MutationRequestOptions,
} from '../../../lib/api/idempotency';
import {
  ContractValidationError,
  normalizeCurrentUser,
  normalizeLoginResponse,
} from '../../../lib/api/normalizers';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import type {
  ChangePasswordRequest,
  LoginRequest,
  LogoutRequest,
  NormalizedCurrentUser,
  NormalizedLoginResponse,
} from '../../../types/api';
import type { ApiNodeTarget } from '../../../types/ui';

function rethrowNormalizedError(error: unknown, status?: number): never {
  if (error instanceof ContractValidationError) {
    throw new ApiClientError(
      {
        code: 'INVALID_RESPONSE',
        message: error.message,
      },
      status
    );
  }
  throw error;
}

export const authService = {
  /**
   * Authenticate with organization code, username, and password.
   * Normalizes `LoginResponse` and persists tokens + organization code.
   */
  async login(
    credentials: LoginRequest,
    signal?: AbortSignal
  ): Promise<NormalizedLoginResponse> {
    const node = tokenStorage.getActiveNode();
    const generation = tokenStorage.getSessionGeneration(node);
    const response = await apiClient.post<unknown>('/auth/login', credentials, {
      signal,
    });
    if (
      signal?.aborted ||
      node !== tokenStorage.getActiveNode() ||
      generation !== tokenStorage.getSessionGeneration(node)
    )
      throw new CanceledError();

    let normalized: NormalizedLoginResponse;
    try {
      normalized = normalizeLoginResponse(response.data, '/auth/login');
    } catch (error: unknown) {
      rethrowNormalizedError(error, response.status);
    }

    tokenStorage.setTokens(
      normalized.access_token,
      normalized.refresh_token,
      node
    );
    tokenStorage.setOrganizationCode(
      credentials.organization_code.trim(),
      node
    );
    return normalized;
  },

  /**
   * Retrieve authoritative flat `CurrentUserDto` for the active session
   * (or an explicit node target without flipping active node storage).
   */
  async getCurrentUser(options?: {
    node?: ApiNodeTarget;
    signal?: AbortSignal;
  }): Promise<NormalizedCurrentUser> {
    const node = options?.node;
    const response = await apiClient.get<unknown>('/auth/me', {
      ...(node
        ? {
            baseURL: resolveApiBaseUrl(node),
            _sessionNode: node,
          }
        : {}),
      ...(options?.signal ? { signal: options.signal } : {}),
    });

    try {
      return normalizeCurrentUser(response.data, '/auth/me');
    } catch (error: unknown) {
      rethrowNormalizedError(error, response.status);
    }
  },

  /**
   * Revoke current refresh token family and clear local session storage.
   *
   * Stage 1 contract (`contracts/FRONTEND.md §3.1 & §5.3`):
   * - `LogoutRequest.refresh_token` is required (`minLength: 1`), so only call
   *   `POST /auth/logout` when a non-empty refresh token is present.
   * - `POST /auth/logout` is exempt from `Idempotency-Key`.
   */
  async logout(node?: ApiNodeTarget): Promise<void> {
    const targetNode = node ?? tokenStorage.getActiveNode();
    const refreshToken = tokenStorage.getRefreshToken(targetNode);
    try {
      if (refreshToken && refreshToken.trim().length > 0) {
        const payload: LogoutRequest = { refresh_token: refreshToken };
        await apiClient.post('/auth/logout', payload, {
          baseURL: resolveApiBaseUrl(targetNode),
          _sessionNode: targetNode,
        });
      }
    } finally {
      tokenStorage.clearTokens(targetNode);
    }
  },

  /**
   * Self-service password change for the authenticated user (Cloud-only).
   * Returns 204 No Content and requires an `Idempotency-Key` header.
   */
  async changePassword(
    payload: ChangePasswordRequest,
    options?: MutationRequestOptions
  ): Promise<void> {
    await apiClient.post(
      '/auth/change-password',
      payload,
      buildMutationConfig(options)
    );
  },
};

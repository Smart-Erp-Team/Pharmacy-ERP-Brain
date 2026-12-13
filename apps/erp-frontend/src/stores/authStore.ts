/**
 * Pharmacy ERP — Global Auth Store (Zustand v5)
 *
 * Single authority for managing client authentication state and user context.
 * Follows STRUCTURE.md: stores/authStore.ts.
 */

import axios from 'axios';
import { create } from 'zustand';
import { authService } from '../features/auth/api/authService';
import { ApiClientError, syncApiClientBaseUrl } from '../lib/api/client';
import { posSessionStorage } from '../lib/api/posSessionStorage';
import { isAllowedBranch } from '../lib/auth/permissions';
import { tokenStorage } from '../lib/auth/tokenStorage';
import { notifySessionEnd } from '../lib/auth/sessionEvents';
import { queryClient } from '../lib/queryClient';
import type { CurrentUser, LoginRequest } from '../types/api';
import type { ApiNodeTarget } from '../types/ui';
import { useCartStore } from './cartStore';

const DEFAULT_SESSION_INIT_ERROR =
  'Unable to reach the server to restore your session.';

function clearPosSessionState(options?: { preserveRefunds: boolean }): void {
  useCartStore.getState().clearCart();
  useCartStore.getState().setScope(null, null);
  posSessionStorage.clearAllPosSessionStorage(options);
}

function resolveInitialBranchId(userContext: CurrentUser): string | null {
  if (userContext.branch_scope === 'ASSIGNED') {
    return userContext.branch_ids[0] ?? null;
  }
  return null;
}

function reconcileActiveBranchId(
  userContext: CurrentUser,
  currentActiveBranchId: string | null
): string | null {
  if (userContext.branch_scope === 'ASSIGNED') {
    if (
      currentActiveBranchId !== null &&
      userContext.branch_ids.includes(currentActiveBranchId)
    ) {
      return currentActiveBranchId;
    }
    return userContext.branch_ids[0] ?? null;
  }
  return currentActiveBranchId;
}

function isDefinitiveAuthRejection(error: unknown): boolean {
  if (error instanceof ApiClientError) {
    return error.status === 401 || error.status === 403;
  }
  if (axios.isAxiosError(error)) {
    const status = error.response?.status;
    return status === 401 || status === 403;
  }
  return false;
}

export interface AuthState {
  activeNode: ApiNodeTarget;
  currentUser: CurrentUser | null;
  organizationCode: string | null;
  activeBranchId: string | null;
  isAuthenticated: boolean;
  isInitializing: boolean;
  initError: string | null;
  login: (credentials: LoginRequest) => Promise<void>;
  logout: () => Promise<void>;
  initialize: () => Promise<void>;
  switchNode: (target: ApiNodeTarget) => Promise<void>;
  refreshCurrentUser: () => Promise<void>;
  syncCurrentUser: (user: CurrentUser) => void;
  setActiveBranch: (branchId: string | null) => void;
  resetSession: () => void;
}

async function hydrateSession(
  set: (state: Partial<AuthState>) => void,
  expectedNode: ApiNodeTarget
) {
  try {
    const user = await authService.getCurrentUser();
    if (tokenStorage.getActiveNode() !== expectedNode) {
      return;
    }
    set({
      activeNode: expectedNode,
      currentUser: user,
      organizationCode: tokenStorage.getOrganizationCode(expectedNode),
      activeBranchId: resolveInitialBranchId(user),
      isAuthenticated: true,
      isInitializing: false,
      initError: null,
    });
  } catch (error) {
    if (tokenStorage.getActiveNode() !== expectedNode) {
      return;
    }
    const rejected = isDefinitiveAuthRejection(error);
    if (rejected) {
      tokenStorage.clearTokens(expectedNode);
      clearPosSessionState();
      queryClient.clear();
    }
    set({
      activeNode: expectedNode,
      currentUser: null,
      organizationCode: null,
      activeBranchId: null,
      isAuthenticated: false,
      isInitializing: false,
      initError: rejected
        ? null
        : error instanceof Error && error.message.trim()
          ? error.message
          : DEFAULT_SESSION_INIT_ERROR,
    });
    throw error;
  }
}

let inFlightLogin: Promise<void> | null = null;

export const useAuthStore = create<AuthState>()((set, get) => ({
  activeNode: tokenStorage.getActiveNode(),
  currentUser: null,
  organizationCode: null,
  activeBranchId: null,
  isAuthenticated: false,
  isInitializing: true,
  initError: null,

  login: (credentials: LoginRequest): Promise<void> => {
    if (inFlightLogin !== null) {
      return inFlightLogin;
    }

    const pending: Promise<void> = (async () => {
      const targetNode = tokenStorage.getActiveNode();
      syncApiClientBaseUrl(targetNode);
      // 1. Authenticate with credentials and store tokens + organization code
      await authService.login(credentials);

      await hydrateSession(set, targetNode);
    })().finally(() => {
      if (inFlightLogin === pending) {
        inFlightLogin = null;
      }
    });

    inFlightLogin = pending;
    return pending;
  },

  logout: async () => {
    try {
      await authService.logout();
    } catch (error: unknown) {
      console.warn(
        'Logout API call failed, proceeding to clear local session',
        error
      );
    } finally {
      // Drops the tokens, the cached server data and the session flags, so the
      // next user never sees the previous user's data.
      get().resetSession();
      notifySessionEnd('logout');
    }
  },

  initialize: async () => {
    const activeNode = tokenStorage.getActiveNode();
    syncApiClientBaseUrl(activeNode);
    set({ activeNode, isInitializing: true, initError: null });

    const token = tokenStorage.getAccessToken(activeNode);

    if (!token) {
      set({
        activeNode,
        currentUser: null,
        organizationCode: null,
        activeBranchId: null,
        isAuthenticated: false,
        isInitializing: false,
        initError: null,
      });
      return;
    }

    try {
      await hydrateSession(set, activeNode);
    } catch (error) {
      console.warn('Failed to restore auth session from storage', error);
    }
  },

  switchNode: async (target: ApiNodeTarget) => {
    if (
      target === get().activeNode &&
      tokenStorage.getActiveNode() === target
    ) {
      syncApiClientBaseUrl(target);
      return;
    }

    await queryClient.cancelQueries();
    queryClient.clear();
    clearPosSessionState();
    tokenStorage.setActiveNode(target);
    syncApiClientBaseUrl(target);

    set({
      activeNode: target,
      currentUser: null,
      organizationCode: null,
      activeBranchId: null,
      isAuthenticated: false,
      isInitializing: true,
      initError: null,
    });

    await get().initialize();
  },

  refreshCurrentUser: async () => {
    const { currentUser, activeNode, isAuthenticated } = get();
    if (
      !isAuthenticated ||
      !currentUser ||
      tokenStorage.getActiveNode() !== activeNode
    )
      return;
    const generation = tokenStorage.getSessionGeneration(activeNode);
    const stillCurrent = () =>
      get().currentUser === currentUser &&
      get().activeNode === activeNode &&
      tokenStorage.getActiveNode() === activeNode &&
      tokenStorage.getSessionGeneration(activeNode) === generation;
    let user: CurrentUser;
    try {
      user = await authService.getCurrentUser();
    } catch (error) {
      // Only a definitive rejection of this session ends it. A transport error is recoverable.
      if (stillCurrent() && isDefinitiveAuthRejection(error))
        get().resetSession();
      throw error;
    }
    if (!stillCurrent()) return;
    if (
      user.user_id !== currentUser.user_id ||
      user.organization_id !== currentUser.organization_id ||
      user.runtime_mode !== currentUser.runtime_mode
    )
      throw new Error('The refreshed user does not match the current session.');
    get().syncCurrentUser(user);
  },

  syncCurrentUser: (user: CurrentUser) => {
    const state = get();
    if (!state.isAuthenticated) return;

    const nextActiveBranchId = reconcileActiveBranchId(
      user,
      state.activeBranchId
    );
    if (nextActiveBranchId !== state.activeBranchId) {
      clearPosSessionState();
    }

    set({
      currentUser: user,
      activeBranchId: nextActiveBranchId,
      isAuthenticated: true,
      initError: null,
    });
  },

  setActiveBranch: (branchId: string | null) => {
    const { currentUser, activeBranchId } = get();
    if (!currentUser) {
      return;
    }
    if (branchId === null) {
      if (currentUser.branch_scope === 'ALL' && activeBranchId !== null) {
        clearPosSessionState({ preserveRefunds: true });
        set({ activeBranchId: null });
      }
      return;
    }
    if (isAllowedBranch(currentUser, branchId) && branchId !== activeBranchId) {
      clearPosSessionState({ preserveRefunds: true });
      set({ activeBranchId: branchId });
    }
  },

  /**
   * Ends the local session: clears the tokens, POS cart/session storage,
   * empties the TanStack Query cache, and resets the session flags.
   * Performs no API call.
   */
  resetSession: () => {
    tokenStorage.clearTokens();
    clearPosSessionState();
    queryClient.clear();
    set({
      currentUser: null,
      organizationCode: null,
      activeBranchId: null,
      isAuthenticated: false,
      isInitializing: false,
      initError: null,
    });
  },
}));

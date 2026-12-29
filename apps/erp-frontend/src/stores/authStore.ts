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
import {
  formatTransportErrorMessage,
  getServerSupportTraceId,
} from '../lib/api/errorFormatting';
import { posSessionStorage } from '../lib/api/posSessionStorage';
import { BRAIN_CACHE_ROOT } from '../lib/brainCache';
import { isAllowedBranch } from '../lib/auth/permissions';
import { tokenStorage } from '../lib/auth/tokenStorage';
import { notifySessionEnd } from '../lib/auth/sessionEvents';
import { configureQueryNetwork, queryClient } from '../lib/queryClient';
import type { CurrentUser, LoginRequest } from '../types/api';
import type { ApiNodeTarget } from '../types/ui';
import { useCartStore } from './cartStore';

const DEFAULT_SESSION_INIT_ERROR =
  'Unable to reach the server to restore your session.';

function configureSessionNode(node: ApiNodeTarget): void {
  configureQueryNetwork(node);
  syncApiClientBaseUrl(node);
}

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

function hasSameBranchIds(
  left: readonly string[],
  right: readonly string[]
): boolean {
  if (left.length !== right.length) {
    return false;
  }
  const leftSet = new Set(left);
  const rightSet = new Set(right);
  if (leftSet.size !== rightSet.size) {
    return false;
  }
  for (const id of leftSet) {
    if (!rightSet.has(id)) {
      return false;
    }
  }
  return true;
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
  isSwitchingNode: boolean;
  initError: string | null;
  initSupportRef?: string;
  login: (credentials: LoginRequest) => Promise<void>;
  logout: () => Promise<void>;
  initialize: () => Promise<void>;
  switchNode: (target: ApiNodeTarget) => Promise<void>;
  refreshCurrentUser: () => Promise<void>;
  syncCurrentUser: (user: CurrentUser) => void;
  setActiveBranch: (branchId: string | null) => void;
  resetSession: (targetNode?: ApiNodeTarget) => void;
}

let inFlightLogin: Promise<void> | null = null;
let restoring: Promise<void> | null = null;
let sessionRequest = new AbortController();

function cancelSessionRequests() {
  sessionRequest.abort();
  sessionRequest = new AbortController();
  inFlightLogin = null;
  restoring = null;
}

async function hydrateSession(
  set: (state: Partial<AuthState>) => void,
  expectedNode: ApiNodeTarget
) {
  const { signal } = sessionRequest;
  const generation = tokenStorage.getSessionGeneration(expectedNode);
  const isStale = () =>
    signal.aborted ||
    tokenStorage.getActiveNode() !== expectedNode ||
    tokenStorage.getSessionGeneration(expectedNode) !== generation;
  try {
    const user = await authService.getCurrentUser();
    if (isStale()) throw new axios.CanceledError();
    const nextOwner = user.organization_id
      ? `${user.organization_id}:${user.user_id}`
      : user.user_id;
    const previousOwner = posSessionStorage.getSessionOwner();
    if (previousOwner !== null && previousOwner !== nextOwner) {
      clearPosSessionState();
    }
    posSessionStorage.setSessionOwner(user.user_id, user.organization_id);
    set({
      activeNode: expectedNode,
      currentUser: user,
      organizationCode: tokenStorage.getOrganizationCode(expectedNode),
      activeBranchId: resolveInitialBranchId(user),
      isAuthenticated: true,
      isInitializing: false,
      initSupportRef: undefined,
      initError: null,
    });
  } catch (error) {
    if (isStale()) {
      // The client can expire tokens before the session-end listener is mounted.
      if (
        !signal.aborted &&
        tokenStorage.getActiveNode() === expectedNode &&
        !tokenStorage.getAccessToken(expectedNode)
      ) {
        set({
          currentUser: null,
          organizationCode: null,
          activeBranchId: null,
          isAuthenticated: false,
          isInitializing: false,
          initError: null,
          initSupportRef: undefined,
        });
      }
      throw new axios.CanceledError();
    }
    const rejected = isDefinitiveAuthRejection(error);
    if (rejected) {
      tokenStorage.clearTokens(expectedNode);
      clearPosSessionState();
      void queryClient.cancelQueries();
      queryClient.clear();
    }
    set({
      activeNode: expectedNode,
      currentUser: null,
      organizationCode: null,
      activeBranchId: null,
      isAuthenticated: false,
      isInitializing: false,
      initSupportRef: rejected ? undefined : getServerSupportTraceId(error),
      initError: rejected
        ? null
        : formatTransportErrorMessage(error, DEFAULT_SESSION_INIT_ERROR),
    });
    throw error;
  }
}

const initialActiveNode = tokenStorage.getActiveNode();

export const useAuthStore = create<AuthState>()((set, get) => ({
  activeNode: initialActiveNode,
  currentUser: null,
  organizationCode: null,
  activeBranchId: null,
  isAuthenticated: false,
  isInitializing: Boolean(tokenStorage.getAccessToken(initialActiveNode)),
  isSwitchingNode: false,
  initSupportRef: undefined,
  initError: null,

  login: (credentials: LoginRequest): Promise<void> => {
    if (inFlightLogin !== null) {
      return inFlightLogin;
    }

    cancelSessionRequests();
    clearPosSessionState();
    void queryClient.cancelQueries();
    const { signal } = sessionRequest;
    const pending: Promise<void> = (async () => {
      const targetNode = tokenStorage.getActiveNode();
      configureSessionNode(targetNode);
      // 1. Authenticate with credentials and store tokens + organization code
      await authService.login(credentials, signal);
      if (signal.aborted) throw new axios.CanceledError();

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
    const targetNode = tokenStorage.getActiveNode();
    try {
      await authService.logout(targetNode);
    } catch (error: unknown) {
      console.warn(
        'Logout API call failed, proceeding to clear local session',
        error
      );
    } finally {
      // Drops the tokens, the cached server data and the session flags for the
      // targeted node without disturbing a tab that already switched nodes.
      if (tokenStorage.getActiveNode() === targetNode) {
        get().resetSession(targetNode);
        notifySessionEnd('logout', targetNode);
      }
    }
  },

  initialize: async () => {
    const activeNode = tokenStorage.getActiveNode();
    if (restoring && get().activeNode === activeNode) return restoring;
    configureSessionNode(activeNode);

    const token = tokenStorage.getAccessToken(activeNode);

    if (!token) {
      set({
        activeNode,
        currentUser: null,
        organizationCode: null,
        activeBranchId: null,
        isAuthenticated: false,
        isInitializing: false,
        initSupportRef: undefined,
        initError: null,
      });
      return;
    }

    set({
      activeNode,
      isInitializing: true,
      initSupportRef: undefined,
      initError: null,
    });

    const pending = hydrateSession(set, activeNode)
      .catch((error) => {
        if (!axios.isCancel(error))
          console.warn('Failed to restore auth session from storage', error);
      })
      .finally(() => {
        if (restoring === pending) restoring = null;
      });
    restoring = pending;
    return pending;
  },

  switchNode: async (target: ApiNodeTarget) => {
    const isAlreadyOnTarget =
      target === get().activeNode && tokenStorage.getActiveNode() === target;
    if (isAlreadyOnTarget && !get().isSwitchingNode) {
      configureSessionNode(target);
      return;
    }
    if (isAlreadyOnTarget && get().isSwitchingNode) {
      cancelSessionRequests();
      configureSessionNode(target);
      set({ isSwitchingNode: false });
      return;
    }

    const previousNode = tokenStorage.getActiveNode();
    const targetToken = tokenStorage.getAccessToken(target);

    cancelSessionRequests();
    set({ isSwitchingNode: true, initError: null, initSupportRef: undefined });

    if (!targetToken) {
      await queryClient.cancelQueries();
      tokenStorage.setActiveNode(target);
      configureSessionNode(target);
      clearPosSessionState();
      set({
        activeNode: target,
        currentUser: null,
        organizationCode: null,
        activeBranchId: null,
        isAuthenticated: false,
        isInitializing: false,
        isSwitchingNode: false,
        initSupportRef: undefined,
        initError: null,
      });
      queryClient.clear();
      return;
    }

    const { signal } = sessionRequest;
    const generation = tokenStorage.getSessionGeneration(target);

    const isStale = () =>
      signal.aborted ||
      tokenStorage.getActiveNode() !== previousNode ||
      tokenStorage.getSessionGeneration(target) !== generation;

    try {
      // Probe target node WITHOUT flipping activeNode storage or wiping visible UI/cache first.
      const user = await authService.getCurrentUser({ node: target, signal });
      if (isStale()) return;

      await queryClient.cancelQueries();
      if (isStale()) return;

      // Commit node switch, storage, POS reset, auth state, and cache reset in one tick.
      tokenStorage.setActiveNode(target);
      configureSessionNode(target);
      clearPosSessionState();
      posSessionStorage.setSessionOwner(user.user_id, user.organization_id);
      set({
        activeNode: target,
        currentUser: user,
        organizationCode: tokenStorage.getOrganizationCode(target),
        activeBranchId: resolveInitialBranchId(user),
        isAuthenticated: true,
        isInitializing: false,
        isSwitchingNode: false,
        initSupportRef: undefined,
        initError: null,
      });
      queryClient.clear();
    } catch (error) {
      if (axios.isCancel(error) || isStale()) {
        return;
      }
      // Target node token failed to validate; transition atomically to target login/recovery state.
      const rejected = isDefinitiveAuthRejection(error);
      if (rejected) {
        tokenStorage.clearTokens(target);
      }
      await queryClient.cancelQueries();
      tokenStorage.setActiveNode(target);
      configureSessionNode(target);
      clearPosSessionState();
      set({
        activeNode: target,
        currentUser: null,
        organizationCode: null,
        activeBranchId: null,
        isAuthenticated: false,
        isInitializing: false,
        isSwitchingNode: false,
        initSupportRef: rejected ? undefined : getServerSupportTraceId(error),
        initError: rejected
          ? null
          : formatTransportErrorMessage(error, DEFAULT_SESSION_INIT_ERROR),
      });
      queryClient.clear();
    }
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
        get().resetSession(activeNode);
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

    const previousUser = state.currentUser;
    const accessContextChanged =
      previousUser !== null &&
      (previousUser.organization_id !== user.organization_id ||
        previousUser.role !== user.role ||
        previousUser.branch_scope !== user.branch_scope ||
        !hasSameBranchIds(previousUser.branch_ids, user.branch_ids));

    const nextActiveBranchId = reconcileActiveBranchId(
      user,
      state.activeBranchId
    );
    if (nextActiveBranchId !== state.activeBranchId) {
      clearPosSessionState();
    }

    if (accessContextChanged) {
      queryClient.removeQueries({ queryKey: BRAIN_CACHE_ROOT });
    }

    set({
      currentUser: user,
      activeBranchId: nextActiveBranchId,
      isAuthenticated: true,
      initSupportRef: undefined,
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
  resetSession: (targetNode?: ApiNodeTarget) => {
    const node = targetNode ?? tokenStorage.getActiveNode();
    if (tokenStorage.getActiveNode() !== node) {
      tokenStorage.clearTokens(node);
      return;
    }
    cancelSessionRequests();
    tokenStorage.clearTokens(node);
    clearPosSessionState();
    void queryClient.cancelQueries();
    queryClient.clear();
    set({
      currentUser: null,
      organizationCode: null,
      activeBranchId: null,
      isAuthenticated: false,
      isInitializing: false,
      isSwitchingNode: false,
      initSupportRef: undefined,
      initError: null,
    });
  },
}));

/**
 * Pharmacy ERP — Auth Hook
 *
 * The single entry point components use to read the session and to ask whether
 * something is allowed. Components never read the Zustand store directly and
 * never compare role strings themselves (skill `routing-auth`).
 */

import { useMemo } from 'react';
import { useAuthStore, type AuthState } from '../stores/authStore';
import {
  hasAnyRole,
  hasPermission,
  hasRole,
  isAllowedBranch,
  isAllowedRuntime,
} from '../lib/auth/permissions';
import { tokenStorage } from '../lib/auth/tokenStorage';
import type {
  BranchScope,
  CurrentUser,
  PermissionScope,
  Role,
  RuntimeMode,
} from '../types/api';
import type { ApiNodeTarget } from '../types/ui';

export interface UseAuthResult {
  activeNode: ApiNodeTarget;
  currentUser: CurrentUser | null;
  organizationCode: string | null;
  activeBranchId: string | null;
  isAuthenticated: boolean;
  isInitializing: boolean;
  isSwitchingNode: boolean;
  initError: string | null;
  runtime: RuntimeMode | null;
  branchScope: BranchScope | null;
  branchIds: readonly string[];
  roles: readonly Role[];
  scopes: readonly PermissionScope[];
  login: AuthState['login'];
  logout: () => Promise<void>;
  resetSession: AuthState['resetSession'];
  switchNode: (target: ApiNodeTarget) => Promise<void>;
  setActiveBranch: (branchId: string | null) => void;
  hasNodeSession: (target: ApiNodeTarget) => boolean;
  getInitError: () => string | null;
  getIsAuthenticated: () => boolean;
  hasRole: (role: Role) => boolean;
  hasAnyRole: (requiredRoles: readonly Role[]) => boolean;
  can: (scope: PermissionScope) => boolean;
  canAccessRuntime: (allowedRuntimes: readonly RuntimeMode[]) => boolean;
  canAccessBranch: (branchId: string) => boolean;
}

export function useAuth(): UseAuthResult {
  const activeNode = useAuthStore((state) => state.activeNode);
  const currentUser = useAuthStore((state) => state.currentUser);
  const organizationCode = useAuthStore((state) => state.organizationCode);
  const activeBranchId = useAuthStore((state) => state.activeBranchId);
  const isAuthenticated = useAuthStore((state) => state.isAuthenticated);
  const isInitializing = useAuthStore((state) => state.isInitializing);
  const isSwitchingNode = useAuthStore((state) => state.isSwitchingNode);
  const initError = useAuthStore((state) => state.initError);
  const login = useAuthStore((state) => state.login);
  const logout = useAuthStore((state) => state.logout);
  const resetSession = useAuthStore((state) => state.resetSession);
  const switchNode = useAuthStore((state) => state.switchNode);
  const setActiveBranch = useAuthStore((state) => state.setActiveBranch);

  return useMemo<UseAuthResult>(() => {
    const roles: readonly Role[] = currentUser ? [currentUser.role] : [];
    const scopes: readonly PermissionScope[] = currentUser?.scopes ?? [];
    const runtime: RuntimeMode | null = currentUser?.runtime_mode ?? null;
    const branchScope: BranchScope | null = currentUser?.branch_scope ?? null;
    const branchIds: readonly string[] = currentUser?.branch_ids ?? [];

    return {
      activeNode,
      currentUser,
      organizationCode,
      activeBranchId,
      isAuthenticated,
      isInitializing,
      isSwitchingNode,
      initError,
      runtime,
      branchScope,
      branchIds,
      roles,
      scopes,
      login,
      logout,
      resetSession,
      switchNode,
      setActiveBranch,
      hasNodeSession: (target: ApiNodeTarget) =>
        Boolean(tokenStorage.getAccessToken(target)),
      getInitError: () => useAuthStore.getState().initError,
      getIsAuthenticated: () => useAuthStore.getState().isAuthenticated,
      hasRole: (role: Role) => hasRole(roles, role),
      hasAnyRole: (requiredRoles: readonly Role[]) =>
        hasAnyRole(roles, requiredRoles),
      can: (scope: PermissionScope) => hasPermission(scopes, scope),
      canAccessRuntime: (allowedRuntimes: readonly RuntimeMode[]) =>
        isAllowedRuntime(runtime, allowedRuntimes),
      canAccessBranch: (branchId: string) =>
        isAllowedBranch(currentUser, branchId),
    };
  }, [
    activeNode,
    currentUser,
    organizationCode,
    activeBranchId,
    isAuthenticated,
    isInitializing,
    isSwitchingNode,
    initError,
    login,
    logout,
    resetSession,
    switchNode,
    setActiveBranch,
  ]);
}

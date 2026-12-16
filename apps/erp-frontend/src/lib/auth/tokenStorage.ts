/**
 * Pharmacy ERP — Token Storage (Dual-Node Namespaced)
 *
 * The single authority for reading and writing auth tokens and the active
 * backend node preference to browser storage.
 * Follows STRUCTURE.md: lib/auth/tokenStorage.ts is the only file that touches storage.
 * - Auth tokens live in per-node `sessionStorage` namespaces (destroyed on tab close)
 *   to enforce security in shared-device POS environments and isolate Cloud vs BranchLocal sessions.
 * - Active node preference (`erp_active_node`) lives in `localStorage` with in-memory fallback,
 *   defaulting to `'cloud'`.
 * - Legacy un-namespaced Cloud keys (`erp_access_token`, `erp_refresh_token`, `erp_organization_code`)
 *   are read-fallback only when reading `'cloud'` and cleared on `clearTokens('cloud')`.
 */

import type { ApiNodeTarget } from '../../types/ui';

interface StorageLike {
  getItem: (key: string) => string | null;
  setItem: (key: string, value: string) => void;
  removeItem: (key: string) => void;
}

interface NodeTokenKeys {
  readonly accessToken: string;
  readonly refreshToken: string;
  readonly organizationCode: string;
}

const NODE_TOKEN_KEYS: Readonly<Record<ApiNodeTarget, NodeTokenKeys>> = {
  cloud: {
    accessToken: 'erp_cloud_access_token',
    refreshToken: 'erp_cloud_refresh_token',
    organizationCode: 'erp_cloud_organization_code',
  },
  branchLocal: {
    accessToken: 'erp_branch_local_access_token',
    refreshToken: 'erp_branch_local_refresh_token',
    organizationCode: 'erp_branch_local_organization_code',
  },
};

const LEGACY_CLOUD_KEYS: NodeTokenKeys = {
  accessToken: 'erp_access_token',
  refreshToken: 'erp_refresh_token',
  organizationCode: 'erp_organization_code',
};

const ACTIVE_NODE_KEY = 'erp_active_node';
const DEFAULT_ACTIVE_NODE: ApiNodeTarget = 'cloud';

// In-memory fallbacks for environments without browser storage (e.g. Node test runners)
const inMemorySessionStore = new Map<string, string>();
const inMemoryLocalStore = new Map<string, string>();

const isApiNodeTarget = (value: unknown): value is ApiNodeTarget =>
  value === 'cloud' || value === 'branchLocal';

const createMemoryStorage = (store: Map<string, string>): StorageLike => ({
  getItem: (key: string) => store.get(key) ?? null,
  setItem: (key: string, value: string) => {
    store.set(key, value);
  },
  removeItem: (key: string) => {
    store.delete(key);
  },
});

const getSessionStorage = (): StorageLike => {
  if (
    typeof window !== 'undefined' &&
    typeof window.sessionStorage !== 'undefined'
  ) {
    return window.sessionStorage;
  }
  return createMemoryStorage(inMemorySessionStore);
};

const getLocalStorage = (): StorageLike => {
  if (
    typeof window !== 'undefined' &&
    typeof window.localStorage !== 'undefined'
  ) {
    return window.localStorage;
  }
  return createMemoryStorage(inMemoryLocalStore);
};

const SIDEBAR_KEY = 'erp_sidebar_collapsed';

export function readSidebarPreference(): boolean {
  try {
    return (
      typeof window !== 'undefined' &&
      getLocalStorage().getItem(SIDEBAR_KEY) === 'true'
    );
  } catch {
    return false;
  }
}

export function saveSidebarPreference(collapsed: boolean): void {
  try {
    if (typeof window !== 'undefined')
      getLocalStorage().setItem(SIDEBAR_KEY, String(collapsed));
  } catch {
    // The rail still works in memory when browser storage is blocked.
  }
}

const readSessionValue = (key: string): string | null => {
  try {
    return getSessionStorage().getItem(key);
  } catch {
    return inMemorySessionStore.get(key) ?? null;
  }
};

const readNodeSessionValue = (
  node: ApiNodeTarget,
  field: keyof NodeTokenKeys
): string | null => {
  const primaryValue = readSessionValue(NODE_TOKEN_KEYS[node][field]);
  if (primaryValue !== null) {
    return primaryValue;
  }
  if (node === 'cloud') {
    return readSessionValue(LEGACY_CLOUD_KEYS[field]);
  }
  return null;
};

// In-memory generation only. Ignore late refreshes after logout or terminal reset.
const sessionGeneration: Record<ApiNodeTarget, number> = {
  cloud: 0,
  branchLocal: 0,
};
const clearNodeSessionKeys = (node: ApiNodeTarget): void => {
  const keys = NODE_TOKEN_KEYS[node];
  sessionGeneration[node]++;
  const keysToClear =
    node === 'cloud'
      ? [
          keys.accessToken,
          keys.refreshToken,
          keys.organizationCode,
          LEGACY_CLOUD_KEYS.accessToken,
          LEGACY_CLOUD_KEYS.refreshToken,
          LEGACY_CLOUD_KEYS.organizationCode,
        ]
      : [keys.accessToken, keys.refreshToken, keys.organizationCode];

  try {
    const storage = getSessionStorage();
    for (const key of keysToClear) {
      storage.removeItem(key);
    }
  } catch (error) {
    console.warn('Unable to clear auth tokens from storage', error);
  } finally {
    for (const key of keysToClear) {
      inMemorySessionStore.delete(key);
    }
  }
};

export const tokenStorage = {
  getSessionGeneration(node: ApiNodeTarget): number {
    return sessionGeneration[node];
  },
  getActiveNode(): ApiNodeTarget {
    try {
      const stored = getLocalStorage().getItem(ACTIVE_NODE_KEY);
      if (isApiNodeTarget(stored)) {
        return stored;
      }
    } catch {
      const fallback = inMemoryLocalStore.get(ACTIVE_NODE_KEY);
      if (isApiNodeTarget(fallback)) {
        return fallback;
      }
    }
    return DEFAULT_ACTIVE_NODE;
  },

  setActiveNode(node: ApiNodeTarget): void {
    try {
      getLocalStorage().setItem(ACTIVE_NODE_KEY, node);
    } catch (error) {
      console.warn(
        'Unable to persist active node preference to storage',
        error
      );
      inMemoryLocalStore.set(ACTIVE_NODE_KEY, node);
    }
  },

  resetActiveNode(): void {
    try {
      getLocalStorage().removeItem(ACTIVE_NODE_KEY);
    } catch (error) {
      console.warn('Unable to reset active node preference in storage', error);
    } finally {
      inMemoryLocalStore.delete(ACTIVE_NODE_KEY);
    }
  },

  getAccessToken(node?: ApiNodeTarget): string | null {
    const targetNode = node ?? tokenStorage.getActiveNode();
    return readNodeSessionValue(targetNode, 'accessToken');
  },

  getRefreshToken(node?: ApiNodeTarget): string | null {
    const targetNode = node ?? tokenStorage.getActiveNode();
    return readNodeSessionValue(targetNode, 'refreshToken');
  },

  getOrganizationCode(node?: ApiNodeTarget): string | null {
    const targetNode = node ?? tokenStorage.getActiveNode();
    const value = readNodeSessionValue(targetNode, 'organizationCode');
    return value && value.trim().length > 0 ? value.trim() : null;
  },

  setTokens(
    accessToken: string,
    refreshToken?: string | null,
    node?: ApiNodeTarget
  ): void {
    const targetNode = node ?? tokenStorage.getActiveNode();
    const keys = NODE_TOKEN_KEYS[targetNode];

    try {
      const storage = getSessionStorage();
      storage.setItem(keys.accessToken, accessToken);
      if (refreshToken) {
        storage.setItem(keys.refreshToken, refreshToken);
      }
    } catch (error) {
      console.warn('Unable to persist auth tokens to storage', error);
      inMemorySessionStore.set(keys.accessToken, accessToken);
      if (refreshToken) {
        inMemorySessionStore.set(keys.refreshToken, refreshToken);
      }
    }
  },

  setOrganizationCode(code: string | null, node?: ApiNodeTarget): void {
    const targetNode = node ?? tokenStorage.getActiveNode();
    const keys = NODE_TOKEN_KEYS[targetNode];
    const normalized = code?.trim() ?? '';

    try {
      const storage = getSessionStorage();
      if (normalized.length > 0) {
        storage.setItem(keys.organizationCode, normalized);
      } else {
        storage.removeItem(keys.organizationCode);
        if (targetNode === 'cloud') {
          storage.removeItem(LEGACY_CLOUD_KEYS.organizationCode);
        }
      }
    } catch (error) {
      console.warn('Unable to persist organization code to storage', error);
      if (normalized.length > 0) {
        inMemorySessionStore.set(keys.organizationCode, normalized);
      } else {
        inMemorySessionStore.delete(keys.organizationCode);
        if (targetNode === 'cloud') {
          inMemorySessionStore.delete(LEGACY_CLOUD_KEYS.organizationCode);
        }
      }
    }
  },

  clearTokens(node?: ApiNodeTarget): void {
    const targetNode = node ?? tokenStorage.getActiveNode();
    clearNodeSessionKeys(targetNode);
  },

  clearAllNodes(): void {
    clearNodeSessionKeys('cloud');
    clearNodeSessionKeys('branchLocal');
  },
};

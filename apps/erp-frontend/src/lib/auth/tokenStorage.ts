/**
 * Pharmacy ERP — Token Storage (Dual-Node Namespaced)
 *
 * The single authority for reading and writing auth tokens and the active
 * backend node preference to browser storage.
 * Follows STRUCTURE.md: lib/auth/tokenStorage.ts is the only file that touches storage.
 * - Auth tokens live in per-node `sessionStorage` namespaces (destroyed on tab close)
 *   to enforce security in shared-device POS environments and isolate Cloud vs BranchLocal sessions.
 * - Active node preference (`erp_active_node`) is tab-authoritative in
 *   `sessionStorage` (seeded from `localStorage` on new tabs, writes go to both)
 *   with an authoritative in-memory overlay on storage write failures,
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
const LAST_ORG_CODE_KEY = 'erp_last_org_code';
const TRIAL_CHECKLIST_DISMISSED_PREFIX = 'erp_trial_checklist_dismissed:';
const DEFAULT_ACTIVE_NODE: ApiNodeTarget = 'cloud';

// Authoritative write-failure overlays (also used in environments without browser storage).
// `null` acts as a tombstone so failed removals still shadow stale browser entries.
const inMemorySessionStore = new Map<string, string | null>();
const inMemoryLocalStore = new Map<string, string | null>();

const isApiNodeTarget = (value: unknown): value is ApiNodeTarget =>
  value === 'cloud' || value === 'branchLocal';

const createMemoryStorage = (
  store: Map<string, string | null>
): StorageLike => ({
  getItem: (key: string) => store.get(key) ?? null,
  setItem: (key: string, value: string) => {
    store.set(key, value);
  },
  removeItem: (key: string) => {
    store.delete(key);
  },
});

const hasBrowserSessionStorage = (): boolean =>
  typeof window !== 'undefined' && typeof window.sessionStorage !== 'undefined';

const hasBrowserLocalStorage = (): boolean =>
  typeof window !== 'undefined' && typeof window.localStorage !== 'undefined';

const getSessionStorage = (): StorageLike => {
  if (hasBrowserSessionStorage()) {
    return window.sessionStorage;
  }
  return createMemoryStorage(inMemorySessionStore);
};

const getLocalStorage = (): StorageLike => {
  if (hasBrowserLocalStorage()) {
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
  if (inMemorySessionStore.has(key)) {
    return inMemorySessionStore.get(key) ?? null;
  }
  try {
    return getSessionStorage().getItem(key);
  } catch {
    return null;
  }
};

const readLocalValue = (key: string): string | null => {
  if (inMemoryLocalStore.has(key)) {
    return inMemoryLocalStore.get(key) ?? null;
  }
  try {
    return getLocalStorage().getItem(key);
  } catch {
    return null;
  }
};

const writeSessionValue = (key: string, value: string): void => {
  if (!hasBrowserSessionStorage()) {
    inMemorySessionStore.set(key, value);
    return;
  }
  try {
    window.sessionStorage.setItem(key, value);
    inMemorySessionStore.delete(key);
  } catch (error) {
    console.warn('Unable to persist session value to storage', error);
    inMemorySessionStore.set(key, value);
  }
};

const writeLocalValue = (key: string, value: string): void => {
  if (!hasBrowserLocalStorage()) {
    inMemoryLocalStore.set(key, value);
    return;
  }
  try {
    window.localStorage.setItem(key, value);
    inMemoryLocalStore.delete(key);
  } catch (error) {
    console.warn('Unable to persist active node preference to storage', error);
    inMemoryLocalStore.set(key, value);
  }
};

const removeSessionValue = (key: string): void => {
  if (!hasBrowserSessionStorage()) {
    inMemorySessionStore.delete(key);
    return;
  }
  try {
    window.sessionStorage.removeItem(key);
    inMemorySessionStore.delete(key);
  } catch (error) {
    console.warn('Unable to remove session value from storage', error);
    inMemorySessionStore.set(key, null);
  }
};

const removeLocalValue = (key: string): void => {
  if (!hasBrowserLocalStorage()) {
    inMemoryLocalStore.delete(key);
    return;
  }
  try {
    window.localStorage.removeItem(key);
    inMemoryLocalStore.delete(key);
  } catch (error) {
    console.warn('Unable to reset active node preference in storage', error);
    inMemoryLocalStore.set(key, null);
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
      inMemorySessionStore.delete(key);
    }
  } catch (error) {
    console.warn('Unable to clear auth tokens from storage', error);
    for (const key of keysToClear) {
      inMemorySessionStore.set(key, null);
    }
  }
};

export const tokenStorage = {
  getSessionGeneration(node: ApiNodeTarget): number {
    return sessionGeneration[node];
  },
  getActiveNode(): ApiNodeTarget {
    const sessionStored = readSessionValue(ACTIVE_NODE_KEY);
    if (isApiNodeTarget(sessionStored)) {
      return sessionStored;
    }

    const localStored = readLocalValue(ACTIVE_NODE_KEY);
    if (isApiNodeTarget(localStored)) {
      writeSessionValue(ACTIVE_NODE_KEY, localStored);
      return localStored;
    }

    return DEFAULT_ACTIVE_NODE;
  },

  setActiveNode(node: ApiNodeTarget): void {
    writeSessionValue(ACTIVE_NODE_KEY, node);
    writeLocalValue(ACTIVE_NODE_KEY, node);
  },

  getLastOrganizationCode(): string | null {
    const value = readLocalValue(LAST_ORG_CODE_KEY);
    return value && value.trim().length > 0 ? value.trim() : null;
  },

  setLastOrganizationCode(code: string | null): void {
    const normalized = code?.trim() ?? '';
    if (normalized.length > 0) {
      writeLocalValue(LAST_ORG_CODE_KEY, normalized);
    } else {
      removeLocalValue(LAST_ORG_CODE_KEY);
    }
  },

  isTrialChecklistDismissed(
    organizationId: string | null | undefined
  ): boolean {
    const normalized = organizationId?.trim() ?? '';
    if (!normalized) {
      return false;
    }
    return (
      readLocalValue(`${TRIAL_CHECKLIST_DISMISSED_PREFIX}${normalized}`) ===
      'true'
    );
  },

  setTrialChecklistDismissed(
    organizationId: string | null | undefined,
    dismissed: boolean
  ): void {
    const normalized = organizationId?.trim() ?? '';
    if (!normalized) {
      return;
    }
    const key = `${TRIAL_CHECKLIST_DISMISSED_PREFIX}${normalized}`;
    if (dismissed) {
      writeLocalValue(key, 'true');
    } else {
      removeLocalValue(key);
    }
  },

  resetActiveNode(): void {
    removeSessionValue(ACTIVE_NODE_KEY);
    removeLocalValue(ACTIVE_NODE_KEY);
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

    if (!hasBrowserSessionStorage()) {
      inMemorySessionStore.set(keys.accessToken, accessToken);
      if (refreshToken) {
        inMemorySessionStore.set(keys.refreshToken, refreshToken);
      }
      return;
    }

    try {
      window.sessionStorage.setItem(keys.accessToken, accessToken);
      if (refreshToken) {
        window.sessionStorage.setItem(keys.refreshToken, refreshToken);
      }
      inMemorySessionStore.delete(keys.accessToken);
      if (refreshToken) {
        inMemorySessionStore.delete(keys.refreshToken);
      }
    } catch (error) {
      console.warn('Unable to persist auth tokens to storage', error);
      // Mirror both tokens into the authoritative overlay to prevent split-brain.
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

    if (normalized.length > 0) {
      writeSessionValue(keys.organizationCode, normalized);
    } else {
      removeSessionValue(keys.organizationCode);
      if (targetNode === 'cloud') {
        removeSessionValue(LEGACY_CLOUD_KEYS.organizationCode);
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

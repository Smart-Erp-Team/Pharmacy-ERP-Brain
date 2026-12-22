/** @vitest-environment jsdom */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { tokenStorage } from './tokenStorage';

beforeEach(() => {
  window.sessionStorage.clear();
  window.localStorage.clear();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
});

afterEach(() => {
  vi.restoreAllMocks();
  window.sessionStorage.clear();
  window.localStorage.clear();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
});

describe('tokenStorage tab isolation', () => {
  it('seeds active node from localStorage on a new tab and isolates open tabs via sessionStorage', () => {
    window.localStorage.setItem('erp_active_node', 'branchLocal');

    // First read in a new tab seeds sessionStorage from localStorage.
    expect(tokenStorage.getActiveNode()).toBe('branchLocal');
    expect(window.sessionStorage.getItem('erp_active_node')).toBe(
      'branchLocal'
    );

    // Simulate another tab overwriting localStorage to 'cloud'.
    window.localStorage.setItem('erp_active_node', 'cloud');

    // This tab remains pinned to 'branchLocal'.
    expect(tokenStorage.getActiveNode()).toBe('branchLocal');
  });

  it('writes active node updates to both sessionStorage and localStorage', () => {
    tokenStorage.setActiveNode('branchLocal');
    expect(window.sessionStorage.getItem('erp_active_node')).toBe(
      'branchLocal'
    );
    expect(window.localStorage.getItem('erp_active_node')).toBe('branchLocal');

    tokenStorage.resetActiveNode();
    expect(window.sessionStorage.getItem('erp_active_node')).toBeNull();
    expect(window.localStorage.getItem('erp_active_node')).toBeNull();
    expect(tokenStorage.getActiveNode()).toBe('cloud');
  });
});

describe('tokenStorage QuotaExceededError overlay', () => {
  it('returns the coherent in-memory token pair when setItem fails after stale tokens exist', () => {
    window.sessionStorage.setItem('erp_cloud_access_token', 'old_access');
    window.sessionStorage.setItem('erp_cloud_refresh_token', 'old_refresh');

    const warnSpy = vi.spyOn(console, 'warn').mockImplementation(() => {});
    const originalSetItem = Storage.prototype.setItem;
    let calls = 0;
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(function (
      this: Storage,
      key: string,
      value: string
    ) {
      if (this === window.sessionStorage) {
        calls += 1;
        if (calls === 2) {
          throw new DOMException('Quota exceeded', 'QuotaExceededError');
        }
      }
      return originalSetItem.call(this, key, value);
    });

    tokenStorage.setTokens('new_access', 'new_refresh', 'cloud');

    // Even though only the refresh write threw, overlay keeps both tokens coherent.
    expect(tokenStorage.getAccessToken('cloud')).toBe('new_access');
    expect(tokenStorage.getRefreshToken('cloud')).toBe('new_refresh');
    expect(warnSpy).toHaveBeenCalled();

    // Once storage recovers, clearing removes overlay and storage entries.
    vi.restoreAllMocks();
    tokenStorage.clearTokens('cloud');
    expect(tokenStorage.getAccessToken('cloud')).toBeNull();
    expect(tokenStorage.getRefreshToken('cloud')).toBeNull();
  });

  it('shadows stale browser entries when removeItem fails', () => {
    window.sessionStorage.setItem('erp_cloud_access_token', 'stale_access');
    window.sessionStorage.setItem('erp_cloud_refresh_token', 'stale_refresh');
    vi.spyOn(console, 'warn').mockImplementation(() => {});
    vi.spyOn(Storage.prototype, 'removeItem').mockImplementation(() => {
      throw new DOMException('Storage blocked', 'SecurityError');
    });

    tokenStorage.clearTokens('cloud');

    expect(tokenStorage.getAccessToken('cloud')).toBeNull();
    expect(tokenStorage.getRefreshToken('cloud')).toBeNull();
  });

  it('shadows stale active node in localStorage when setItem throws', () => {
    window.localStorage.setItem('erp_active_node', 'cloud');
    window.sessionStorage.setItem('erp_active_node', 'cloud');
    vi.spyOn(console, 'warn').mockImplementation(() => {});
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new DOMException('Quota exceeded', 'QuotaExceededError');
    });

    tokenStorage.setActiveNode('branchLocal');

    expect(tokenStorage.getActiveNode()).toBe('branchLocal');
  });
});

/** @vitest-environment jsdom */
import { act, renderHook } from '@testing-library/react';
import { expect, it, vi, afterEach } from 'vitest';
import { useOnlineStatus } from './useOnlineStatus';

afterEach(() => vi.restoreAllMocks());

it('reads browser state, follows both events and detaches listeners', () => {
  const status = vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
  const remove = vi.spyOn(window, 'removeEventListener');
  const { result, unmount } = renderHook(useOnlineStatus);
  expect(result.current).toBe(false);
  status.mockReturnValue(true);
  act(() => {
    window.dispatchEvent(new Event('online'));
  });
  expect(result.current).toBe(true);
  status.mockReturnValue(false);
  act(() => {
    window.dispatchEvent(new Event('offline'));
  });
  expect(result.current).toBe(false);
  unmount();
  for (const event of ['online', 'offline'])
    expect(remove).toHaveBeenCalledWith(event, expect.any(Function));
});

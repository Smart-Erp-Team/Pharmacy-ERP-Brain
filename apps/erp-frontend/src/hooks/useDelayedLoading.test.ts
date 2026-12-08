// @vitest-environment jsdom
import { act, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  DEFAULT_LOADING_DELAY_MS,
  useDelayedLoading,
} from './useDelayedLoading';

describe('useDelayedLoading', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('stays false when loading completes before the delay threshold', () => {
    const { result, rerender } = renderHook(
      ({ isLoading }: { isLoading: boolean }) => useDelayedLoading(isLoading),
      { initialProps: { isLoading: false } }
    );

    expect(result.current).toBe(false);

    rerender({ isLoading: true });
    expect(result.current).toBe(false);

    act(() => {
      vi.advanceTimersByTime(DEFAULT_LOADING_DELAY_MS - 1);
    });
    expect(result.current).toBe(false);

    rerender({ isLoading: false });
    act(() => {
      vi.advanceTimersByTime(DEFAULT_LOADING_DELAY_MS * 2);
    });
    expect(result.current).toBe(false);
  });

  it('turns true once loading persists past delayMs and clears immediately on finish', () => {
    const { result, rerender } = renderHook(
      ({ isLoading }: { isLoading: boolean }) =>
        useDelayedLoading(isLoading, 200),
      { initialProps: { isLoading: true } }
    );

    expect(result.current).toBe(false);

    act(() => {
      vi.advanceTimersByTime(199);
    });
    expect(result.current).toBe(false);

    act(() => {
      vi.advanceTimersByTime(1);
    });
    expect(result.current).toBe(true);

    rerender({ isLoading: false });
    expect(result.current).toBe(false);
  });

  it('resets the timer when loading toggles off and back on quickly', () => {
    const { result, rerender } = renderHook(
      ({ isLoading }: { isLoading: boolean }) =>
        useDelayedLoading(isLoading, 150),
      { initialProps: { isLoading: true } }
    );

    act(() => {
      vi.advanceTimersByTime(100);
    });
    rerender({ isLoading: false });
    rerender({ isLoading: true });

    act(() => {
      vi.advanceTimersByTime(100);
    });
    expect(result.current).toBe(false);

    act(() => {
      vi.advanceTimersByTime(50);
    });
    expect(result.current).toBe(true);
  });

  it('reflects loading immediately when delayMs is 0 or negative', () => {
    const { result, rerender } = renderHook(
      ({ isLoading, delayMs }: { isLoading: boolean; delayMs: number }) =>
        useDelayedLoading(isLoading, delayMs),
      { initialProps: { isLoading: true, delayMs: 0 } }
    );

    expect(result.current).toBe(true);

    rerender({ isLoading: false, delayMs: 0 });
    expect(result.current).toBe(false);
  });

  it('cleans up pending timers on unmount without warnings', () => {
    const { unmount } = renderHook(() => useDelayedLoading(true, 150));
    unmount();

    act(() => {
      vi.advanceTimersByTime(500);
    });
  });
});

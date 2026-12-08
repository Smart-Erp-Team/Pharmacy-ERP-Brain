/** @vitest-environment jsdom */
import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { renderHook, act, cleanup } from '@testing-library/react';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from './useDebouncedValue';

describe('useDebouncedValue', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  it('returns the initial value immediately', () => {
    expect(DEFAULT_DEBOUNCE_DELAY_MS).toBe(300);

    const { result } = renderHook(() => useDebouncedValue('amoxicillin'));

    expect(result.current).toBe('amoxicillin');
  });

  it('emits only the final value after 300ms when string values change rapidly', () => {
    const observedValues: string[] = [];

    const { result, rerender } = renderHook(
      ({ value }: { value: string }) => {
        const debounced = useDebouncedValue(value);
        observedValues.push(debounced);
        return debounced;
      },
      { initialProps: { value: '' } }
    );

    expect(result.current).toBe('');

    rerender({ value: 'a' });
    act(() => {
      vi.advanceTimersByTime(100);
    });
    expect(result.current).toBe('');

    rerender({ value: 'am' });
    act(() => {
      vi.advanceTimersByTime(100);
    });
    expect(result.current).toBe('');

    rerender({ value: 'amo' });
    act(() => {
      vi.advanceTimersByTime(100);
    });
    expect(result.current).toBe('');

    rerender({ value: 'amox' });
    act(() => {
      vi.advanceTimersByTime(299);
    });
    expect(result.current).toBe('');

    act(() => {
      vi.advanceTimersByTime(1);
    });
    expect(result.current).toBe('amox');

    expect(observedValues).not.toContain('a');
    expect(observedValues).not.toContain('am');
    expect(observedValues).not.toContain('amo');
  });

  it('supports a custom delayMs option and numeric delay', () => {
    const { result, rerender } = renderHook(
      ({ value, delayMs }: { value: string; delayMs: number }) =>
        useDebouncedValue(value, { delayMs }),
      { initialProps: { value: 'initial', delayMs: 500 } }
    );

    rerender({ value: 'updated', delayMs: 500 });

    act(() => {
      vi.advanceTimersByTime(300);
    });
    expect(result.current).toBe('initial');

    act(() => {
      vi.advanceTimersByTime(199);
    });
    expect(result.current).toBe('initial');

    act(() => {
      vi.advanceTimersByTime(1);
    });
    expect(result.current).toBe('updated');

    const numericHook = renderHook(
      ({ value }: { value: number }) => useDebouncedValue(value, 150),
      { initialProps: { value: 1 } }
    );

    numericHook.rerender({ value: 42 });
    act(() => {
      vi.advanceTimersByTime(149);
    });
    expect(numericHook.result.current).toBe(1);

    act(() => {
      vi.advanceTimersByTime(1);
    });
    expect(numericHook.result.current).toBe(42);
  });

  it('syncs immediately when delayMs is zero or negative', () => {
    const { result, rerender } = renderHook(
      ({ value, delayMs }: { value: string; delayMs: number }) =>
        useDebouncedValue(value, { delayMs }),
      { initialProps: { value: 'first', delayMs: 0 } }
    );

    expect(result.current).toBe('first');

    rerender({ value: 'second', delayMs: 0 });
    expect(result.current).toBe('second');
    expect(vi.getTimerCount()).toBe(0);

    rerender({ value: 'third', delayMs: -50 });
    expect(result.current).toBe('third');
    expect(vi.getTimerCount()).toBe(0);
  });

  it('resets immediately on empty or whitespace string without stale value leak when typing resumes', () => {
    const { result, rerender } = renderHook(
      ({ value }: { value: string }) => useDebouncedValue(value),
      { initialProps: { value: 'amoxicillin' } }
    );

    expect(result.current).toBe('amoxicillin');

    // Clear to empty string -> resets instantaneously at 0ms
    rerender({ value: '' });
    expect(result.current).toBe('');
    expect(vi.getTimerCount()).toBe(0);

    // Immediately start typing a new word -> stays '' until 300ms elapses
    rerender({ value: 'p' });
    expect(result.current).toBe('');

    act(() => {
      vi.advanceTimersByTime(299);
    });
    expect(result.current).toBe('');

    act(() => {
      vi.advanceTimersByTime(1);
    });
    expect(result.current).toBe('p');

    // Clear to whitespace -> also resets instantaneously at 0ms
    rerender({ value: '   ' });
    expect(result.current).toBe('   ');
    expect(vi.getTimerCount()).toBe(0);
  });

  it('respects the full debounce delay on empty string when immediateOnEmpty is false', () => {
    const { result, rerender } = renderHook(
      ({ value }: { value: string }) =>
        useDebouncedValue(value, { delayMs: 300, immediateOnEmpty: false }),
      { initialProps: { value: 'ibuprofen' } }
    );

    expect(result.current).toBe('ibuprofen');

    rerender({ value: '' });
    expect(result.current).toBe('ibuprofen');

    act(() => {
      vi.advanceTimersByTime(299);
    });
    expect(result.current).toBe('ibuprofen');

    act(() => {
      vi.advanceTimersByTime(1);
    });
    expect(result.current).toBe('');
  });

  it('clears the pending timeout cleanly when unmounting before the timer fires', () => {
    const clearTimeoutSpy = vi.spyOn(globalThis, 'clearTimeout');

    const { rerender, unmount } = renderHook(
      ({ value }: { value: string }) => useDebouncedValue(value),
      { initialProps: { value: 'start' } }
    );

    rerender({ value: 'pending' });
    expect(vi.getTimerCount()).toBe(1);

    unmount();

    expect(clearTimeoutSpy).toHaveBeenCalled();
    expect(vi.getTimerCount()).toBe(0);

    act(() => {
      vi.advanceTimersByTime(300);
    });
    expect(vi.getTimerCount()).toBe(0);
  });
});

/**
 * Pharmacy ERP — Generic Debounce Hook
 *
 * Debounces rapid value changes (such as search inputs and filter bars) with
 * immediate reset support when string values are cleared to empty/whitespace.
 */

import { useEffect, useState } from 'react';

export const DEFAULT_DEBOUNCE_DELAY_MS = 300;

export interface UseDebouncedValueOptions {
  delayMs?: number;
  immediateOnEmpty?: boolean;
}

export function useDebouncedValue<T>(
  value: T,
  delayOrOptions: number | UseDebouncedValueOptions = DEFAULT_DEBOUNCE_DELAY_MS
): T {
  const delayMs =
    typeof delayOrOptions === 'number'
      ? delayOrOptions
      : (delayOrOptions.delayMs ?? DEFAULT_DEBOUNCE_DELAY_MS);
  const immediateOnEmpty =
    typeof delayOrOptions === 'number'
      ? true
      : (delayOrOptions.immediateOnEmpty ?? true);

  const [debouncedValue, setDebouncedValue] = useState<T>(value);

  const isImmediateEmpty =
    immediateOnEmpty && typeof value === 'string' && value.trim().length === 0;
  const shouldSyncImmediately = isImmediateEmpty || delayMs <= 0;

  if (shouldSyncImmediately && !Object.is(debouncedValue, value)) {
    setDebouncedValue(value);
  }

  useEffect(() => {
    if (shouldSyncImmediately) {
      return;
    }

    const timerId = setTimeout(() => {
      setDebouncedValue(value);
    }, delayMs);

    return () => {
      clearTimeout(timerId);
    };
  }, [value, delayMs, shouldSyncImmediately]);

  return debouncedValue;
}

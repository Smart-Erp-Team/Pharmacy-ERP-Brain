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

  const [settled, setSettled] = useState<
    | { readonly hasValue: true; readonly value: T }
    | { readonly hasValue: false }
  >({ hasValue: true, value });

  const isImmediateEmpty =
    immediateOnEmpty && typeof value === 'string' && value.trim().length === 0;
  const shouldSyncImmediately = isImmediateEmpty || delayMs <= 0;

  // Clear the previously settled value synchronously on commit whenever the input
  // transitions into an immediate-empty state (without render-phase setState).
  useEffect(() => {
    if (!isImmediateEmpty) {
      return () => {
        setSettled({ hasValue: false });
      };
    }
    return undefined;
  }, [isImmediateEmpty]);

  useEffect(() => {
    if (shouldSyncImmediately) {
      return;
    }

    const timerId = setTimeout(() => {
      setSettled({ hasValue: true, value });
    }, delayMs);

    return () => {
      clearTimeout(timerId);
    };
  }, [value, delayMs, shouldSyncImmediately]);

  if (shouldSyncImmediately) {
    return value;
  }
  if (settled.hasValue) {
    return settled.value;
  }
  // Safe: cleared state is only entered when `isImmediateEmpty` matched a string value.
  return typeof value === 'string' ? ('' as T) : value;
}

/**
 * Pharmacy ERP — Generic Delayed Loading Hook
 *
 * Suppresses transient loading indicators for fast responses (< delayMs) while
 * clearing immediately when loading finishes, preventing visual flicker on
 * quick searches, filters, and page transitions.
 */

import { useEffect, useState } from 'react';

export const DEFAULT_LOADING_DELAY_MS = 150;

export function useDelayedLoading(
  isLoading: boolean,
  delayMs: number = DEFAULT_LOADING_DELAY_MS
): boolean {
  const [showLoading, setShowLoading] = useState(false);

  useEffect(() => {
    if (!isLoading || delayMs <= 0) {
      return;
    }

    let cancelled = false;
    const timerId = setTimeout(() => {
      if (!cancelled) {
        setShowLoading(true);
      }
    }, delayMs);

    return () => {
      cancelled = true;
      clearTimeout(timerId);
      setShowLoading(false);
    };
  }, [isLoading, delayMs]);

  return isLoading && (delayMs <= 0 || showLoading);
}

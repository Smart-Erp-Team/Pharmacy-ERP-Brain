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
  const [showLoading, setShowLoading] = useState(
    () => isLoading && delayMs <= 0
  );

  // Sync synchronously during render when loading clears or delay is disabled
  // to avoid stale true frames and synchronous setState inside useEffect.
  if (!isLoading && showLoading) {
    setShowLoading(false);
  } else if (isLoading && delayMs <= 0 && !showLoading) {
    setShowLoading(true);
  }

  useEffect(() => {
    if (!isLoading || delayMs <= 0) {
      return;
    }

    const timerId = setTimeout(() => {
      setShowLoading(true);
    }, delayMs);

    return () => {
      clearTimeout(timerId);
    };
  }, [isLoading, delayMs]);

  return isLoading && (delayMs <= 0 || showLoading);
}

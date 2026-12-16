import { useEffect } from 'react';
import {
  DEFAULT_MAX_INTERVAL_MS,
  isEditableElement,
} from './useBarcodeScanner';

export function useSearchShortcut(): void {
  useEffect(() => {
    let lastKey = -Infinity;
    const focusSearch = (event: KeyboardEvent) => {
      if (
        event.defaultPrevented ||
        event.isComposing ||
        event.repeat ||
        isEditableElement(event.target)
      )
        return;
      // A scanner can send Shift for capital letters and Ctrl+] for FNC1.
      // Track those characters with the same clock as useBarcodeScanner.
      if (event.key.length !== 1 || event.altKey || event.metaKey) return;
      if (event.ctrlKey && event.key !== ']' && event.code !== 'BracketRight')
        return;
      const now = Date.now();
      const gap = now - lastKey;
      lastKey = now;
      if (
        event.key !== '/' ||
        event.shiftKey ||
        event.ctrlKey ||
        document.querySelector('[role="dialog"], dialog[open]')
      )
        return;
      const search = document.querySelector<HTMLInputElement>(
        'input[data-primary-search]:enabled:not([readonly])'
      );
      if (
        !search ||
        (search.dataset.barcodeInput && gap <= DEFAULT_MAX_INTERVAL_MS)
      )
        return;
      search.focus();
      if (document.activeElement === search) {
        lastKey = -Infinity;
        event.preventDefault();
      }
    };
    document.addEventListener('keydown', focusSearch);
    return () => document.removeEventListener('keydown', focusSearch);
  }, []);
}

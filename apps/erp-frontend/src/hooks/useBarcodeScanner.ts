import { useEffect, useRef, type RefObject } from 'react';

export const DEFAULT_MAX_INTERVAL_MS = 50;
const DEFAULT_MIN_LENGTH = 8;
const GS1_FNC1_CHAR = '\u001D';

const IGNORED_MODIFIER_KEYS: ReadonlySet<string> = new Set([
  'Shift',
  'Control',
  'Alt',
  'Meta',
  'CapsLock',
  'Dead',
]);

export interface UseBarcodeScannerOptions {
  readonly enabled?: boolean;
  readonly onScan: (code: string) => void;
  readonly maxIntervalMs?: number;
  readonly minLength?: number;
  readonly allowInInputRef?: RefObject<HTMLInputElement | null>;
}

export function isEditableElement(target: EventTarget | null): boolean {
  if (!(target instanceof Element)) {
    return false;
  }

  const tagName = target.tagName.toUpperCase();
  if (tagName === 'INPUT' || tagName === 'TEXTAREA' || tagName === 'SELECT') {
    return true;
  }

  if (target instanceof HTMLElement && target.isContentEditable) {
    return true;
  }

  const contentEditableAttr = target.getAttribute('contenteditable');
  if (
    contentEditableAttr !== null &&
    contentEditableAttr.toLowerCase() !== 'false'
  ) {
    return true;
  }

  return (
    target.closest('[contenteditable="true"], [contenteditable=""]') !== null
  );
}

function isAllowedBarcodeTarget(
  target: EventTarget | null,
  allowInInputRef?: RefObject<HTMLInputElement | null>
): boolean {
  if (!(target instanceof Element)) {
    return false;
  }

  if (allowInInputRef?.current && target === allowInInputRef.current) {
    return true;
  }

  return target.getAttribute('data-barcode-input') === 'true';
}

/**
 * Pure generic global `keydown` listener for USB/Bluetooth HID barcode scanners
 * (including Egyptian GS1 DataMatrix `]d2` / `]C1` bursts and FNC1 `\u001D`).
 *
 * Distinguishes hardware scanner bursts (inter-keystroke interval <= `maxIntervalMs`,
 * default 50ms) from normal human typing (> 80ms) and ignores editable form controls
 * unless explicitly opted in via `allowInInputRef` or `data-barcode-input="true"`.
 */
export function useBarcodeScanner({
  enabled = true,
  onScan,
  maxIntervalMs = DEFAULT_MAX_INTERVAL_MS,
  minLength = DEFAULT_MIN_LENGTH,
  allowInInputRef,
}: UseBarcodeScannerOptions): void {
  const onScanRef = useRef<(code: string) => void>(onScan);
  const allowInInputRefHolder = useRef<
    RefObject<HTMLInputElement | null> | undefined
  >(allowInInputRef);

  useEffect(() => {
    onScanRef.current = onScan;
  }, [onScan]);

  useEffect(() => {
    allowInInputRefHolder.current = allowInInputRef;
  }, [allowInInputRef]);

  useEffect(() => {
    if (!enabled) {
      return;
    }

    const effectiveMaxIntervalMs = Math.max(1, maxIntervalMs);
    const effectiveMinLength = Math.max(1, minLength);
    const idleTimeoutMs = Math.max(effectiveMaxIntervalMs * 2, 100);

    let buffer = '';
    let lastKeyTime: number | null = null;
    let resetTimer: ReturnType<typeof setTimeout> | null = null;

    const clearBuffer = (): void => {
      buffer = '';
      lastKeyTime = null;
      if (resetTimer !== null) {
        clearTimeout(resetTimer);
        resetTimer = null;
      }
    };

    const scheduleIdleClear = (): void => {
      if (resetTimer !== null) {
        clearTimeout(resetTimer);
      }
      resetTimer = setTimeout(() => {
        buffer = '';
        lastKeyTime = null;
        resetTimer = null;
      }, idleTimeoutMs);
    };

    const handleKeyDown = (event: KeyboardEvent): void => {
      if (event.isComposing || event.key === 'Process' || event.repeat) {
        clearBuffer();
        return;
      }
      if (event.key === '/' && event.defaultPrevented) {
        clearBuffer();
        return;
      }
      const target = event.target;
      const openDialog = document.querySelector(
        '[role="dialog"][aria-modal="true"], dialog[open]'
      );
      if (
        openDialog &&
        (!(target instanceof Node) || !openDialog.contains(target))
      ) {
        clearBuffer();
        return;
      }
      if (
        isEditableElement(target) &&
        !isAllowedBarcodeTarget(target, allowInInputRefHolder.current)
      ) {
        clearBuffer();
        return;
      }

      if (IGNORED_MODIFIER_KEYS.has(event.key)) {
        return;
      }

      const now = Date.now();
      const elapsedMs =
        lastKeyTime !== null ? now - lastKeyTime : Number.POSITIVE_INFINITY;

      const isCtrlBracketFnc1 =
        event.ctrlKey &&
        !event.altKey &&
        !event.metaKey &&
        (event.key === ']' || event.code === 'BracketRight');

      if (isCtrlBracketFnc1 || event.key === GS1_FNC1_CHAR) {
        if (isCtrlBracketFnc1) {
          event.preventDefault();
        }
        if (buffer.length > 0 && elapsedMs > effectiveMaxIntervalMs) {
          buffer = '';
        }
        buffer += GS1_FNC1_CHAR;
        lastKeyTime = now;
        scheduleIdleClear();
        return;
      }

      if (event.ctrlKey || event.altKey || event.metaKey) {
        clearBuffer();
        return;
      }

      if (event.key === 'Enter') {
        if (
          buffer.length >= effectiveMinLength &&
          elapsedMs <= effectiveMaxIntervalMs
        ) {
          event.preventDefault();
          const scannedCode = buffer;
          clearBuffer();
          onScanRef.current(scannedCode);
        } else {
          clearBuffer();
        }
        return;
      }

      if (event.key.length === 1) {
        if (buffer.length > 0 && elapsedMs > effectiveMaxIntervalMs) {
          buffer = '';
        }
        buffer += event.key;
        lastKeyTime = now;
        scheduleIdleClear();
        return;
      }

      clearBuffer();
    };

    window.addEventListener('keydown', handleKeyDown);
    return () => {
      window.removeEventListener('keydown', handleKeyDown);
      clearBuffer();
    };
  }, [enabled, maxIntervalMs, minLength]);
}

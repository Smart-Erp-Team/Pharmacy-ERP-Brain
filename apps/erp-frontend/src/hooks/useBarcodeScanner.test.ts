/** @vitest-environment jsdom */
import { createRef } from 'react';
import { act, cleanup, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { useSearchShortcut } from './useSearchShortcut';
import { useBarcodeScanner } from './useBarcodeScanner';

interface KeyEventStep {
  readonly key: string;
  readonly code?: string;
  readonly ctrlKey?: boolean;
  readonly shiftKey?: boolean;
  readonly delayBeforeMs?: number;
}

function dispatchKey(
  target: EventTarget,
  step: Omit<KeyEventStep, 'delayBeforeMs'>
): KeyboardEvent {
  const event = new KeyboardEvent('keydown', {
    key: step.key,
    code: step.code,
    ctrlKey: step.ctrlKey ?? false,
    shiftKey: step.shiftKey ?? false,
    bubbles: true,
    cancelable: true,
  });
  target.dispatchEvent(event);
  return event;
}

function emitBurst(
  target: EventTarget,
  text: string,
  intervalMs: number
): KeyboardEvent {
  for (let i = 0; i < text.length; i += 1) {
    if (i > 0) {
      vi.advanceTimersByTime(intervalMs);
    }
    const char = text[i];
    if (char !== undefined) {
      dispatchKey(target, { key: char });
    }
  }
  vi.advanceTimersByTime(intervalMs);
  return dispatchKey(target, { key: 'Enter' });
}

describe('useBarcodeScanner', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date('2026-12-08T12:00:00Z'));
  });

  afterEach(() => {
    cleanup();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('focuses only the primary search outside editors and leaves GS1 slashes intact', () => {
    const wrapper = document.createElement('div');
    const search = document.createElement('input');
    search.dataset.primarySearch = 'true';
    search.dataset.barcodeInput = 'true';
    const secondary = document.createElement('input');
    const editable = document.createElement('div');
    editable.setAttribute('contenteditable', 'true');
    wrapper.append(secondary, search, editable);
    document.body.append(wrapper);
    try {
      const onScan = vi.fn();
      renderHook(() => {
        useSearchShortcut();
        useBarcodeScanner({ onScan });
      });
      expect(
        dispatchKey(document.body, { key: '/', ctrlKey: true }).defaultPrevented
      ).toBe(false);
      expect(dispatchKey(document.body, { key: '/' }).defaultPrevented).toBe(
        true
      );
      expect(document.activeElement).toBe(search);
      secondary.focus();
      for (const target of [
        secondary,
        editable,
        document.createElement('select'),
        document.createElement('textarea'),
      ]) {
        wrapper.append(target);
        expect(dispatchKey(target, { key: '/' }).defaultPrevented).toBe(false);
      }
      secondary.focus();
      const code = ']d2010622100100001910LOT/002';
      emitBurst(document.body, code, 10);
      expect(onScan).toHaveBeenCalledWith(code);
      expect(document.activeElement).toBe(secondary);
      vi.advanceTimersByTime(200);
      for (const key of 'ABCDLOTX') {
        dispatchKey(document.body, { key, shiftKey: true });
        vi.advanceTimersByTime(10);
      }
      emitBurst(document.body, '/123', 10);
      expect(onScan).toHaveBeenLastCalledWith('ABCDLOTX/123');
      expect(document.activeElement).toBe(secondary);
      wrapper.setAttribute('role', 'dialog');
      expect(dispatchKey(document.body, { key: '/' }).defaultPrevented).toBe(
        false
      );
    } finally {
      wrapper.remove();
    }
  });
  it('captures rapid GS1 DataMatrix ]d2 burst (< 50ms) with FNC1 \\u001D and prevents default on Enter', () => {
    const onScan = vi.fn();
    renderHook(() => useBarcodeScanner({ onScan }));

    const gs1Payload =
      ']d201062210010000191727120010MEDCARE-LOT-2601\u001D21SER9988';

    const enterEvents: KeyboardEvent[] = [];
    act(() => {
      enterEvents.push(emitBurst(window, gs1Payload, 12));
    });

    expect(onScan).toHaveBeenCalledTimes(1);
    expect(onScan).toHaveBeenCalledWith(gs1Payload);
    expect(enterEvents[0]?.defaultPrevented).toBe(true);
  });

  it('maps Ctrl+] to FNC1 \\u001D and ignores intervening Shift/Control modifier presses', () => {
    const onScan = vi.fn();
    renderHook(() => useBarcodeScanner({ onScan }));

    act(() => {
      const prefix = ']C1010622100100001910LOT42';
      for (let i = 0; i < prefix.length; i += 1) {
        if (i > 0) {
          vi.advanceTimersByTime(10);
        }
        const ch = prefix[i];
        if (ch !== undefined) {
          if (ch >= 'A' && ch <= 'Z') {
            dispatchKey(window, { key: 'Shift', shiftKey: true });
          }
          dispatchKey(window, { key: ch });
        }
      }

      vi.advanceTimersByTime(10);
      dispatchKey(window, { key: 'Control', ctrlKey: true });
      const fnc1Event = dispatchKey(window, {
        key: ']',
        code: 'BracketRight',
        ctrlKey: true,
      });
      expect(fnc1Event.defaultPrevented).toBe(true);

      const suffix = '21SN7788';
      for (const ch of suffix) {
        vi.advanceTimersByTime(10);
        dispatchKey(window, { key: ch });
      }
      vi.advanceTimersByTime(10);
      dispatchKey(window, { key: 'Enter' });
    });

    expect(onScan).toHaveBeenCalledTimes(1);
    expect(onScan).toHaveBeenCalledWith(
      ']C1010622100100001910LOT42\u001D21SN7788'
    );
  });

  it('ignores slow human typing (> 80ms between keystrokes)', () => {
    const onScan = vi.fn();
    renderHook(() => useBarcodeScanner({ onScan }));

    const enterEvents: KeyboardEvent[] = [];
    act(() => {
      enterEvents.push(emitBurst(window, '6221001000019', 90));
    });

    expect(onScan).not.toHaveBeenCalled();
    expect(enterEvents[0]?.defaultPrevented).toBe(false);
  });

  it('ignores short bursts below minLength (default 8)', () => {
    const onScan = vi.fn();
    renderHook(() => useBarcodeScanner({ onScan }));

    const enterEvents: KeyboardEvent[] = [];
    act(() => {
      enterEvents.push(emitBurst(window, '1234567', 10));
    });

    expect(onScan).not.toHaveBeenCalled();
    expect(enterEvents[0]?.defaultPrevented).toBe(false);
  });

  it('ignores rapid keystrokes inside unrelated input, textarea, select, and contentEditable elements', () => {
    const onScan = vi.fn();
    renderHook(() => useBarcodeScanner({ onScan }));

    const input = document.createElement('input');
    const textarea = document.createElement('textarea');
    const select = document.createElement('select');
    const editableDiv = document.createElement('div');
    editableDiv.setAttribute('contenteditable', 'true');
    document.body.append(input, textarea, select, editableDiv);

    try {
      act(() => {
        emitBurst(input, '6221001000019', 10);
        emitBurst(textarea, '6221001000019', 10);
        emitBurst(select, '6221001000019', 10);
        emitBurst(editableDiv, '6221001000019', 10);
      });

      expect(onScan).not.toHaveBeenCalled();
    } finally {
      input.remove();
      textarea.remove();
      select.remove();
      editableDiv.remove();
    }
  });

  it('allows rapid bursts inside allowInInputRef and data-barcode-input="true" inputs', () => {
    const onScan = vi.fn();
    const allowRef = createRef<HTMLInputElement>();
    const refInput = document.createElement('input');
    const attrInput = document.createElement('input');
    attrInput.setAttribute('data-barcode-input', 'true');
    document.body.append(refInput, attrInput);
    allowRef.current = refInput;

    renderHook(() =>
      useBarcodeScanner({
        onScan,
        allowInInputRef: allowRef,
      })
    );

    try {
      const enterEvents: KeyboardEvent[] = [];
      act(() => {
        enterEvents.push(emitBurst(refInput, '6221001000019', 10));
        vi.advanceTimersByTime(200);
        enterEvents.push(emitBurst(attrInput, '06221001000026', 10));
      });

      expect(onScan).toHaveBeenNthCalledWith(1, '6221001000019');
      expect(onScan).toHaveBeenNthCalledWith(2, '06221001000026');
      expect(enterEvents[0]?.defaultPrevented).toBe(true);
      expect(enterEvents[1]?.defaultPrevented).toBe(true);
    } finally {
      refInput.remove();
      attrInput.remove();
    }
  });

  it('does not listen when enabled is false and cleans up listener on unmount', () => {
    const onScan = vi.fn();
    const { rerender, unmount } = renderHook(
      ({ enabled }: { enabled: boolean }) =>
        useBarcodeScanner({ enabled, onScan }),
      { initialProps: { enabled: false } }
    );

    act(() => {
      emitBurst(window, '6221001000019', 10);
    });
    expect(onScan).not.toHaveBeenCalled();

    rerender({ enabled: true });
    act(() => {
      emitBurst(window, '6221001000019', 10);
    });
    expect(onScan).toHaveBeenCalledTimes(1);

    unmount();
    act(() => {
      emitBurst(window, '6221001000026', 10);
    });
    expect(onScan).toHaveBeenCalledTimes(1);
  });

  it('always invokes the latest onScan callback without missing scans', () => {
    const firstHandler = vi.fn();
    const secondHandler = vi.fn();

    const { rerender } = renderHook(
      ({ handler }: { handler: (code: string) => void }) =>
        useBarcodeScanner({ onScan: handler }),
      { initialProps: { handler: firstHandler } }
    );

    rerender({ handler: secondHandler });

    act(() => {
      emitBurst(window, '6221001000019', 10);
    });

    expect(firstHandler).not.toHaveBeenCalled();
    expect(secondHandler).toHaveBeenCalledWith('6221001000019');
  });

  it('ignores scans outside an open modal dialog and ignores repeat/IME keys', () => {
    const onScan = vi.fn();
    renderHook(() => useBarcodeScanner({ onScan }));

    const dialog = document.createElement('div');
    dialog.setAttribute('role', 'dialog');
    dialog.setAttribute('aria-modal', 'true');
    document.body.appendChild(dialog);

    try {
      act(() => {
        emitBurst(window, '6221001000019', 10);
      });
      expect(onScan).not.toHaveBeenCalled();
    } finally {
      dialog.remove();
    }

    act(() => {
      window.dispatchEvent(
        new KeyboardEvent('keydown', { key: 'Process', bubbles: true })
      );
      window.dispatchEvent(
        new KeyboardEvent('keydown', {
          key: '6',
          repeat: true,
          bubbles: true,
        })
      );
      emitBurst(window, '6221001000019', 10);
    });
    expect(onScan).toHaveBeenCalledTimes(1);
    expect(onScan).toHaveBeenCalledWith('6221001000019');
  });
});

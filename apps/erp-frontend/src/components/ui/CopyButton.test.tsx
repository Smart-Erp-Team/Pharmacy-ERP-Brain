/** @vitest-environment jsdom */
import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
} from '@testing-library/react';
import { toast } from '../../lib/toast';
import { afterEach, it, expect, vi } from 'vitest';
import { CopyButton } from './CopyButton';

afterEach(() => {
  cleanup();
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});
it('copies the exact number and resets confirmation after 1.5 seconds', async () => {
  vi.useFakeTimers();
  const writeText = vi.fn().mockResolvedValue(undefined);
  vi.stubGlobal('navigator', { clipboard: { writeText } });
  const success = vi.spyOn(toast, 'success');
  render(<CopyButton value="INV-0123" label="invoice number" />);
  const button = screen.getByRole('button', { name: 'Copy invoice number' });
  await act(async () => {
    fireEvent.click(button);
  });
  expect(writeText).toHaveBeenCalledWith('INV-0123');
  expect(success).toHaveBeenCalledOnce();
  act(() => vi.advanceTimersByTime(1499));
  expect(button.title).toBe('Copied');
  act(() => vi.advanceTimersByTime(1));
  expect(button.title).toBe('Copy invoice number');
});
it.each(['missing', 'denied'])(
  'shows manual copy guidance when clipboard is %s',
  async (mode) => {
    vi.stubGlobal(
      'navigator',
      mode === 'missing'
        ? {}
        : {
            clipboard: {
              writeText: vi.fn().mockRejectedValue(new Error('Denied')),
            },
          }
    );
    const error = vi.spyOn(toast, 'error');
    render(<CopyButton value="SKU-ABC" label="SKU" />);
    const button = screen.getByRole('button', { name: 'Copy SKU' });
    await act(async () => {
      fireEvent.click(button);
    });
    expect(error).toHaveBeenCalledWith(expect.stringContaining('manually'));
    expect(button.title).toBe('Copy SKU');
  }
);

it('does not carry copied status into another document or a pending retry', async () => {
  const writeText = vi
    .fn()
    .mockResolvedValueOnce(undefined)
    .mockImplementation(() => new Promise<void>(() => {}));
  vi.stubGlobal('navigator', { clipboard: { writeText } });
  const { rerender } = render(<CopyButton label="SKU" value="A" />);
  const copy = () => screen.getByRole('button', { name: 'Copy SKU' });
  await act(async () => {
    fireEvent.click(copy());
  });
  expect(copy().title).toBe('Copied');
  fireEvent.click(copy());
  expect(copy().title).toBe('Copy SKU');
  writeText.mockResolvedValueOnce(undefined);
  await act(async () => {
    fireEvent.click(copy());
  });
  expect(copy().title).toBe('Copied');
  rerender(<CopyButton label="SKU" value="B" />);
  expect(copy().title).toBe('Copy SKU');
  fireEvent.click(copy());
  expect(copy().title).toBe('Copy SKU');
});
it('ignores late clipboard failures after a newer successful copy', async () => {
  let rejectFirst: (reason: Error) => void = () => undefined;
  const first = new Promise<void>((_, reject) => {
    rejectFirst = reject;
  });
  const writeText = vi
    .fn()
    .mockReturnValueOnce(first)
    .mockResolvedValueOnce(undefined);
  vi.stubGlobal('navigator', { clipboard: { writeText } });
  const failure = vi.spyOn(toast, 'error');
  render(<CopyButton label="SKU" value="SKU-1" />);
  const button = screen.getByRole('button', { name: 'Copy SKU' });
  fireEvent.click(button);
  await act(async () => {
    fireEvent.click(button);
  });
  await act(async () => rejectFirst(new Error('denied')));
  expect(button.title).toBe('Copied');
  expect(failure).not.toHaveBeenCalled();
});

it('routes clipboard failures only to the inline handler when provided', async () => {
  vi.stubGlobal('navigator', {});
  const onError = vi.fn();
  const toastError = vi.spyOn(toast, 'error');
  render(<CopyButton label="token" value="token" onError={onError} />);
  await act(async () => {
    fireEvent.click(screen.getByRole('button', { name: 'Copy token' }));
  });
  expect(onError).toHaveBeenLastCalledWith(
    expect.stringContaining('Clipboard access was blocked')
  );
  expect(toastError).not.toHaveBeenCalled();
});

it('disables copying when disabled prop is true', async () => {
  const writeText = vi.fn().mockResolvedValue(undefined);
  vi.stubGlobal('navigator', { clipboard: { writeText } });
  render(<CopyButton value="SECRET-TOKEN" label="token" disabled withText />);
  const button = screen.getByRole('button', { name: 'Copy' });
  expect(button.hasAttribute('disabled')).toBe(true);
  await act(async () => {
    fireEvent.click(button);
  });
  expect(writeText).not.toHaveBeenCalled();
});

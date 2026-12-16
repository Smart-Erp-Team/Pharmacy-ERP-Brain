/** @vitest-environment jsdom */
import { act, cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import { toast } from '../../lib/toast';
import { Alert } from './Alert';
import { ToastHost } from './ToastHost';

const trace = '00-e60b3f410123456789abcdef01234567-1234567890abcdef-01';

afterEach(() => {
  cleanup();
  toast.dismiss();
  vi.restoreAllMocks();
});

it('copies the full reference from an inline alert showing only its short code', async () => {
  const user = userEvent.setup();
  render(
    <>
      <Alert variant="danger" supportRef={trace}>
        Save failed.
      </Alert>
      <ToastHost />
    </>
  );
  expect(screen.getByRole('status').textContent).toContain(
    'Support ref: e60b3f41'
  );
  expect(document.body.textContent).not.toContain(trace);
  await user.click(
    screen.getByRole('button', { name: 'Copy support reference' })
  );
  expect(await navigator.clipboard.readText()).toBe(trace);
});

it('keeps one bottom-right notification per id, clears stale support data and dismisses it', async () => {
  render(<ToastHost />);
  act(() => {
    toast.error('Unavailable', { id: 'login-error', supportRef: trace });
  });
  const first = await screen.findByText('Unavailable');
  expect(first.closest('ol')?.dataset).toMatchObject({
    xPosition: 'right',
    yPosition: 'bottom',
  });
  expect(screen.getByText('Support ref: e60b3f41')).toBeDefined();
  act(() => {
    toast.error('Invalid credentials', { id: 'login-error' });
  });
  expect(await screen.findByText('Invalid credentials')).toBeDefined();
  expect(screen.getAllByRole('listitem')).toHaveLength(1);
  expect(screen.queryByText(/Support ref:|Unavailable/)).toBeNull();
  expect(screen.queryByRole('button', { name: 'Copy ref' })).toBeNull();
  act(() => {
    toast.dismiss('login-error');
  });
  await waitFor(() =>
    expect(screen.queryByText('Invalid credentials')).toBeNull()
  );
});

it('copies the complete trace from a toast without exposing it in the description', async () => {
  const user = userEvent.setup();
  render(<ToastHost />);
  act(() => {
    toast.error('Service unavailable', {
      description: 'Try again later.',
      supportRef: trace,
    });
  });
  expect(
    await screen.findByText('Try again later. · Support ref: e60b3f41')
  ).toBeDefined();
  expect(document.body.textContent).not.toContain(trace);
  screen.getByRole('button', { name: 'Copy ref' }).focus();
  await user.keyboard('{Enter}');
  expect(await navigator.clipboard.readText()).toBe(trace);
  expect(await screen.findByText('Support reference copied')).toBeDefined();
});

it('retains the full reference for a keyboard retry after clipboard denial', async () => {
  const user = userEvent.setup();
  vi.spyOn(navigator.clipboard, 'writeText').mockRejectedValueOnce(
    new Error('Denied')
  );
  render(<ToastHost />);
  act(() => {
    toast.error('Service unavailable', { supportRef: trace });
  });
  const copy = await screen.findByRole('button', { name: 'Copy ref' });
  copy.focus();
  await user.keyboard('{Enter}');
  expect(await screen.findByText(/Allow copying and try again/)).toBeDefined();
  expect(copy.closest('li')?.dataset.removed).not.toBe('true');
  expect(document.body.textContent).not.toContain(trace);
  copy.focus();
  await user.keyboard('{Enter}');
  expect(await navigator.clipboard.readText()).toBe(trace);
});

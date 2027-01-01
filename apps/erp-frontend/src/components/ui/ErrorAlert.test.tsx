/** @vitest-environment jsdom */
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ErrorAlert } from './ErrorAlert';

afterEach(() => {
  cleanup();
});

describe('ErrorAlert', () => {
  it('returns null when error is null', () => {
    const { container } = render(
      <ErrorAlert title="Could not load" error={null} />
    );
    expect(container.firstChild).toBeNull();
  });

  it('uses error.title override, renders supportRef, and shows Retry when retryable', async () => {
    const user = userEvent.setup();
    const onRetry = vi.fn();

    render(
      <ErrorAlert
        title="Fallback title"
        error={{
          title: 'Server error',
          message: 'Service temporarily unavailable.',
          supportRef: '00-11223344556677889900aabbccddeeff-1122334455667788-01',
          isRetryable: true,
        }}
        onRetry={onRetry}
      />
    );

    expect(screen.getByText('Server error')).toBeDefined();
    expect(screen.getByText('Service temporarily unavailable.')).toBeDefined();
    expect(screen.getByText('11223344')).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Retry' }));
    expect(onRetry).toHaveBeenCalledTimes(1);
  });

  it('hides Retry when error.isRetryable is false (permanent 4xx)', () => {
    const onRetry = vi.fn();

    render(
      <ErrorAlert
        title="Could not load products"
        error={{
          title: 'Branch access restricted',
          message: 'You do not have access to this branch.',
          isRetryable: false,
        }}
        onRetry={onRetry}
      />
    );

    expect(screen.getByText('Branch access restricted')).toBeDefined();
    expect(
      screen.getByText('You do not have access to this branch.')
    ).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
  });

  it('keeps Retry visible when error.isRetryable is omitted (backwards-compatible)', () => {
    render(
      <ErrorAlert
        title="Could not load"
        error={{ message: 'Transient error' }}
        onRetry={vi.fn()}
      />
    );

    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined();
  });
});

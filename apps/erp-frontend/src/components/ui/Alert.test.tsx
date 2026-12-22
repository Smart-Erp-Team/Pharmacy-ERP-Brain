/** @vitest-environment jsdom */
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { Alert } from './Alert';

afterEach(() => {
  cleanup();
});

describe('Alert', () => {
  it('defaults to role="alert" for danger variant and role="status" for non-danger variants', () => {
    const { rerender } = render(<Alert variant="danger">Failure</Alert>);
    expect(screen.getByRole('alert').textContent).toContain('Failure');

    for (const variant of ['info', 'success', 'warning', 'ai'] as const) {
      rerender(<Alert variant={variant}>Notice {variant}</Alert>);
      expect(screen.getByRole('status').textContent).toContain(
        `Notice ${variant}`
      );
    }
  });

  it('allows overriding role explicitly', () => {
    render(
      <Alert variant="warning" role="alert">
        Account locked
      </Alert>
    );
    expect(screen.getByRole('alert').textContent).toContain('Account locked');
  });
});

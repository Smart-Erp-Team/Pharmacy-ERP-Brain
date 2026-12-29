/** @vitest-environment jsdom */
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { EnrollmentTokenModal } from './EnrollmentTokenModal';
import type { Branch, EnrollmentToken } from '../../../types/api';

const BRANCH: Branch = {
  branch_id: '11111111-2222-4111-8111-000000000001',
  organization_id: '11111111-1111-4111-8111-111111111101',
  branch_code: 'MED-DT',
  name: 'MedCare - Downtown Flagship',
  is_active: true,
  address: {
    line1: '10 Tahrir Square',
    line2: null,
    city: 'Cairo',
    region: null,
    postal_code: null,
    country_code: 'EG',
  },
  created_at: '2025-01-01T00:00:00.000Z',
  updated_at: '2025-01-01T00:00:00.000Z',
};

const EXPIRED_TOKEN: EnrollmentToken = {
  token: 'enroll_expired_token_123456',
  expires_at: '2020-01-01T00:00:00.000Z',
};

afterEach(() => {
  cleanup();
});

describe('EnrollmentTokenModal', () => {
  it('shows Expired badge, disables Copy, and lets the user generate a new token when expired', async () => {
    const user = userEvent.setup();
    const onRetry = vi.fn();
    const onClose = vi.fn();

    render(
      <EnrollmentTokenModal
        open
        branch={BRANCH}
        tokenData={EXPIRED_TOKEN}
        isLoading={false}
        errorMessage={null}
        onRetry={onRetry}
        onClose={onClose}
      />
    );

    expect(screen.getByText('Expired')).toBeDefined();
    expect(
      screen.getByRole('button', { name: 'Copy' }).hasAttribute('disabled')
    ).toBe(true);

    const regenerateButtons = screen.getAllByRole('button', {
      name: 'Generate new code',
    });
    expect(regenerateButtons).toHaveLength(1);
    await user.click(regenerateButtons[0]);
    expect(onRetry).toHaveBeenCalledTimes(1);
  });

  it('disables Done while loading and prevents closing', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();

    render(
      <EnrollmentTokenModal
        open
        branch={BRANCH}
        tokenData={null}
        isLoading
        errorMessage={null}
        onRetry={vi.fn()}
        onClose={onClose}
      />
    );

    const doneButton = screen.getByRole('button', { name: 'Done' });
    expect(doneButton.hasAttribute('disabled')).toBe(true);
    await user.click(doneButton);
    expect(onClose).not.toHaveBeenCalled();
  });

  it('renders fallback warning with Generate new token when no token and no error are present', async () => {
    const user = userEvent.setup();
    const onRetry = vi.fn();

    render(
      <EnrollmentTokenModal
        open
        branch={BRANCH}
        tokenData={null}
        isLoading={false}
        errorMessage={null}
        onRetry={onRetry}
        onClose={vi.fn()}
      />
    );

    expect(screen.getByText('No activation code available')).toBeDefined();
    await user.click(screen.getByRole('button', { name: 'Generate new code' }));
    expect(onRetry).toHaveBeenCalledTimes(1);
  });

  it('hides Retry button and shows custom errorTitle when isErrorRetryable is false (CSA-11)', () => {
    render(
      <EnrollmentTokenModal
        open
        branch={BRANCH}
        tokenData={null}
        isLoading={false}
        errorTitle="Branch unavailable"
        errorMessage="Activation codes can only be issued for an active branch."
        isErrorRetryable={false}
        onRetry={vi.fn()}
        onClose={vi.fn()}
      />
    );

    expect(screen.getByText('Branch unavailable')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
  });
});

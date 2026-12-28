/** @vitest-environment jsdom */
import { cleanup, render, screen } from '@testing-library/react';
import {
  createMemoryRouter,
  MemoryRouter,
  RouterProvider,
} from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiClientError } from '../../../lib/api/client';
import { RouteErrorPage } from './RouteErrorPage';
import { StageStatusPage } from './StageStatusPage';

afterEach(() => {
  cleanup();
});

describe('RouteErrorPage (CAT-14)', () => {
  it('renders supportRef and friendly copy when a route throws a 5xx ApiClientError', async () => {
    function ThrowingRoute(): null {
      throw new ApiClientError(
        {
          code: 'INTERNAL_SERVER_ERROR',
          message: 'Unexpected backend failure.',
          trace_id: '00-deadbeef1234567890abcdef12345678-1122334455667788-01',
        },
        500
      );
    }

    const router = createMemoryRouter(
      [
        {
          path: '/',
          element: <ThrowingRoute />,
          errorElement: <RouteErrorPage homePath="/home" />,
        },
      ],
      { initialEntries: ['/'] }
    );

    render(<RouterProvider router={router} />);

    expect(
      await screen.findByText('Unexpected backend failure.')
    ).toBeDefined();
    expect(screen.getByText('deadbeef')).toBeDefined();
  });

  it('distinguishes 404 and 403 React Router error responses', async () => {
    const router404 = createMemoryRouter(
      [
        {
          path: '/',
          loader: () => {
            throw new Response('Missing', { status: 404 });
          },
          element: <div />,
          errorElement: <RouteErrorPage homePath="/home" />,
        },
      ],
      { initialEntries: ['/'] }
    );

    render(<RouterProvider router={router404} />);
    expect(await screen.findByText('Page not found')).toBeDefined();

    cleanup();

    const router403 = createMemoryRouter(
      [
        {
          path: '/',
          loader: () => {
            throw new Response('Forbidden', { status: 403 });
          },
          element: <div />,
          errorElement: <RouteErrorPage homePath="/home" />,
        },
      ],
      { initialEntries: ['/'] }
    );

    render(<RouterProvider router={router403} />);
    expect(await screen.findByText('Access denied')).toBeDefined();
  });
});

describe('StageStatusPage (CAT-15)', () => {
  it('hides Retry when isStageTooLow is true (permanent stage mismatch)', () => {
    render(
      <MemoryRouter>
        <StageStatusPage
          pending={false}
          minStage={2}
          isStageTooLow
          homePath="/home"
          alertTitle="Stage 2 is not active on this server"
          alertMessage="This screen is unavailable on the connected server."
          isFetching={false}
          onRetry={vi.fn()}
        />
      </MemoryRouter>
    );

    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
    expect(
      screen.getByRole('link', { name: 'Back to overview' })
    ).toBeDefined();
  });

  it('shows Retry when isStageTooLow is false and hides it when isRetryable is explicitly false', () => {
    const { rerender } = render(
      <MemoryRouter>
        <StageStatusPage
          pending={false}
          minStage={2}
          isStageTooLow={false}
          homePath="/home"
          alertTitle="Unable to verify availability"
          alertMessage="Server unreachable."
          isFetching={false}
          onRetry={vi.fn()}
        />
      </MemoryRouter>
    );

    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined();

    rerender(
      <MemoryRouter>
        <StageStatusPage
          pending={false}
          minStage={2}
          isStageTooLow={false}
          isRetryable={false}
          homePath="/home"
          alertTitle="Access denied"
          alertMessage="You do not have permission."
          isFetching={false}
          onRetry={vi.fn()}
        />
      </MemoryRouter>
    );

    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
  });
});

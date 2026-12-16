/** @vitest-environment jsdom */
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { AppErrorBoundary } from '../components/ui/AppErrorBoundary';
import { ForbiddenPage } from '../features/errors/pages/ForbiddenPage';
import { NotFoundPage } from '../features/errors/pages/NotFoundPage';
import { PATHS } from '../routes/paths';
import { routes } from '../routes/router';

const detail = 'Private diagnostic from a failed render';
function BrokenPage(): never {
  throw new Error(detail);
}

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllEnvs();
});

it.each(['/broken', '/missing', PATHS.FORBIDDEN])(
  'recovers from %s through the same router without a page reload',
  async (path) => {
    const user = userEvent.setup();
    vi.stubEnv('DEV', false);
    if (path === '/broken')
      vi.spyOn(console, 'error').mockImplementation(() => undefined);
    const router = createMemoryRouter(
      [
        {
          element: routes[0]?.element,
          errorElement: routes[0]?.errorElement,
          children: [
            { path: PATHS.HOME, element: <h1>Safe overview</h1> },
            { path: '/broken', element: <BrokenPage /> },
            {
              path: PATHS.FORBIDDEN,
              element: <ForbiddenPage homePath={PATHS.HOME} />,
            },
            { path: '*', element: <NotFoundPage homePath={PATHS.HOME} /> },
          ],
        },
      ],
      { initialEntries: [path] }
    );
    render(<RouterProvider router={router} />);
    if (path === '/broken') {
      expect(screen.getByRole('button', { name: 'Reload page' })).toBeDefined();
      expect(document.body.textContent).not.toContain(detail);
    }
    await user.click(screen.getByRole('link', { name: 'Back to overview' }));
    expect(
      await screen.findByRole('heading', { name: 'Safe overview' })
    ).toBeDefined();
    expect(router.state.location.pathname).toBe(PATHS.HOME);
  }
);

it('shows the diagnostic for a route loader failure in development', async () => {
  vi.stubEnv('DEV', true);
  const router = createMemoryRouter([
    {
      path: PATHS.HOME,
      errorElement: routes[0]?.errorElement,
      loader: () => {
        throw new Error(detail);
      },
      hydrateFallbackElement: <span>Loading</span>,
      element: <p>Page</p>,
    },
  ]);
  render(<RouterProvider router={router} />);
  expect(await screen.findByText(detail)).toBeDefined();
  expect(screen.getByRole('button', { name: 'Reload page' })).toBeDefined();
});

it('provides recovery even when the router cannot mount', () => {
  vi.spyOn(console, 'error').mockImplementation(() => undefined);
  render(
    <AppErrorBoundary homePath={PATHS.HOME}>
      <BrokenPage />
    </AppErrorBoundary>
  );
  expect(screen.getByRole('button', { name: 'Reload page' })).toBeDefined();
  expect(
    screen.getByRole('link', { name: 'Back to overview' }).getAttribute('href')
  ).toBe(PATHS.HOME);
  expect(document.body.textContent).not.toContain(detail);
});

it('recovers via RouteErrorPage errorElement on the root path for public and authenticated crashes', async () => {
  vi.stubEnv('DEV', false);
  vi.spyOn(console, 'error').mockImplementation(() => undefined);
  const router = createMemoryRouter(
    [
      {
        element: routes[0]?.element,
        errorElement: routes[0]?.errorElement,
        children: [{ path: PATHS.HOME, element: <BrokenPage /> }],
      },
    ],
    { initialEntries: [PATHS.HOME] }
  );
  render(<RouterProvider router={router} />);
  expect(
    await screen.findByRole('heading', {
      name: 'This page could not be displayed',
    })
  ).toBeDefined();
  expect(screen.getByRole('button', { name: 'Reload page' })).toBeDefined();
  expect(
    screen.getByRole('link', { name: 'Back to overview' }).getAttribute('href')
  ).toBe(PATHS.HOME);
  expect(document.body.textContent).not.toContain(detail);
});

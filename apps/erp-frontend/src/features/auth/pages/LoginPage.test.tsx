/** @vitest-environment jsdom */
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
} from 'vitest';
import { setupServer } from 'msw/node';
import { cleanup, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Route, Routes } from 'react-router-dom';
import { toast } from '../../../lib/toast';
import { ToastHost } from '../../../components/ui/ToastHost';
import { handlers } from '../../../mocks/handlers';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { PublicOnlyRoute } from '../../../routes/PublicOnlyRoute';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import { resolveRedirectPath } from '../../../routes/paths';
import { LoginPage } from './LoginPage';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
afterEach(() => {
  cleanup();
  server.resetHandlers();
  toast.dismiss();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
});
afterAll(() => server.close());

beforeEach(() => {
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  useAuthStore.setState({
    activeNode: 'cloud',
    currentUser: null,
    isAuthenticated: false,
    isInitializing: false,
  });
});

const signIn = async () => {
  const user = userEvent.setup();
  await user.type(screen.getByLabelText('Organization code'), 'PHARMAPLUS');
  await user.type(screen.getByLabelText('Username'), 'fa.pharmacist');
  await user.type(screen.getByLabelText('Password'), 'password123');
  await user.click(screen.getByRole('button', { name: 'Sign in' }));
};

describe('LoginPage', () => {
  it('renders the sign-in screen', () => {
    renderWithProviders(<LoginPage />, { initialEntries: ['/login'] });

    expect(screen.getByRole('heading', { name: 'Sign in' })).toBeDefined();
  });

  it('redirects to the originally requested route after sign in', async () => {
    renderWithProviders(
      <Routes>
        <Route
          path="/login"
          element={<LoginPage resolveDestination={resolveRedirectPath} />}
        />
        <Route path="/inventory" element={<div>Inventory Target</div>} />
      </Routes>,
      {
        initialEntries: [
          { pathname: '/login', state: { from: { pathname: '/inventory' } } },
        ],
      }
    );

    await signIn();

    expect(await screen.findByText('Inventory Target')).toBeDefined();
  });

  it('redirects to home when no original route was requested', async () => {
    renderWithProviders(
      <Routes>
        <Route
          path="/login"
          element={<LoginPage resolveDestination={resolveRedirectPath} />}
        />
        <Route path="/" element={<div>Home Target</div>} />
      </Routes>,
      { initialEntries: ['/login'] }
    );

    await signIn();

    expect(await screen.findByText('Home Target')).toBeDefined();
  });

  it('toggles between Cloud Hub and BranchLocal and shows activation link on BranchLocal', async () => {
    const user = userEvent.setup();
    renderWithProviders(
      <LoginPage activateBranchPath="/activate-branch" homePath="/" />,
      {
        initialEntries: ['/login'],
      }
    );

    const cloudButton = screen.getByRole('button', { name: 'Cloud Hub' });
    const localButton = screen.getByRole('button', { name: 'BranchLocal' });

    expect(cloudButton.getAttribute('aria-pressed')).toBe('true');
    expect(localButton.getAttribute('aria-pressed')).toBe('false');
    expect(
      screen.getByRole('link', { name: 'Back to home' }).getAttribute('href')
    ).toBe('/');
    expect(
      screen.queryByRole('link', { name: 'Activate branch device' })
    ).toBeNull();
    expect(
      screen.getByText(
        'Forgot your password? Contact your pharmacy administrator to reset your account.'
      )
    ).toBeDefined();
    expect(screen.queryByRole('link', { name: /forgot password/i })).toBeNull();

    await user.click(localButton);

    expect(useAuthStore.getState().activeNode).toBe('branchLocal');
    expect(cloudButton.getAttribute('aria-pressed')).toBe('false');
    expect(localButton.getAttribute('aria-pressed')).toBe('true');
    expect(screen.queryByRole('link', { name: 'Back to home' })).toBeNull();
    const activateLink = screen.getByRole('link', {
      name: 'Activate branch device',
    });
    expect(activateLink.getAttribute('href')).toBe('/activate-branch');

    await user.click(cloudButton);
    expect(useAuthStore.getState().activeNode).toBe('cloud');
    expect(cloudButton.getAttribute('aria-pressed')).toBe('true');
    expect(
      screen.getByRole('link', { name: 'Back to home' }).getAttribute('href')
    ).toBe('/');
    expect(
      screen.queryByRole('link', { name: 'Activate branch device' })
    ).toBeNull();
  });

  it('preserves query parameters and hash in state.from after sign in', async () => {
    renderWithProviders(
      <Routes>
        <Route
          path="/login"
          element={
            <LoginPage homePath="/" resolveDestination={resolveRedirectPath} />
          }
        />
        <Route
          path="/inventory"
          element={
            <div data-testid="inventory-target">Inventory Deep Link</div>
          }
        />
      </Routes>,
      {
        initialEntries: [
          {
            pathname: '/login',
            state: {
              from: {
                pathname: '/inventory',
                search: '?stock_status=LOW_STOCK',
                hash: '#alerts',
              },
            },
          },
        ],
      }
    );

    await signIn();

    expect(await screen.findByTestId('inventory-target')).toBeDefined();
  });

  it('re-enables Sign in when switching active node after a 401 rejection', async () => {
    const user = userEvent.setup();
    renderWithProviders(
      <>
        <LoginPage />
        <ToastHost />
      </>,
      { initialEntries: ['/login'] }
    );

    await user.type(screen.getByLabelText('Organization code'), 'MEDCARE');
    await user.type(screen.getByLabelText('Username'), 'admin@medcare.test');
    await user.type(screen.getByLabelText('Password'), 'invalid');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(
      (await screen.findAllByText('Invalid organization code or credentials.'))
        .length
    ).toBeGreaterThan(0);

    await user.click(screen.getByRole('button', { name: 'BranchLocal' }));

    const submitButton = screen.getByRole('button', { name: 'Sign in' });
    expect(submitButton.hasAttribute('disabled')).toBe(false);
  });
});

describe('PublicOnlyRoute', () => {
  it('renders the login screen for unauthenticated users', () => {
    renderWithProviders(
      <Routes>
        <Route
          path="/login"
          element={
            <PublicOnlyRoute>
              <div>Login Content</div>
            </PublicOnlyRoute>
          }
        />
      </Routes>,
      { initialEntries: ['/login'] }
    );

    expect(screen.getByText('Login Content')).toBeDefined();
  });

  it('redirects authenticated users to the resolved destination', () => {
    useAuthStore.setState({ isAuthenticated: true });

    renderWithProviders(
      <Routes>
        <Route
          path="/login"
          element={
            <PublicOnlyRoute>
              <div>Login Content</div>
            </PublicOnlyRoute>
          }
        />
        <Route path="/inventory" element={<div>Inventory Target</div>} />
      </Routes>,
      {
        initialEntries: [
          { pathname: '/login', state: { from: { pathname: '/inventory' } } },
        ],
      }
    );

    expect(screen.getByText('Inventory Target')).toBeDefined();
  });

  it('renders loading splash instead of blank screen while isInitializing is true', () => {
    useAuthStore.setState({ isInitializing: true });

    renderWithProviders(
      <Routes>
        <Route
          path="/login"
          element={
            <PublicOnlyRoute>
              <div>Login Content</div>
            </PublicOnlyRoute>
          }
        />
      </Routes>,
      { initialEntries: ['/login'] }
    );

    expect(screen.getByTestId('loading-spinner')).toBeDefined();
    expect(screen.queryByText('Login Content')).toBeNull();
  });
});

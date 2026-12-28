/** @vitest-environment jsdom */
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
  vi,
} from 'vitest';
import { delay, http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import {
  act,
  cleanup,
  fireEvent,
  screen,
  waitFor,
} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { toast } from '../../../lib/toast';
import { handlers, resetMockAuth } from '../../../mocks/handlers';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import { LoginForm } from './LoginForm';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
afterEach(() => {
  vi.useRealTimers();
  cleanup();
  server.resetHandlers();
  resetMockAuth();
  toast.dismiss();
  tokenStorage.clearTokens();
  tokenStorage.setLastOrganizationCode(null);
});
afterAll(() => server.close());

const initialLoginAction = useAuthStore.getState().login;

const createDeferred = () => {
  let resolve: () => void = () => undefined;
  const promise = new Promise<void>((res) => {
    resolve = res;
  });
  return { promise, resolve };
};

const getFormControls = () => ({
  organizationInput:
    screen.getByLabelText<HTMLInputElement>('Organization code'),
  usernameInput: screen.getByLabelText<HTMLInputElement>('Username'),
  passwordInput: screen.getByLabelText<HTMLInputElement>('Password'),
  submitButton: screen.getByRole<HTMLButtonElement>('button', {
    name: /Sign in|Signing in…|Please wait|Locked/,
  }),
});

beforeEach(() => {
  tokenStorage.setLastOrganizationCode(null);
  useAuthStore.setState({
    currentUser: null,
    organizationCode: null,
    activeBranchId: null,
    isAuthenticated: false,
    isInitializing: false,
    initError: null,
    login: initialLoginAction,
  });
});

const fillCredentials = async (
  user: ReturnType<typeof userEvent.setup>,
  password = 'password123'
) => {
  await user.type(screen.getByLabelText('Organization code'), 'PHARMAPLUS');
  await user.type(screen.getByLabelText('Username'), 'fa.pharmacist');
  await user.type(screen.getByLabelText('Password'), password);
};

describe('LoginForm', () => {
  it('renders labeled credential fields', () => {
    renderWithProviders(<LoginForm onSuccess={vi.fn()} />);

    expect(screen.getByLabelText('Organization code')).toBeDefined();
    expect(screen.getByLabelText('Username')).toBeDefined();
    expect(screen.getByLabelText('Password')).toBeDefined();
  });

  it('shows validation errors and blocks submit when fields are empty', async () => {
    const user = userEvent.setup();
    const onSuccess = vi.fn();
    renderWithProviders(<LoginForm onSuccess={onSuccess} />);

    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(
      await screen.findByText('Organization code is required')
    ).toBeDefined();
    expect(screen.getByText('Username is required')).toBeDefined();
    expect(screen.getByText('Password is required')).toBeDefined();
    expect(onSuccess).not.toHaveBeenCalled();
  });

  it('signs in and notifies success for valid credentials', async () => {
    const user = userEvent.setup();
    const onSuccess = vi.fn();
    renderWithProviders(<LoginForm onSuccess={onSuccess} />);

    await fillCredentials(user);
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    await waitFor(() => expect(onSuccess).toHaveBeenCalledTimes(1));
    expect(await screen.findByText('Signed in successfully')).toBeDefined();
  });

  it('notifies an error for invalid credentials', async () => {
    const user = userEvent.setup();
    const onSuccess = vi.fn();
    renderWithProviders(<LoginForm onSuccess={onSuccess} />);

    await fillCredentials(user, 'invalid');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(
      await screen.findByText('Invalid organization code or credentials.')
    ).toBeDefined();
    expect(onSuccess).not.toHaveBeenCalled();
  });

  it('shows a copyable server error even if the response names a login field', async () => {
    const user = userEvent.setup();
    server.use(
      http.post('*/api/v1/auth/login', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Login temporarily unavailable.',
              details: [{ field: 'username', issue: 'Lookup failed.' }],
              trace_id: 'login-503',
            },
          },
          { status: 503 }
        )
      )
    );
    renderWithProviders(<LoginForm onSuccess={vi.fn()} />);
    await fillCredentials(user);
    await user.click(getFormControls().submitButton);
    expect(
      await screen.findByText('Login temporarily unavailable.')
    ).toBeDefined();
    expect(screen.getByText('Support ref: login-503')).toBeDefined();
    expect(screen.getAllByRole('listitem')).toHaveLength(1);
  });

  it('maps server field errors onto the matching inputs', async () => {
    const user = userEvent.setup();
    server.use(
      http.post('*/api/v1/auth/login', () =>
        HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'Validation failed',
              details: [
                {
                  field: 'username',
                  issue: 'Unknown username (Ref: trace-login-validation-001)',
                },
              ],
              trace_id: 'trace-login-validation-001',
            },
          },
          { status: 422 }
        )
      )
    );
    renderWithProviders(<LoginForm onSuccess={vi.fn()} />);

    await fillCredentials(user);
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByText('Unknown username')).toBeDefined();
  });

  it('disables all inputs and the submit button while submitting and stays locked after success', async () => {
    const user = userEvent.setup();
    const onSuccess = vi.fn();
    const gate = createDeferred();
    let loginRequests = 0;

    server.use(
      http.post('*/api/v1/auth/login', async () => {
        loginRequests += 1;
        await gate.promise;
      })
    );
    renderWithProviders(<LoginForm onSuccess={onSuccess} />);

    await fillCredentials(user);
    const { organizationInput, usernameInput, passwordInput, submitButton } =
      getFormControls();
    await user.click(submitButton);

    await waitFor(() => {
      expect(organizationInput.disabled).toBe(true);
      expect(usernameInput.disabled).toBe(true);
      expect(passwordInput.disabled).toBe(true);
      expect(submitButton.disabled).toBe(true);
      expect(submitButton.textContent).toContain('Signing in…');
      expect(submitButton.getAttribute('aria-busy')).toBe('true');
    });

    gate.resolve();
    await waitFor(() => expect(onSuccess).toHaveBeenCalledTimes(1));
    expect(await screen.findByText('Signed in successfully')).toBeDefined();

    // Remains locked across redirect so no second submit can fire.
    expect(organizationInput.disabled).toBe(true);
    expect(usernameInput.disabled).toBe(true);
    expect(passwordInput.disabled).toBe(true);
    expect(submitButton.disabled).toBe(true);
    expect(submitButton.textContent).toContain('Signing in…');

    const form = submitButton.closest('form');
    if (form) {
      fireEvent.submit(form);
    }
    await user.click(submitButton);

    expect(loginRequests).toBe(1);
    expect(onSuccess).toHaveBeenCalledTimes(1);
  });

  it('sends only one login request on rapid double-click on Sign in', async () => {
    const user = userEvent.setup({ delay: null });
    const onSuccess = vi.fn();
    const gate = createDeferred();
    const loginSpy = vi.fn(initialLoginAction);
    useAuthStore.setState({ login: loginSpy });
    let loginRequests = 0;

    server.use(
      http.post('*/api/v1/auth/login', async () => {
        loginRequests += 1;
        await gate.promise;
      })
    );
    renderWithProviders(<LoginForm onSuccess={onSuccess} />);

    await fillCredentials(user);
    const button = screen.getByRole('button', { name: 'Sign in' });
    await user.dblClick(button);

    await waitFor(() => expect(loginRequests).toBe(1));
    gate.resolve();

    await waitFor(() => expect(onSuccess).toHaveBeenCalledTimes(1));
    expect(loginSpy).toHaveBeenCalledTimes(1);
    expect(loginRequests).toBe(1);
  });

  it('sends only one login request on rapid double-Enter while in flight', async () => {
    const user = userEvent.setup({ delay: null });
    const onSuccess = vi.fn();
    const gate = createDeferred();
    const loginSpy = vi.fn(initialLoginAction);
    useAuthStore.setState({ login: loginSpy });
    let loginRequests = 0;

    server.use(
      http.post('*/api/v1/auth/login', async () => {
        loginRequests += 1;
        await gate.promise;
      })
    );
    renderWithProviders(<LoginForm onSuccess={onSuccess} />);

    await fillCredentials(user);
    await user.keyboard('{Enter}{Enter}');

    await waitFor(() => expect(loginRequests).toBe(1));
    gate.resolve();

    await waitFor(() => expect(onSuccess).toHaveBeenCalledTimes(1));
    expect(loginSpy).toHaveBeenCalledTimes(1);
    expect(loginRequests).toBe(1);
  });

  it('holds submit during cooldown, blocks identical 401 credentials without stacking toasts, and unlocks once credentials change', async () => {
    const user = userEvent.setup();
    const onSuccess = vi.fn();
    let loginRequests = 0;

    server.use(
      http.post('*/api/v1/auth/login', async ({ request }) => {
        loginRequests += 1;
        const raw: unknown = await request.clone().json();
        const password =
          typeof raw === 'object' && raw !== null && 'password' in raw
            ? raw.password
            : null;
        if (password === 'invalid') {
          return HttpResponse.json(
            {
              error: {
                code: 'UNAUTHORIZED',
                message: 'Invalid credentials',
                details: [],
                trace_id: 'trace-401-hold',
              },
            },
            { status: 401 }
          );
        }
        return undefined;
      })
    );

    renderWithProviders(<LoginForm onSuccess={onSuccess} cooldownMs={150} />);

    await fillCredentials(user, 'invalid');
    const { organizationInput, usernameInput, passwordInput, submitButton } =
      getFormControls();
    await user.click(submitButton);

    expect(
      await screen.findByText('Invalid organization code or credentials.')
    ).toBeDefined();
    expect(organizationInput.disabled).toBe(false);
    expect(usernameInput.disabled).toBe(false);
    expect(passwordInput.disabled).toBe(false);
    expect(submitButton.disabled).toBe(true);
    expect(submitButton.textContent).toMatch(/Please wait/);
    expect(
      screen.getByText('Update your credentials before trying again.')
    ).toBeDefined();

    // Spam clicks and Enter during cooldown and after cooldown while unchanged send 0 extra requests.
    await user.click(submitButton);
    await user.keyboard('{Enter}{Enter}');
    await waitFor(() => expect(submitButton.textContent).toBe('Sign in'));
    expect(submitButton.disabled).toBe(true);
    await user.click(submitButton);
    await user.keyboard('{Enter}');

    expect(loginRequests).toBe(1);
    expect(
      screen.getAllByText('Invalid organization code or credentials.')
    ).toHaveLength(1);

    // Editing any credential unlocks Sign in once cooldown has elapsed.
    await user.clear(passwordInput);
    await user.type(passwordInput, 'password123');
    expect(submitButton.disabled).toBe(false);
    expect(
      screen.queryByText('Update your credentials before trying again.')
    ).toBeNull();

    await user.click(submitButton);
    await waitFor(() => expect(onSuccess).toHaveBeenCalledTimes(1));
    expect(loginRequests).toBe(2);
  });

  it('holds submit during cooldown after 422 field errors then allows retry', async () => {
    const user = userEvent.setup();
    const onSuccess = vi.fn();
    let attempt = 0;
    server.use(
      http.post('*/api/v1/auth/login', () => {
        attempt += 1;
        if (attempt === 1) {
          return HttpResponse.json(
            {
              error: {
                code: 'VALIDATION_ERROR',
                message: 'Validation failed',
                details: [{ field: 'username', issue: 'Unknown username' }],
                trace_id: 'trace-login-validation-002',
              },
            },
            { status: 422 }
          );
        }
        return undefined;
      })
    );
    renderWithProviders(<LoginForm onSuccess={onSuccess} cooldownMs={150} />);

    await fillCredentials(user);
    const { organizationInput, usernameInput, passwordInput, submitButton } =
      getFormControls();
    await user.click(submitButton);

    expect(await screen.findByText('Unknown username')).toBeDefined();
    expect(organizationInput.disabled).toBe(false);
    expect(usernameInput.disabled).toBe(false);
    expect(passwordInput.disabled).toBe(false);
    expect(submitButton.disabled).toBe(true);

    await waitFor(() => {
      expect(submitButton.disabled).toBe(false);
      expect(submitButton.textContent).toBe('Sign in');
    });

    await user.click(submitButton);
    await waitFor(() => expect(onSuccess).toHaveBeenCalledTimes(1));
  });

  it('holds submit during cooldown after a network error then allows retry with same credentials and deduplicates toasts', async () => {
    const user = userEvent.setup();
    const onSuccess = vi.fn();
    let attempt = 0;
    server.use(
      http.post('*/api/v1/auth/login', () => {
        attempt += 1;
        if (attempt <= 2) {
          return HttpResponse.error();
        }
        return undefined;
      })
    );
    renderWithProviders(<LoginForm onSuccess={onSuccess} cooldownMs={150} />);

    await fillCredentials(user);
    const { organizationInput, usernameInput, passwordInput, submitButton } =
      getFormControls();
    await user.click(submitButton);

    expect(
      await screen.findByText(
        'Cannot reach the server. Check your connection and try again.'
      )
    ).toBeDefined();
    expect(organizationInput.disabled).toBe(false);
    expect(usernameInput.disabled).toBe(false);
    expect(passwordInput.disabled).toBe(false);
    expect(submitButton.disabled).toBe(true);
    expect(submitButton.textContent).toMatch(/Please wait/);

    await waitFor(() => {
      expect(submitButton.disabled).toBe(false);
      expect(submitButton.textContent).toBe('Sign in');
    });

    // Second network failure updates the single deduplicated toast instead of stacking.
    await user.click(submitButton);
    await waitFor(() => expect(attempt).toBe(2));
    expect(
      screen.getAllByText(
        'Cannot reach the server. Check your connection and try again.'
      )
    ).toHaveLength(1);

    await waitFor(() => expect(submitButton.disabled).toBe(false));
    await user.click(submitButton);
    await waitFor(() => expect(onSuccess).toHaveBeenCalledTimes(1));
  });

  it('still handles delayed single submit cleanly', async () => {
    const user = userEvent.setup();
    const onSuccess = vi.fn();
    server.use(
      http.post('*/api/v1/auth/login', async () => {
        await delay(50);
      })
    );
    renderWithProviders(<LoginForm onSuccess={onSuccess} />);

    const button = screen.getByRole('button', { name: 'Sign in' });
    await fillCredentials(user);
    await user.click(button);

    await waitFor(() => expect(button.hasAttribute('disabled')).toBe(true));
    await waitFor(() => expect(onSuccess).toHaveBeenCalledTimes(1));
  });

  it('shows a 5-minute MM:SS lockout countdown on 403 FORBIDDEN, disables submit, ticks 05:00 -> 04:59 -> 00:00, and auto-clears at 00:00', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] });
    const user = userEvent.setup();
    const onSuccess = vi.fn();
    renderWithProviders(<LoginForm onSuccess={onSuccess} />);

    await user.type(screen.getByLabelText('Organization code'), 'PHARMAPLUS');
    await user.type(screen.getByLabelText('Username'), 'locked.user');
    await user.type(screen.getByLabelText('Password'), 'wrongpass');

    const { submitButton } = getFormControls();
    await user.click(submitButton);

    const alert = await screen.findByRole('alert');
    expect(alert.textContent).toContain(
      'Account temporarily locked after 5 failed attempts. Try again in 05:00.'
    );
    expect(submitButton.disabled).toBe(true);
    expect(onSuccess).not.toHaveBeenCalled();

    act(() => {
      vi.advanceTimersByTime(1000);
    });
    expect(screen.getByRole('alert').textContent).toContain(
      'Account temporarily locked after 5 failed attempts. Try again in 04:59.'
    );
    expect(submitButton.disabled).toBe(true);

    act(() => {
      vi.advanceTimersByTime(299_000);
    });
    expect(screen.queryByRole('alert')).toBeNull();
    expect(submitButton.disabled).toBe(false);
    expect(submitButton.textContent).toBe('Sign in');
  });

  it('falls back to error.details lockout_end when Retry-After header is absent and clears lockout when username or organization_code is edited', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] });
    const user = userEvent.setup();
    server.use(
      http.post('*/api/v1/auth/login', () =>
        HttpResponse.json(
          {
            error: {
              code: 'FORBIDDEN',
              message: 'Account temporarily locked.',
              details: [
                {
                  field: 'lockout_end',
                  issue: new Date(Date.now() + 300_000).toISOString(),
                },
              ],
              trace_id: 'trace-lockout-details',
            },
          },
          { status: 403 }
        )
      )
    );

    renderWithProviders(<LoginForm onSuccess={vi.fn()} />);

    const { organizationInput, usernameInput, passwordInput, submitButton } =
      getFormControls();
    await user.type(organizationInput, 'PHARMAPLUS');
    await user.type(usernameInput, 'locked.user');
    await user.type(passwordInput, 'wrongpass');
    await user.click(submitButton);

    expect((await screen.findByRole('alert')).textContent).toContain(
      'Account temporarily locked after 5 failed attempts. Try again in 05:00.'
    );
    expect(submitButton.disabled).toBe(true);

    // Editing password alone keeps lockout active.
    await user.type(passwordInput, '2');
    expect(screen.getByRole('alert')).toBeDefined();
    expect(submitButton.disabled).toBe(true);

    // Editing username clears lockout immediately.
    await user.clear(usernameInput);
    await user.type(usernameInput, 'other.user');
    expect(screen.queryByRole('alert')).toBeNull();
    expect(submitButton.disabled).toBe(false);

    // Re-trigger lockout and verify editing organization_code also clears it.
    await user.click(submitButton);
    expect(await screen.findByRole('alert')).toBeDefined();
    expect(submitButton.disabled).toBe(true);

    await user.type(organizationInput, '2');
    expect(screen.queryByRole('alert')).toBeNull();
    expect(submitButton.disabled).toBe(false);
  });

  it('surfaces unmapped 422 root details in toast instead of dropping them (CSA-13)', async () => {
    const user = userEvent.setup();
    server.use(
      http.post('*/api/v1/auth/login', () =>
        HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'Validation failed.',
              details: [
                {
                  field: '',
                  issue: 'Organization sign-in is temporarily paused.',
                },
              ],
              trace_id: 'trace-login-unmapped-422',
            },
          },
          { status: 422 }
        )
      )
    );
    renderWithProviders(<LoginForm onSuccess={vi.fn()} cooldownMs={0} />);

    await fillCredentials(user);
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(
      await screen.findByText(/Organization sign-in is temporarily paused\./i)
    ).toBeDefined();
  });
});

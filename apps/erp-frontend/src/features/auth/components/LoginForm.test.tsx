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
import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { toast } from 'react-toastify';
import { handlers, resetMockAuth } from '../../../mocks/handlers';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import { LoginForm } from './LoginForm';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
afterEach(() => {
  cleanup();
  server.resetHandlers();
  resetMockAuth();
  toast.dismiss();
  tokenStorage.clearTokens();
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
    name: /Sign in|Signing in…|Please wait/,
  }),
});

beforeEach(() => {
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

  it('maps server field errors onto the matching inputs', async () => {
    const user = userEvent.setup();
    server.use(
      http.post('*/api/v1/auth/login', () =>
        HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'Validation failed',
              details: [{ field: 'username', issue: 'Unknown username' }],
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
});

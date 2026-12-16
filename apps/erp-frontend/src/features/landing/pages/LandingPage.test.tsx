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
import { cleanup, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { setupServer } from 'msw/node';
import { Route, Routes } from 'react-router-dom';
import { syncApiClientBaseUrl } from '../../../lib/api/client';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { toast } from '../../../lib/toast';
import {
  handlers,
  resetMockAuth,
  resetMockLocalNode,
} from '../../../mocks/handlers';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import { LandingPage } from './LandingPage';

const server = setupServer(...handlers);
const initialSwitchNode = useAuthStore.getState().switchNode;

beforeAll(() => server.listen());
afterAll(() => server.close());

beforeEach(() => {
  server.resetHandlers();
  resetMockAuth();
  resetMockLocalNode();
  toast.dismiss();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  useAuthStore.setState({
    activeNode: 'cloud',
    currentUser: null,
    organizationCode: null,
    activeBranchId: null,
    isAuthenticated: false,
    isInitializing: false,
    initError: null,
    initSupportRef: undefined,
    switchNode: initialSwitchNode,
  });
});

afterEach(() => {
  cleanup();
  toast.dismiss();
  useAuthStore.setState({ switchNode: initialSwitchNode });
});

describe('LandingPage', () => {
  it('renders all six sections, verified anchor targets, honest AI labels, and fires zero API calls', () => {
    const requestedPaths: string[] = [];
    const onRequest = ({ request }: { request: Request }) => {
      requestedPaths.push(new URL(request.url).pathname);
    };
    server.events.on('request:start', onRequest);

    try {
      renderWithProviders(
        <LandingPage
          loginPath="/login"
          activateBranchPath="/activate-branch"
        />,
        { initialEntries: ['/'] }
      );

      expect(
        screen.getByText('Multi-Branch Pharmacy ERP · Cloud + Offline POS')
      ).toBeDefined();
      expect(
        screen.getByRole('heading', {
          level: 1,
          name: 'Run every pharmacy branch smoothly — online or offline.',
        })
      ).toBeDefined();
      expect(
        screen
          .getByRole('link', { name: 'Sign in to Cloud Hub' })
          .getAttribute('href')
      ).toBe('/login');
      expect(
        screen.getByRole('button', { name: 'Get Started / New Organization' })
      ).toBeDefined();

      // Anchor targets exist on the page
      for (const [label, targetId] of [
        ['Capabilities', 'capabilities'],
        ['Offline POS', 'offline-pos'],
        ['AI Readiness', 'ai-readiness'],
      ] as const) {
        const navLink = screen.getByRole('link', { name: label });
        expect(navLink.getAttribute('href')).toBe(`#${targetId}`);
        expect(document.getElementById(targetId)).not.toBeNull();
      }

      // All 6 capability cards
      for (const title of [
        'FEFO Batch & Expiry Control',
        'Offline-First Cashier POS',
        'Multi-UOM Catalog & Pricing',
        'Multi-Branch & Role Governance',
        'Immutable Audit & Stock Ledger',
        'AI-Ready Canonical Layer',
      ]) {
        expect(screen.getByRole('heading', { name: title })).toBeDefined();
      }

      // All 3 architecture workflow steps
      for (const stepTitle of [
        '1. Manage in Cloud Hub',
        '2. Activate Branch Terminals',
        '3. Sell Offline & Auto-Sync',
      ]) {
        expect(screen.getByRole('heading', { name: stepTitle })).toBeDefined();
      }

      // Honest distinction between live and planned AI
      expect(screen.getByText('Canonical Live · AI Planned')).toBeDefined();
      expect(screen.getByText('Planned AI')).toBeDefined();

      // Footer
      expect(
        screen.getByText('ForgeERP · Multi-Tenant Pharmacy Operations Platform')
      ).toBeDefined();

      // Zero prohibited public API requests
      expect(requestedPaths).toEqual([]);
    } finally {
      server.events.removeListener('request:start', onRequest);
    }
  });

  it('opens the onboarding modal, focuses its primary link, closes on Escape with focus return, and closes on Close button', async () => {
    const user = userEvent.setup();
    renderWithProviders(
      <LandingPage loginPath="/login" activateBranchPath="/activate-branch" />,
      { initialEntries: ['/'] }
    );

    const trigger = screen.getByRole('button', {
      name: 'Get Started / New Organization',
    });
    await user.click(trigger);

    const dialog = screen.getByRole('dialog', {
      name: 'Get Started with ForgeERP',
    });
    expect(dialog).toBeDefined();
    expect(
      within(dialog).getByText(/self-service SaaS subscription/i)
    ).toBeDefined();
    const signInAction = within(dialog).getByRole('link', {
      name: /Already have an Organization Code\? Sign in/i,
    });
    expect(signInAction.getAttribute('href')).toBe('/login');
    expect(document.activeElement).toBe(signInAction);

    // Close with Escape and verify focus restoration
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(trigger);

    // Re-open and close with Close button
    await user.click(trigger);
    expect(screen.getByRole('dialog')).toBeDefined();
    await user.click(
      within(screen.getByRole('dialog')).getByRole('button', { name: 'Close' })
    );
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('toggles mobile navigation menu and dismisses it on Escape', async () => {
    const user = userEvent.setup();
    renderWithProviders(
      <LandingPage loginPath="/login" activateBranchPath="/activate-branch" />,
      { initialEntries: ['/'] }
    );

    const toggle = screen.getByRole('button', {
      name: 'Open navigation menu',
    });
    expect(toggle.getAttribute('aria-expanded')).toBe('false');

    await user.click(toggle);
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    const mobileNav = screen.getByRole('navigation', {
      name: 'Mobile navigation',
    });
    expect(
      within(mobileNav).getByRole('button', { name: 'Activate Terminal' })
    ).toBeDefined();

    await user.keyboard('{Escape}');
    expect(
      screen.queryByRole('navigation', { name: 'Mobile navigation' })
    ).toBeNull();
    expect(document.activeElement).toBe(toggle);
  });

  it('activates BranchLocal from the onboarding modal CTA and disables competing transitions while switching', async () => {
    const user = userEvent.setup({ delay: null });
    let resolveSwitch: (() => void) | undefined;
    const switchSpy = vi.fn(
      () =>
        new Promise<void>((resolve) => {
          resolveSwitch = () => {
            useAuthStore.setState({ activeNode: 'branchLocal' });
            resolve();
          };
        })
    );
    useAuthStore.setState({ switchNode: switchSpy });

    renderWithProviders(
      <Routes>
        <Route
          path="/"
          element={
            <LandingPage
              loginPath="/login"
              activateBranchPath="/activate-branch"
            />
          }
        />
        <Route
          path="/activate-branch"
          element={<h1>Activate Branch Target</h1>}
        />
        <Route path="/login" element={<h1>Login Target</h1>} />
      </Routes>,
      { initialEntries: ['/'] }
    );

    await user.click(
      screen.getByRole('button', { name: 'Get Started / New Organization' })
    );
    const dialog = screen.getByRole('dialog');
    await user.click(
      within(dialog).getByRole('button', {
        name: /Setting up an enrolled branch PC\? Activate Terminal/i,
      })
    );
    expect(switchSpy).toHaveBeenCalledTimes(1);
    expect(
      within(dialog)
        .getByRole('button', { name: 'Close' })
        .hasAttribute('disabled')
    ).toBe(true);
    await user.keyboard('{Escape}');
    expect(screen.getByRole('dialog')).toBeDefined();

    resolveSwitch?.();
    expect(
      await screen.findByRole('heading', { name: 'Activate Branch Target' })
    ).toBeDefined();
  });

  it('switches to branchLocal and navigates to /activate-branch on Activate Terminal click without duplicate requests on double-click', async () => {
    const user = userEvent.setup({ delay: null });
    let resolveSwitch: (() => void) | undefined;
    const switchSpy = vi.fn(
      () =>
        new Promise<void>((resolve) => {
          resolveSwitch = () => {
            useAuthStore.setState({ activeNode: 'branchLocal' });
            resolve();
          };
        })
    );
    useAuthStore.setState({ switchNode: switchSpy });

    renderWithProviders(
      <Routes>
        <Route
          path="/"
          element={
            <LandingPage
              loginPath="/login"
              activateBranchPath="/activate-branch"
            />
          }
        />
        <Route
          path="/activate-branch"
          element={<h1>Activate Branch Target</h1>}
        />
      </Routes>,
      { initialEntries: ['/'] }
    );

    const activateBtn = screen.getByRole('button', {
      name: 'Activate Terminal',
    });
    await user.dblClick(activateBtn);

    expect(switchSpy).toHaveBeenCalledTimes(1);
    expect(switchSpy).toHaveBeenCalledWith('branchLocal');
    expect(activateBtn.hasAttribute('disabled')).toBe(true);
    expect(
      screen.queryByRole('heading', { name: 'Activate Branch Target' })
    ).toBeNull();

    resolveSwitch?.();

    expect(
      await screen.findByRole('heading', { name: 'Activate Branch Target' })
    ).toBeDefined();
    expect(useAuthStore.getState().activeNode).toBe('branchLocal');
  });

  it('handles switchNode failure gracefully with an error notification and allows retry', async () => {
    const user = userEvent.setup();
    const onActivationStateChange = vi.fn();
    let attempt = 0;
    const switchSpy = vi.fn(async () => {
      attempt += 1;
      if (attempt === 1) {
        throw new Error('Node switch failed unexpectedly.');
      }
      useAuthStore.setState({ activeNode: 'branchLocal' });
    });
    useAuthStore.setState({ switchNode: switchSpy });

    renderWithProviders(
      <Routes>
        <Route
          path="/"
          element={
            <LandingPage
              loginPath="/login"
              activateBranchPath="/activate-branch"
              onActivationStateChange={onActivationStateChange}
            />
          }
        />
        <Route
          path="/activate-branch"
          element={<h1>Activate Branch Target</h1>}
        />
      </Routes>,
      { initialEntries: ['/'] }
    );

    const activateBtn = screen.getByRole('button', {
      name: 'Activate Terminal',
    });
    await user.click(activateBtn);

    expect(
      await screen.findByText(
        'Unable to switch to BranchLocal. Please try again.'
      )
    ).toBeDefined();
    expect(onActivationStateChange).toHaveBeenNthCalledWith(1, true);
    expect(onActivationStateChange).toHaveBeenNthCalledWith(2, false);
    expect(activateBtn.hasAttribute('disabled')).toBe(false);

    // Retry succeeds
    await user.click(activateBtn);
    await waitFor(() =>
      expect(
        screen.getByRole('heading', { name: 'Activate Branch Target' })
      ).toBeDefined()
    );
  });
});

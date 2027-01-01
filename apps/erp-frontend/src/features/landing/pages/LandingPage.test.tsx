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
  it('renders all sections, verified anchor targets, honest AI labels, hero screenshot, and fires zero API calls', () => {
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
        screen.getByText(
          'Multi-Branch Pharmacy ERP · Central Office + Offline POS'
        )
      ).toBeDefined();
      expect(
        screen.getByRole('heading', {
          level: 1,
          name: 'Run every pharmacy branch smoothly — online or offline.',
        })
      ).toBeDefined();
      const heroSection = document.getElementById('top');
      if (!heroSection) throw new Error('Missing hero section');
      expect(
        within(heroSection)
          .getByRole('link', { name: 'Sign in' })
          .getAttribute('href')
      ).toBe('/login');
      expect(
        screen.getByRole('button', { name: 'See how it works' })
      ).toBeDefined();

      // 4-pillar hero trust strip
      for (const pillar of [
        'Offline-Safe POS',
        'Live AI Forecasting',
        'FEFO Expiry Control',
        'Code 128 & GS1 Scanning',
      ]) {
        expect(within(heroSection).getByText(pillar)).toBeDefined();
      }

      // Hero preview screenshot carries explicit dimensions, eager priority & browser chrome
      expect(
        within(heroSection).getByText('Central Office · Live')
      ).toBeDefined();
      const heroImage = screen.getByAltText(
        /ForgeERP Overview Dashboard showing daily pharmacy sales KPIs/i
      );
      expect(heroImage.getAttribute('width')).toBe('1280');
      expect(heroImage.getAttribute('height')).toBe('800');
      expect(heroImage.getAttribute('loading')).toBe('eager');

      // All primary navbar anchors exist on the page
      const primaryNav = screen.getByRole('navigation', { name: 'Primary' });
      for (const [label, targetId] of [
        ['Product Tour', 'tour'],
        ['AI Insights', 'ai-insights'],
        ['Capabilities', 'capabilities'],
        ['Offline POS', 'offline-pos'],
        ['How to Start', 'getting-started'],
      ] as const) {
        const navLink = within(primaryNav).getByRole('link', { name: label });
        expect(navLink.getAttribute('href')).toBe(`#${targetId}`);
        expect(document.getElementById(targetId)).not.toBeNull();
      }

      // All 6 capability cards
      for (const title of [
        'Batch & Expiry Control',
        'Offline-First Cashier POS',
        'Multi-Unit Catalog & Pricing',
        'Multi-Branch & Staff Permissions',
        'Complete Stock & Sync Audit',
        'Live AI Forecasting & Proposals',
      ]) {
        expect(screen.getByRole('heading', { name: title })).toBeDefined();
      }

      // Dual-runtime workflow steps without duplicate numbering
      for (const stepTitle of [
        'Manage in Central Office',
        'Activate Branch Terminals',
        'Sell Offline & Auto-Sync',
      ]) {
        expect(screen.getByRole('heading', { name: stepTitle })).toBeDefined();
      }

      // Comparison cards & offline FAQ
      expect(
        screen.getByRole('heading', {
          name: 'When to sign into Central Office',
        })
      ).toBeDefined();
      expect(
        screen.getByRole('heading', {
          name: 'When to sign into Branch Terminal',
        })
      ).toBeDefined();
      expect(
        screen.getByRole('heading', {
          name: 'What happens when the branch Internet goes down?',
        })
      ).toBeDefined();

      // Live AI Insights showcase + honest Roadmap separation
      const aiSection = document.getElementById('ai-insights');
      if (!aiSection) throw new Error('Missing AI Insights section');
      expect(
        within(aiSection).getByText('Live in Central Office')
      ).toBeDefined();
      for (const aiTitle of [
        '14-Day Demand Forecasts',
        'Smart Stock-Out & Overstock Alerts',
        'Human-Approved Reorder Proposals',
      ]) {
        expect(
          within(aiSection).getByRole('heading', { name: aiTitle })
        ).toBeDefined();
      }
      expect(
        within(aiSection).getByText(
          'Automated Purchase Order Drafting — Roadmap'
        )
      ).toBeDefined();
      expect(within(aiSection).getByText('Roadmap')).toBeDefined();
      expect(screen.queryByText('Coming soon')).toBeNull();
      expect(screen.queryByText('Planned AI')).toBeNull();

      // Closing dark-slate CTA band
      expect(
        screen.getByRole('heading', {
          name: 'Keep every counter moving and every branch in sync.',
        })
      ).toBeDefined();
      expect(
        screen
          .getByRole('link', { name: 'Sign in to Central Office' })
          .getAttribute('href')
      ).toBe('/login');

      // Footer
      expect(
        screen.getByText('ForgeERP · Pharmacy Management Platform')
      ).toBeDefined();

      // Zero prohibited public API requests
      expect(requestedPaths).toEqual([]);
    } finally {
      server.events.removeListener('request:start', onRequest);
    }
  });

  it('switches beginner onboarding guide tabs cleanly', async () => {
    const user = userEvent.setup();
    renderWithProviders(
      <LandingPage loginPath="/login" activateBranchPath="/activate-branch" />,
      { initialEntries: ['/'] }
    );

    expect(
      screen.getByRole('heading', {
        name: 'Set up your pharmacy chain in Central Office',
      })
    ).toBeDefined();

    await user.click(
      screen.getByRole('tab', { name: 'Branch PC (Offline POS)' })
    );
    const gettingStarted = document.getElementById('getting-started');
    expect(gettingStarted).not.toBeNull();
    expect(
      screen.getByRole('heading', {
        name: 'Connect a branch counter computer to sell offline',
      })
    ).toBeDefined();
    if (gettingStarted) {
      expect(
        within(gettingStarted).getByText(
          /15-minute single-use activation code/i
        )
      ).toBeDefined();
    }

    await user.click(screen.getByRole('tab', { name: 'Cashier & Pharmacist' }));
    expect(
      screen.getByRole('heading', {
        name: 'Daily sign-in for pharmacists and cashiers',
      })
    ).toBeDefined();
    expect(screen.getByText(/5-attempt temporary lockout/i)).toBeDefined();
  });

  it('switches product tour tabs and opens/closes the screenshot lightbox modal', async () => {
    const user = userEvent.setup();
    renderWithProviders(
      <LandingPage loginPath="/login" activateBranchPath="/activate-branch" />,
      { initialEntries: ['/'] }
    );

    await user.click(screen.getByRole('tab', { name: 'Expiry Inventory' }));
    expect(
      screen.getByRole('heading', {
        name: 'Sell the earliest-expiring batch first with zero guesswork',
      })
    ).toBeDefined();

    const enlargeButton = screen.getByRole('button', {
      name: 'Click to enlarge Expiry Inventory screenshot',
    });
    const tourImg = within(enlargeButton).getByRole('img');
    expect(tourImg.getAttribute('loading')).toBe('lazy');
    expect(tourImg.getAttribute('width')).toBe('1280');
    expect(tourImg.getAttribute('height')).toBe('800');

    await user.click(enlargeButton);
    const dialog = screen.getByRole('dialog', {
      name: 'Sell the earliest-expiring batch first with zero guesswork',
    });
    expect(dialog).toBeDefined();

    await user.keyboard('{Escape}');
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(enlargeButton);
  });

  it('opens the onboarding modal, shows the checklist, focuses its primary link, and closes on Escape', async () => {
    const user = userEvent.setup();
    renderWithProviders(
      <LandingPage loginPath="/login" activateBranchPath="/activate-branch" />,
      { initialEntries: ['/'] }
    );

    const trigger = screen.getByRole('button', {
      name: 'See how it works',
    });
    await user.click(trigger);

    const dialog = screen.getByRole('dialog', {
      name: 'Get Started with ForgeERP',
    });
    expect(dialog).toBeDefined();
    expect(within(dialog).getByText(/Welcome to ForgeERP/i)).toBeDefined();
    expect(
      within(dialog).getByText('Prepare your Organization Code')
    ).toBeDefined();
    const signInAction = within(dialog).getByRole('link', {
      name: /Already have an Organization Code\? Sign in/i,
    });
    expect(signInAction.getAttribute('href')).toBe('/login');
    expect(document.activeElement).toBe(signInAction);

    await user.keyboard('{Escape}');
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(trigger);

    await user.click(trigger);
    await user.click(
      within(screen.getByRole('dialog')).getByRole('button', { name: 'Close' })
    );
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('toggles mobile navigation menu and dismisses it on Escape and outside click', async () => {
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

    // Outside click dismisses mobile menu
    await user.click(toggle);
    expect(
      screen.getByRole('navigation', { name: 'Mobile navigation' })
    ).toBeDefined();
    await user.click(
      screen.getByRole('heading', {
        level: 1,
        name: 'Run every pharmacy branch smoothly — online or offline.',
      })
    );
    expect(
      screen.queryByRole('navigation', { name: 'Mobile navigation' })
    ).toBeNull();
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

    await user.click(screen.getByRole('button', { name: 'See how it works' }));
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
    expect(
      within(dialog)
        .getByRole('link', {
          name: /Already have an Organization Code\? Sign in/i,
        })
        .getAttribute('tabindex')
    ).toBe('-1');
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
    const heroSection = document.getElementById('top');
    if (!heroSection) throw new Error('Missing hero section');
    expect(
      within(heroSection)
        .getByRole('link', { name: 'Sign in' })
        .getAttribute('tabindex')
    ).toBe('-1');

    resolveSwitch?.();

    expect(
      await screen.findByRole('heading', { name: 'Activate Branch Target' })
    ).toBeDefined();
    expect(useAuthStore.getState().activeNode).toBe('branchLocal');
  });

  it('resets activation state on unmount and handles switchNode failure with retry', async () => {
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

    const { unmount } = renderWithProviders(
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
        'Unable to switch to Branch Terminal. Please try again.'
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

    unmount();
    expect(onActivationStateChange).toHaveBeenLastCalledWith(false);
  });
});

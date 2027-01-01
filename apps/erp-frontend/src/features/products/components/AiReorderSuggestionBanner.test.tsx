/** @vitest-environment jsdom */
import { cleanup, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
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
import { syncApiClientBaseUrl } from '../../../lib/api/client';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  brainHandlers,
  resetMockBrainState,
} from '../../../mocks/brainHandlers';
import {
  branchHandlers,
  MOCK_BRANCH_IDS,
  resetMockBranches,
} from '../../../mocks/branchHandlers';
import {
  inventoryHandlers,
  resetMockInventory,
} from '../../../mocks/inventoryHandlers';
import {
  INITIAL_PRODUCTS,
  ORGANIZATION_ID,
  productHandlers,
  resetMockCatalog,
} from '../../../mocks/productHandlers';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { CurrentUser, ReorderRule } from '../../../types/api';
import type { ApiNodeTarget } from '../../../types/ui';
import { AiReorderSuggestionBanner } from './AiReorderSuggestionBanner';
import { BranchReorderTab } from './BranchReorderTab';

const PANADOL = INITIAL_PRODUCTS[1];

const server = setupServer(
  ...branchHandlers,
  ...productHandlers,
  ...inventoryHandlers,
  ...brainHandlers
);

function seedAuth(
  overrides: Partial<CurrentUser> = {},
  node: ApiNodeTarget = 'cloud'
) {
  tokenStorage.setActiveNode(node);
  tokenStorage.setTokens('access_token', 'refresh_token', node);
  syncApiClientBaseUrl(node);
  useAuthStore.setState({
    activeNode: node,
    currentUser: {
      user_id: '11111111-4444-4111-8111-000000000001',
      employee_id: '11111111-3333-4111-8111-000000000001',
      organization_id: ORGANIZATION_ID,
      username: 'pharmacist@medcare.test',
      role: 'Pharmacist',
      branch_scope: 'ASSIGNED',
      branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
      scopes: ['inventory:read', 'inventory:write'],
      runtime_mode: node === 'cloud' ? 'Cloud' : 'BranchLocal',
      ...overrides,
    },
    organizationCode: 'MEDCARE',
    activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
    isAuthenticated: true,
    isInitializing: false,
    isSwitchingNode: false,
    initError: null,
  });
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterAll(() => server.close());

beforeEach(() => {
  server.resetHandlers();
  resetMockBranches();
  resetMockCatalog();
  resetMockInventory();
  resetMockBrainState();
  window.sessionStorage.clear();
  window.localStorage.clear();
  tokenStorage.clearAllNodes();
  seedAuth();
});

afterEach(() => {
  cleanup();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  vi.restoreAllMocks();
});

describe('AiReorderSuggestionBanner', () => {
  it('renders inline suggestion values, collapsible calculation details without ML jargon, and hides for non-live recommendations', async () => {
    const user = userEvent.setup();

    renderWithProviders(
      <AiReorderSuggestionBanner
        product={PANADOL}
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        branchLabel="MED-DT — MedCare - Downtown Flagship"
        currentRule={null}
      />
    );

    expect(await screen.findByText('AI Reorder Suggestion')).toBeDefined();
    expect(
      screen.getByRole('button', { name: 'Review & Approve Suggestion' })
    ).toBeDefined();
    expect(screen.getByText(/72/)).toBeDefined();
    expect(screen.getByText(/168/)).toBeDefined();
    expect(screen.getByText('No cap')).toBeDefined();

    const toggle = screen.getByRole('button', {
      name: 'How was this calculated?',
    });
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    await user.click(toggle);
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(screen.getByText(/14 TAB\/day/i)).toBeDefined();
    expect(screen.getByText(/3 days/i)).toBeDefined();
    expect(screen.queryByText(/service_level_z/i)).toBeNull();
    expect(screen.queryByText(/sigma_daily/i)).toBeNull();
  });

  it('shows a calm already-active pill when ERP rule matches the suggestion', async () => {
    const matchingRule: ReorderRule = {
      reorder_rule_id: 'rr-match-1',
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: PANADOL.product_id,
      reorder_point_base: 72,
      reorder_quantity_base: 168,
      max_quantity_base: null,
      is_active: true,
      updated_at: '2026-12-28T00:00:00Z',
    };

    renderWithProviders(
      <AiReorderSuggestionBanner
        product={PANADOL}
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        currentRule={matchingRule}
      />
    );

    expect(
      await screen.findByText('Suggested reorder level already active')
    ).toBeDefined();
    expect(
      screen.queryByRole('button', { name: 'Review & Approve Suggestion' })
    ).toBeNull();
  });

  it('resets dirty unsaved inputs in BranchReorderTab when modal approval succeeds', async () => {
    const user = userEvent.setup();
    let approved = false;

    server.use(
      http.get(
        '*/api/v1/branches/:branchId/products/:productId/reorder-rule',
        () => {
          if (!approved) {
            return HttpResponse.json({
              reorder_rule_id: 'rr-panadol-1',
              organization_id: ORGANIZATION_ID,
              branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
              product_id: PANADOL.product_id,
              reorder_point_base: 40,
              reorder_quantity_base: 100,
              max_quantity_base: null,
              is_active: true,
              created_at: '2026-01-01T00:00:00Z',
              updated_at: '2026-12-01T00:00:00Z',
            });
          }
          return HttpResponse.json({
            reorder_rule_id: 'rr-panadol-1',
            organization_id: ORGANIZATION_ID,
            branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
            product_id: PANADOL.product_id,
            reorder_point_base: 72,
            reorder_quantity_base: 168,
            max_quantity_base: null,
            is_active: true,
            created_at: '2026-01-01T00:00:00Z',
            updated_at: '2026-12-29T01:00:00Z',
          });
        }
      ),
      http.post(
        '*/brain/api/v1/brain/proposals/:proposalId/decision',
        ({ params }) => {
          approved = true;
          return HttpResponse.json({
            proposal_id: String(params.proposalId),
            attempt_no: 1,
            outcome: 'succeeded',
            purchase_order_id: null,
            error_code: null,
            completed_at: new Date().toISOString(),
          });
        }
      )
    );

    renderWithProviders(<BranchReorderTab product={PANADOL} />);

    const pointEl = await screen.findByLabelText('Reorder point');
    if (!(pointEl instanceof HTMLInputElement)) {
      throw new Error('Expected HTMLInputElement');
    }
    const pointInput = pointEl;
    await waitFor(() => expect(pointInput.value).toBe('40'));

    // Make the manual ERP form dirty before opening the AI approval modal.
    await user.clear(pointInput);
    await user.type(pointInput, '999');
    expect(pointInput.value).toBe('999');

    await user.click(
      await screen.findByRole('button', { name: 'Review & Approve Suggestion' })
    );
    await user.click(
      await screen.findByRole('button', { name: 'Approve & Update ERP' })
    );

    await waitFor(() => {
      const updatedEl = screen.getByLabelText('Reorder point');
      if (!(updatedEl instanceof HTMLInputElement)) {
        throw new Error('Expected HTMLInputElement');
      }
      expect(updatedEl.value).toBe('72');
    });
  });

  it('silently hides on Brain 503 so ERP manual editing is unaffected', async () => {
    server.use(
      http.get('*/brain/api/v1/brain/recommendations', () =>
        HttpResponse.json(
          {
            error: {
              code: 'DEPENDENCY_UNAVAILABLE',
              message: 'Brain unavailable.',
              details: [],
              trace_id: 'tr-503-rec',
            },
          },
          { status: 503 }
        )
      )
    );

    renderWithProviders(<BranchReorderTab product={PANADOL} />);

    expect(await screen.findByLabelText('Reorder point')).toBeDefined();
    expect(screen.queryByText('AI Reorder Suggestion')).toBeNull();
    expect(screen.queryByText(/temporarily unavailable/i)).toBeNull();
  });

  it('hides for Cashier, BranchLocal, and non-live create_purchase_order recommendations', async () => {
    const recRequests: string[] = [];
    server.use(
      http.get('*/brain/api/v1/brain/recommendations', ({ request }) => {
        recRequests.push(request.url);
        return HttpResponse.json({
          items: [
            {
              id: 'b3000000-0000-4000-8000-000000000099',
              recommendation_type: 'create_purchase_order',
              status: 'active',
              product_id: PANADOL.product_id,
              branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
              supplier_id: 's1000000-0000-4000-8000-000000000001',
              suggested_quantity: 50,
              reorder_rule: null,
              calculation: null,
              generated_at: new Date().toISOString(),
              expires_at: new Date(Date.now() + 86_400_000).toISOString(),
            },
          ],
        });
      })
    );

    // 1. Non-live create_purchase_order recommendation stays hidden
    const { unmount } = renderWithProviders(
      <AiReorderSuggestionBanner
        product={PANADOL}
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        currentRule={null}
      />
    );
    await waitFor(() => expect(recRequests.length).toBe(1));
    expect(screen.queryByText('AI Reorder Suggestion')).toBeNull();
    unmount();

    // 2. Cashier makes zero requests and renders nothing
    seedAuth({ role: 'Cashier', scopes: ['inventory:read'] }, 'cloud');
    const cashierRender = renderWithProviders(
      <AiReorderSuggestionBanner
        product={PANADOL}
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        currentRule={null}
      />
    );
    expect(screen.queryByText('AI Reorder Suggestion')).toBeNull();
    expect(recRequests.length).toBe(1);
    cashierRender.unmount();

    // 3. BranchLocal makes zero requests and renders nothing
    seedAuth({ role: 'Admin', runtime_mode: 'BranchLocal' }, 'branchLocal');
    renderWithProviders(
      <AiReorderSuggestionBanner
        product={PANADOL}
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        currentRule={null}
      />
    );
    expect(screen.queryByText('AI Reorder Suggestion')).toBeNull();
    expect(recRequests.length).toBe(1);
  });
});

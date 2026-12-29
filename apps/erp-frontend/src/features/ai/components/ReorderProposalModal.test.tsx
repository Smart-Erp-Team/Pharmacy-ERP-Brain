/** @vitest-environment jsdom */
import { StrictMode } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { MemoryRouter } from 'react-router-dom';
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
import { ToastHost } from '../../../components/ui/ToastHost';
import type {
  BrainActionProposal,
  BrainUpsertReorderRuleProposal,
  BrainUpsertReorderRuleRecommendation,
} from '../../../lib/api/brainSchemas';
import { syncApiClientBaseUrl } from '../../../lib/api/client';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { brainKeys, PRODUCTS_REORDER_RULES_KEY } from '../../../lib/brainCache';
import {
  brainHandlers,
  MOCK_BRAIN_IDS,
  MOCK_BRAIN_PROPOSAL_HASHES,
  resetMockBrainState,
} from '../../../mocks/brainHandlers';
import { branchHandlers, MOCK_BRANCH_IDS } from '../../../mocks/branchHandlers';
import {
  MOCK_PRODUCT_IDS,
  productHandlers,
  resetMockCatalog,
} from '../../../mocks/productHandlers';
import { PHARMACIST_MOCK_USER } from '../../../mocks/salesSeed';
import { useAuthStore } from '../../../stores/authStore';
import type { CurrentUser, Product } from '../../../types/api';
import { ReorderProposalModal } from './ReorderProposalModal';

const server = setupServer(
  ...brainHandlers,
  ...productHandlers,
  ...branchHandlers
);

function createTestQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: { retry: false, gcTime: Infinity },
      mutations: { retry: false },
    },
  });
}

function buildUser(overrides: Partial<CurrentUser> = {}): CurrentUser {
  return {
    ...PHARMACIST_MOCK_USER,
    branch_scope: 'ASSIGNED',
    branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
    runtime_mode: 'Cloud',
    ...overrides,
  };
}

const PANADOL_PRODUCT: Product = {
  product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
  organization_id: '11111111-1111-4111-8111-111111111101',
  category_id: 'cat-1',
  sku: 'PAN-500-24',
  barcode: '6221001000026',
  name: 'Panadol Extra 500mg',
  generic_name: 'Paracetamol + Caffeine',
  brand_name: 'GSK',
  base_uom_code: 'STRIP',
  tax_rate: 0.14,
  lot_tracking_required: true,
  expiry_alert_days: 30,
  is_active: true,
  created_at: '2026-01-16T09:00:00Z',
  updated_at: '2026-12-01T00:00:00Z',
  uoms: [
    {
      product_uom_id: 'u-strip',
      product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      uom_code: 'STRIP',
      display_name: 'Strip',
      conversion_to_base: 1,
      sale_unit_price: 20,
      is_base: true,
      is_sellable: true,
      is_purchasable: false,
      is_active: true,
      updated_at: '2026-12-01T00:00:00Z',
    },
    {
      product_uom_id: 'u-box',
      product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      uom_code: 'BOX',
      display_name: 'Box',
      conversion_to_base: 24,
      sale_unit_price: 450,
      is_base: false,
      is_sellable: true,
      is_purchasable: true,
      is_active: true,
      updated_at: '2026-12-01T00:00:00Z',
    },
  ],
};

function buildPendingProposal(
  overrides: Partial<BrainUpsertReorderRuleProposal> = {}
): BrainUpsertReorderRuleProposal {
  return {
    id: MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT,
    tool_name: 'upsert_reorder_rule',
    tool_version: '1.0',
    arguments: {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      reorder_point_base: 72,
      reorder_quantity_base: 168,
      max_quantity_base: null,
    },
    arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
    proposed_by: 'rules',
    reason:
      'Raise reorder point based on 14 strips/day demand and 3-day lead time.',
    recommendation_id: MOCK_BRAIN_IDS.REC_PANADOL_DT,
    risk_assessment_id: MOCK_BRAIN_IDS.INSIGHT_PANADOL_DT,
    idempotency_key: MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT,
    status: 'pending',
    created_at: new Date(Date.now() - 2 * 3_600_000).toISOString(),
    expires_at: new Date(Date.now() + 18 * 3_600_000).toISOString(),
    ...overrides,
  };
}

function buildRecommendation(
  overrides: Partial<BrainUpsertReorderRuleRecommendation> = {}
): BrainUpsertReorderRuleRecommendation {
  return {
    id: MOCK_BRAIN_IDS.REC_AUGMENTIN_DT,
    recommendation_type: 'upsert_reorder_rule',
    status: 'active',
    product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
    branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    supplier_id: null,
    suggested_quantity: null,
    reorder_rule: {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      reorder_point_base: 144,
      reorder_quantity_base: 170,
      max_quantity_base: 420,
    },
    calculation: null,
    generated_at: new Date(Date.now() - 3_600_000).toISOString(),
    expires_at: new Date(Date.now() + 23 * 3_600_000).toISOString(),
    ...overrides,
  };
}

function getButton(pattern: RegExp): HTMLButtonElement {
  return screen.getByRole('button', { name: pattern }) as HTMLButtonElement;
}

async function findButton(pattern: RegExp): Promise<HTMLButtonElement> {
  return (await screen.findByRole('button', {
    name: pattern,
  })) as HTMLButtonElement;
}

function renderModal(
  ui: React.ReactElement,
  {
    queryClient = createTestQueryClient(),
    strict = false,
  }: { queryClient?: QueryClient; strict?: boolean } = {}
) {
  const wrapped = (
    <QueryClientProvider client={queryClient}>
      <MemoryRouter>
        {ui}
        <ToastHost />
      </MemoryRouter>
    </QueryClientProvider>
  );

  return {
    queryClient,
    ...render(strict ? <StrictMode>{wrapped}</StrictMode> : wrapped),
  };
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterAll(() => server.close());

beforeEach(() => {
  server.resetHandlers();
  resetMockBrainState();
  resetMockCatalog();
  window.sessionStorage.clear();
  window.localStorage.clear();
  tokenStorage.clearAllNodes();
  tokenStorage.setActiveNode('cloud');
  tokenStorage.setTokens('cloud_access_token', 'cloud_refresh_token', 'cloud');
  syncApiClientBaseUrl('cloud');
  useAuthStore.setState({
    activeNode: 'cloud',
    currentUser: buildUser(),
    organizationCode: 'MEDCARE',
    activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
    isAuthenticated: true,
    isInitializing: false,
    isSwitchingNode: false,
    initError: null,
  });
});

afterEach(() => {
  cleanup();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  vi.restoreAllMocks();
});

describe('ReorderProposalModal', () => {
  it('reuses cached failed/pending proposal by recommendation_id without POSTing, and creates cleanly in StrictMode with close+reopen', async () => {
    let createCalls = 0;
    server.use(
      http.post(
        '*/brain/api/v1/brain/recommendations/:id/proposal',
        ({ params }) => {
          createCalls += 1;
          return HttpResponse.json(
            buildPendingProposal({
              id: 'b4000000-0000-4000-8000-000000000099',
              recommendation_id: String(params.id),
              idempotency_key: 'b4000000-0000-4000-8000-000000000099',
            }),
            { status: 201 }
          );
        }
      )
    );

    const rec = buildRecommendation();
    const cachedClient = createTestQueryClient();
    const existingFailed = buildPendingProposal({
      id: MOCK_BRAIN_IDS.PROPOSAL_AUGMENTIN_DT_FAILED,
      recommendation_id: rec.id,
      status: 'failed',
    });
    cachedClient.setQueryData(brainKeys.proposalList({ status: 'failed' }), {
      items: [existingFailed],
    });

    const first = renderModal(
      <ReorderProposalModal
        open
        onClose={() => {}}
        recommendation={rec}
        branchLabel="MED-DT — Downtown"
      />,
      { queryClient: cachedClient }
    );

    expect(await findButton(/Verify & Retry Failed Update/i)).toBeTruthy();
    expect(createCalls).toBe(0);
    first.unmount();

    // Uncached StrictMode open -> fires exactly 1 POST, close + reopen works cleanly
    const freshClient = createTestQueryClient();
    const { rerender } = renderModal(
      <ReorderProposalModal
        open
        onClose={() => {}}
        recommendation={rec}
        branchLabel="MED-DT — Downtown"
      />,
      { queryClient: freshClient, strict: true }
    );

    await waitFor(() =>
      expect(getButton(/Approve & Update ERP/i).disabled).toBe(false)
    );
    expect(createCalls).toBe(1);

    // Close, clear cache, and reopen -> creates cleanly again
    rerender(
      <StrictMode>
        <QueryClientProvider client={freshClient}>
          <MemoryRouter>
            <ReorderProposalModal
              open={false}
              onClose={() => {}}
              recommendation={rec}
              branchLabel="MED-DT — Downtown"
            />
          </MemoryRouter>
        </QueryClientProvider>
      </StrictMode>
    );
    freshClient.clear();
    rerender(
      <StrictMode>
        <QueryClientProvider client={freshClient}>
          <MemoryRouter>
            <ReorderProposalModal
              open
              onClose={() => {}}
              recommendation={rec}
              branchLabel="MED-DT — Downtown"
            />
          </MemoryRouter>
        </QueryClientProvider>
      </StrictMode>
    );

    await waitFor(() => expect(createCalls).toBe(2));
  });

  it('displays Before -> After ERP diff with pack equivalents, relative expiry, and escapes XSS in reason', async () => {
    const xssReason = '<script>alert("xss")</script> Demand doubled this week.';
    const proposal = buildPendingProposal({ reason: xssReason });

    renderModal(
      <ReorderProposalModal
        open
        onClose={() => {}}
        proposal={proposal}
        product={PANADOL_PRODUCT}
        branchLabel="MED-DT — Downtown"
      />
    );

    expect(await screen.findByText(/72 strips \(= 3 boxes\)/i)).toBeTruthy();
    expect(screen.getByText(/168 strips \(= 7 boxes\)/i)).toBeTruthy();
    expect(await screen.findByText(/Expires in 18 hours/i)).toBeTruthy();
    expect(screen.getByText(/AI Rationale \(automated note\)/i)).toBeTruthy();
    expect(screen.getByText(xssReason)).toBeTruthy();
    expect(document.querySelector('script')).toBeNull();
  });

  it('approves with strict payload (no reason_code/Idempotency-Key), blocks double-click, and invalidates caches on succeeded, uncertain, and 503', async () => {
    const user = userEvent.setup();
    const capturedBodies: unknown[] = [];
    let hadIdempotencyHeader = false;
    let releaseRequest: (() => void) | undefined;

    server.use(
      http.post(
        '*/brain/api/v1/brain/proposals/:id/decision',
        async ({ request }) => {
          hadIdempotencyHeader = request.headers.has('Idempotency-Key');
          capturedBodies.push(await request.json());
          await new Promise<void>((resolve) => {
            releaseRequest = resolve;
          });
          return HttpResponse.json({
            proposal_id: MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT,
            attempt_no: 1,
            outcome: 'succeeded',
            purchase_order_id: null,
            error_code: null,
            completed_at: new Date().toISOString(),
          });
        }
      )
    );

    const queryClient = createTestQueryClient();
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');
    const onApproved = vi.fn();

    const { unmount } = renderModal(
      <ReorderProposalModal
        open
        onClose={() => {}}
        proposal={buildPendingProposal()}
        product={PANADOL_PRODUCT}
        branchLabel="MED-DT — Downtown"
        productsPath="/products"
        onApproved={onApproved}
      />,
      { queryClient }
    );

    const approveBtn = await findButton(/Approve & Update ERP/i);
    await waitFor(() => expect(approveBtn.disabled).toBe(false));

    // Double-click rapidly before response returns
    await user.dblClick(approveBtn);
    expect(capturedBodies).toHaveLength(1);
    expect(capturedBodies[0]).toEqual({
      decision: 'approved',
      seen_arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
    });
    expect(hadIdempotencyHeader).toBe(false);

    releaseRequest?.();

    expect(
      await screen.findByText(/Reorder rule updated in ERP successfully/i)
    ).toBeTruthy();
    expect(onApproved).toHaveBeenCalledTimes(1);
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: [
        ...PRODUCTS_REORDER_RULES_KEY,
        MOCK_BRANCH_IDS.DOWNTOWN,
        MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      ],
    });
    unmount();

    // Uncertain outcome still invalidates + calls onApproved + shows Open Reorder Levels link
    const uncertainClient = createTestQueryClient();
    const uncertainInvalidateSpy = vi.spyOn(
      uncertainClient,
      'invalidateQueries'
    );
    const onApprovedUncertain = vi.fn();

    server.use(
      http.post('*/brain/api/v1/brain/proposals/:id/decision', () =>
        HttpResponse.json({
          proposal_id: MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT,
          attempt_no: 1,
          outcome: 'uncertain',
          purchase_order_id: null,
          error_code: 'TIMEOUT',
          completed_at: new Date().toISOString(),
        })
      )
    );

    const second = renderModal(
      <ReorderProposalModal
        open
        onClose={() => {}}
        proposal={buildPendingProposal()}
        product={PANADOL_PRODUCT}
        branchLabel="MED-DT — Downtown"
        productsPath="/products"
        onApproved={onApprovedUncertain}
      />,
      { queryClient: uncertainClient }
    );

    await user.click(await findButton(/Approve & Update ERP/i));
    expect(await screen.findByText(/Update status uncertain/i)).toBeTruthy();
    const uncertainLink = screen.getByRole('link', {
      name: /Open Reorder Levels/i,
    });
    expect(uncertainLink.getAttribute('href')).toBe(
      `/products?productId=${MOCK_PRODUCT_IDS.PANADOL_EXTRA}&tab=reorder&branchId=${MOCK_BRANCH_IDS.DOWNTOWN}`
    );
    expect(onApprovedUncertain).toHaveBeenCalledTimes(1);
    expect(uncertainInvalidateSpy).toHaveBeenCalledWith({
      queryKey: brainKeys.proposals(),
    });
    second.unmount();

    // 503 on approve warns user to check Reorder Levels and invalidates caches
    const errorClient = createTestQueryClient();
    const errorInvalidateSpy = vi.spyOn(errorClient, 'invalidateQueries');
    server.use(
      http.post('*/brain/api/v1/brain/proposals/:id/decision', () =>
        HttpResponse.json(
          {
            error: {
              code: 'DEPENDENCY_UNAVAILABLE',
              message: 'Commit failed',
              details: [],
              trace_id: 'trace-approve-503',
            },
          },
          { status: 503 }
        )
      )
    );

    renderModal(
      <ReorderProposalModal
        open
        onClose={() => {}}
        proposal={buildPendingProposal()}
        product={PANADOL_PRODUCT}
        branchLabel="MED-DT — Downtown"
        productsPath="/products"
      />,
      { queryClient: errorClient }
    );

    await user.click(await findButton(/Approve & Update ERP/i));
    expect(
      await screen.findByText(/check Reorder Levels before retrying/i)
    ).toBeTruthy();
    expect(
      screen.getByRole('link', { name: /Open Reorder Levels/i })
    ).toBeTruthy();
    expect(errorInvalidateSpy).toHaveBeenCalledWith({
      queryKey: PRODUCTS_REORDER_RULES_KEY,
    });
  });

  it('enforces D-43 failed proposal retry rules (Reject disabled, post-expiry retry allowed, definitive failure disables further retries)', async () => {
    const user = userEvent.setup();
    const expiredFailedProposal = buildPendingProposal({
      id: MOCK_BRAIN_IDS.PROPOSAL_AUGMENTIN_DT_FAILED,
      status: 'failed',
      expires_at: new Date(Date.now() - 4 * 3_600_000).toISOString(),
    });

    server.use(
      http.post('*/brain/api/v1/brain/proposals/:id/decision', () =>
        HttpResponse.json({
          proposal_id: expiredFailedProposal.id,
          attempt_no: 1,
          outcome: 'failed',
          purchase_order_id: null,
          error_code: 'VALIDATION_ERROR',
          completed_at: new Date().toISOString(),
        })
      )
    );

    renderModal(
      <ReorderProposalModal
        open
        onClose={() => {}}
        proposal={expiredFailedProposal}
        product={PANADOL_PRODUCT}
        branchLabel="MED-DT — Downtown"
        productsPath="/products"
      />
    );

    const retryBtn = await findButton(/Verify & Retry Failed Update/i);
    const rejectBtn = getButton(/Reject Suggestion/i);

    expect(retryBtn.disabled).toBe(false);
    expect(rejectBtn.disabled).toBe(true);

    await user.click(retryBtn);

    expect(await screen.findByText(/Update failed/i)).toBeTruthy();
    expect(
      screen.getByRole('link', { name: /Open Reorder Levels/i })
    ).toBeTruthy();
    expect(retryBtn.disabled).toBe(true);
  });

  it('actively refetches proposal and updates values + hash on 409 HASH_MISMATCH', async () => {
    const user = userEvent.setup();
    const updatedHash =
      '1111222233334444555566667777888899990000aaaabbbbccccddddeeeeffff';
    const seenHashes: string[] = [];

    server.use(
      http.post(
        '*/brain/api/v1/brain/proposals/:id/decision',
        async ({ request }) => {
          const body = (await request.json()) as {
            seen_arguments_sha256: string;
          };
          seenHashes.push(body.seen_arguments_sha256);

          if (body.seen_arguments_sha256 !== updatedHash) {
            return HttpResponse.json(
              {
                error: {
                  code: 'CONFLICT',
                  message: 'Hash mismatch',
                  details: [{ issue: 'HASH_MISMATCH' }],
                  trace_id: 'trace-hash-409',
                },
              },
              { status: 409 }
            );
          }

          return HttpResponse.json({
            proposal_id: MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT,
            attempt_no: 1,
            outcome: 'succeeded',
            purchase_order_id: null,
            error_code: null,
            completed_at: new Date().toISOString(),
          });
        }
      ),
      http.get('*/brain/api/v1/brain/proposals/:id', () =>
        HttpResponse.json(
          buildPendingProposal({
            arguments: {
              branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
              product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
              reorder_point_base: 96,
              reorder_quantity_base: 192,
              max_quantity_base: null,
            },
            arguments_sha256: updatedHash,
          })
        )
      )
    );

    renderModal(
      <ReorderProposalModal
        open
        onClose={() => {}}
        proposal={buildPendingProposal()}
        product={PANADOL_PRODUCT}
        branchLabel="MED-DT — Downtown"
      />
    );

    const approveBtn = await findButton(/Approve & Update ERP/i);
    await user.click(approveBtn);

    expect(await screen.findByText(/Suggestion values changed/i)).toBeTruthy();
    expect(await screen.findByText(/96 strips \(= 4 boxes\)/i)).toBeTruthy();

    await user.click(approveBtn);
    expect(
      await screen.findByText(/Reorder rule updated in ERP successfully/i)
    ).toBeTruthy();
    expect(seenHashes).toEqual([
      MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
      updatedHash,
    ]);
  });

  it('handles 409 PROPOSAL_EXPIRED, EXECUTION_IN_PROGRESS, ALREADY_DECIDED, mid-modal branch revocation, unsupported tool, and 204 Reject with reason_code', async () => {
    const user = userEvent.setup();

    for (const issue of [
      'PROPOSAL_EXPIRED',
      'EXECUTION_IN_PROGRESS',
      'ALREADY_DECIDED',
    ] as const) {
      server.use(
        http.post('*/brain/api/v1/brain/proposals/:id/decision', () =>
          HttpResponse.json(
            {
              error: {
                code: 'CONFLICT',
                message: issue,
                details: [{ issue }],
                trace_id: `trace-${issue}`,
              },
            },
            { status: 409 }
          )
        )
      );

      const view = renderModal(
        <ReorderProposalModal
          open
          onClose={() => {}}
          proposal={buildPendingProposal()}
          product={PANADOL_PRODUCT}
          branchLabel="MED-DT — Downtown"
          productsPath="/products"
        />
      );

      const approveBtn = await findButton(/Approve & Update ERP/i);
      await user.click(approveBtn);

      await waitFor(() => expect(approveBtn.disabled).toBe(true));
      expect(getButton(/Reject Suggestion/i).disabled).toBe(true);
      view.unmount();
    }

    // Mid-modal branch revocation disables actions and shows branch access notice
    const revokedView = renderModal(
      <ReorderProposalModal
        open
        onClose={() => {}}
        proposal={buildPendingProposal({
          arguments: {
            branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
            product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
            reorder_point_base: 72,
            reorder_quantity_base: 168,
            max_quantity_base: null,
          },
        })}
        product={PANADOL_PRODUCT}
        branchLabel="MED-ALX — Alexandria"
      />
    );

    expect(await screen.findByText(/Branch access restricted/i)).toBeTruthy();
    expect(getButton(/Approve & Update ERP/i).disabled).toBe(true);
    expect(getButton(/Reject Suggestion/i).disabled).toBe(true);
    revokedView.unmount();

    // Non-live create_purchase_order proposal shows calm info alert and disables actions
    const poProposal: BrainActionProposal = {
      id: 'b4000000-0000-4000-8000-000000000123',
      tool_name: 'create_purchase_order',
      tool_version: '1.0',
      arguments: {
        supplier_id: '55555555-5555-4555-8555-555555555555',
        lines: [{ product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA, quantity: 10 }],
      },
      arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
      proposed_by: 'rules',
      reason: 'Draft PO suggestion.',
      recommendation_id: null,
      risk_assessment_id: null,
      idempotency_key: 'b4000000-0000-4000-8000-000000000123',
      status: 'pending',
      created_at: new Date().toISOString(),
      expires_at: new Date(Date.now() + 10 * 3_600_000).toISOString(),
    };
    const unsupportedView = renderModal(
      <ReorderProposalModal
        open
        onClose={() => {}}
        proposal={poProposal}
        branchLabel="MED-DT — Downtown"
      />
    );
    expect(await screen.findByText(/Action not supported yet/i)).toBeTruthy();
    expect(getButton(/Approve & Update ERP/i).disabled).toBe(true);
    unsupportedView.unmount();

    // 204 Reject with reason_code
    let rejectPayload: unknown = null;
    server.use(
      http.post(
        '*/brain/api/v1/brain/proposals/:id/decision',
        async ({ request }) => {
          rejectPayload = await request.json();
          return new HttpResponse(null, { status: 204 });
        }
      )
    );

    renderModal(
      <ReorderProposalModal
        open
        onClose={() => {}}
        proposal={buildPendingProposal()}
        product={PANADOL_PRODUCT}
        branchLabel="MED-DT — Downtown"
      />
    );

    await user.selectOptions(
      await screen.findByLabelText(/Rejection reason/i),
      'stock_arriving'
    );
    await user.click(getButton(/Reject Suggestion/i));

    expect(
      await screen.findByText(/no changes were made in ERP/i)
    ).toBeTruthy();
    expect(rejectPayload).toEqual({
      decision: 'rejected',
      seen_arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
      reason_code: 'stock_arriving',
    });
  });
});

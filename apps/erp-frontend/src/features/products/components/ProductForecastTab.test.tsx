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
  INITIAL_PRODUCTS,
  ORGANIZATION_ID,
} from '../../../mocks/productHandlers';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { CurrentUser } from '../../../types/api';
import { ProductForecastTab } from './ProductForecastTab';

const AUGMENTIN = INITIAL_PRODUCTS[0];
const PANADOL = INITIAL_PRODUCTS[1];
const VITAMIN_D3 = INITIAL_PRODUCTS[2];

const server = setupServer(...branchHandlers, ...brainHandlers);

function seedCloudAuth(
  overrides: Partial<CurrentUser> = {},
  activeBranchId: string | null = MOCK_BRANCH_IDS.DOWNTOWN
) {
  tokenStorage.setActiveNode('cloud');
  tokenStorage.setTokens('cloud_access_token', 'cloud_refresh_token', 'cloud');
  syncApiClientBaseUrl('cloud');
  useAuthStore.setState({
    activeNode: 'cloud',
    currentUser: {
      user_id: '11111111-4444-4111-8111-000000000001',
      employee_id: '11111111-3333-4111-8111-000000000001',
      organization_id: ORGANIZATION_ID,
      username: 'admin@medcare.test',
      role: 'Admin',
      branch_scope: 'ALL',
      branch_ids: [],
      scopes: ['user:admin', 'inventory:read', 'inventory:write'],
      runtime_mode: 'Cloud',
      ...overrides,
    },
    organizationCode: 'MEDCARE',
    activeBranchId,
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
  resetMockBrainState();
  window.sessionStorage.clear();
  window.localStorage.clear();
  tokenStorage.clearAllNodes();
  seedCloudAuth();
});

afterEach(() => {
  cleanup();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  vi.restoreAllMocks();
});

describe('ProductForecastTab', () => {
  it('maps live Brain forecast points onto ForecastChart without exposing raw model_version', async () => {
    renderWithProviders(<ProductForecastTab product={AUGMENTIN} />);

    expect(
      await screen.findByRole('heading', { name: 'Demand Forecast' })
    ).toBeDefined();
    expect(await screen.findByText('High confidence')).toBeDefined();
    expect(screen.getByText('Period: Next 7 days')).toBeDefined();
    expect(screen.getByRole('img', { name: /Demand Forecast/i })).toBeDefined();
    expect(screen.queryByText(/Model:/i)).toBeNull();
    expect(screen.queryByText(/lgbm-global/i)).toBeNull();
  });

  it('renders a calm EmptyState on 404 NOT_FOUND rather than a degraded error alert', async () => {
    renderWithProviders(<ProductForecastTab product={VITAMIN_D3} />);

    expect(await screen.findByText('No forecast available yet')).toBeDefined();
    expect(screen.queryByText('Forecast unavailable')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull();
  });

  it('shows degraded alert with working Retry on 503 and plain-text 500 errors', async () => {
    const user = userEvent.setup();
    let attempt = 0;

    server.use(
      http.get('*/brain/api/v1/brain/forecasts/:productId', () => {
        attempt += 1;
        if (attempt === 1) {
          return HttpResponse.json(
            {
              error: {
                code: 'DEPENDENCY_UNAVAILABLE',
                message: 'Forecast engine unavailable.',
                details: [],
                trace_id: 'trace-503-forecast',
              },
            },
            { status: 503 }
          );
        }
        if (attempt === 2) {
          return new HttpResponse('Internal Server Error', {
            status: 500,
            headers: { 'Content-Type': 'text/plain' },
          });
        }
        return undefined;
      })
    );

    renderWithProviders(<ProductForecastTab product={AUGMENTIN} />);

    expect(await screen.findByText('Forecast unavailable')).toBeDefined();
    expect(screen.getByText(/temporarily unavailable/i)).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Try again' }));
    expect(
      await screen.findByText(/encountered an unexpected error/i)
    ).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Try again' }));
    expect(await screen.findByText('High confidence')).toBeDefined();
    expect(screen.queryByText('Forecast unavailable')).toBeNull();
  });

  it('translates known quality_flags and falls back cleanly on unknown flags', async () => {
    server.use(
      http.get('*/brain/api/v1/brain/forecasts/:productId', () =>
        HttpResponse.json({
          forecast_id: 'b1000000-0000-4000-8000-000000000099',
          product_id: PANADOL.product_id,
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          model_version: 'seasonal-naive-v1',
          feature_set_version: null,
          origin_date: '2026-12-29',
          generated_at: '2026-12-29T00:00:00Z',
          horizon_days: 7,
          forecast_confidence: 'low',
          cold_start: true,
          quality_flags: ['cold_start', 'future_v2_flag'],
          points: [
            {
              target_date: '2026-12-30',
              predicted_demand: 12,
              confidence_low: 8,
              confidence_high: 16,
            },
          ],
        })
      )
    );

    renderWithProviders(<ProductForecastTab product={PANADOL} />);

    expect(await screen.findByText('Low confidence')).toBeDefined();
    expect(
      screen.getByText(
        'Limited sales history — this estimate will improve as more sales are recorded.'
      )
    ).toBeDefined();
    expect(
      screen.getByText('Estimate notice: additional data quality check active.')
    ).toBeDefined();
    expect(screen.queryByText('future_v2_flag')).toBeNull();
  });

  it('resolves inactive branches via initialBranchId and reloads forecast on branch switch', async () => {
    const user = userEvent.setup();
    const INACTIVE_BRANCH_ID = '22222222-2222-4222-8222-000000000099';

    server.use(
      http.get('*/api/v1/branches', () =>
        HttpResponse.json({
          items: [
            {
              branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
              organization_id: ORGANIZATION_ID,
              branch_code: 'MED-DT',
              name: 'MedCare - Downtown Flagship',
              address: {
                line1: '12 Tahrir Sq',
                line2: null,
                city: 'Cairo',
                region: 'Cairo',
                postal_code: '11511',
                country_code: 'EG',
              },
              is_active: true,
              created_at: '2026-01-01T00:00:00Z',
              updated_at: '2026-01-01T00:00:00Z',
            },
            {
              branch_id: INACTIVE_BRANCH_ID,
              organization_id: ORGANIZATION_ID,
              branch_code: 'MED-OLD',
              name: 'MedCare - Old Maadi',
              address: {
                line1: '5 Road 9',
                line2: null,
                city: 'Cairo',
                region: 'Cairo',
                postal_code: '11728',
                country_code: 'EG',
              },
              is_active: false,
              created_at: '2025-01-01T00:00:00Z',
              updated_at: '2026-01-01T00:00:00Z',
            },
          ],
          page: 1,
          page_size: 100,
          total_count: 2,
          next_cursor: null,
        })
      ),
      http.get('*/brain/api/v1/brain/forecasts/:productId', ({ request }) => {
        const branchId = new URL(request.url).searchParams.get('branch_id');
        if (branchId === INACTIVE_BRANCH_ID) {
          return HttpResponse.json({
            forecast_id: 'b1000000-0000-4000-8000-000000000088',
            product_id: AUGMENTIN.product_id,
            branch_id: INACTIVE_BRANCH_ID,
            model_version: 'lgbm-v1',
            feature_set_version: 2,
            origin_date: '2026-12-29',
            generated_at: '2026-12-29T00:00:00Z',
            horizon_days: 14,
            forecast_confidence: 'medium',
            cold_start: false,
            quality_flags: ['censored_by_stockout'],
            points: [
              {
                target_date: '2026-12-30',
                predicted_demand: 10,
                confidence_low: 7,
                confidence_high: 13,
              },
            ],
          });
        }
        return undefined;
      })
    );

    renderWithProviders(
      <ProductForecastTab
        product={AUGMENTIN}
        initialBranchId={INACTIVE_BRANCH_ID}
      />
    );

    expect(await screen.findByText('Medium confidence')).toBeDefined();
    expect(screen.getByText('Period: Next 14 days')).toBeDefined();
    expect(
      screen.getByText(
        'Recent out-of-stock days may have lowered measured demand.'
      )
    ).toBeDefined();
    expect(
      screen.getByRole('option', {
        name: 'MED-OLD — MedCare - Old Maadi (Inactive)',
      })
    ).toBeDefined();

    await user.selectOptions(
      screen.getByLabelText('Branch'),
      MOCK_BRANCH_IDS.DOWNTOWN
    );

    await waitFor(() => {
      expect(screen.getByText('High confidence')).toBeDefined();
    });
    expect(screen.getByText('Period: Next 7 days')).toBeDefined();
  });
});

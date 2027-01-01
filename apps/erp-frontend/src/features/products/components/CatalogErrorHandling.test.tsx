/** @vitest-environment jsdom */
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { useForm } from 'react-hook-form';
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
import { toast } from '../../../lib/toast';
import {
  ADMIN_MOCK_USER,
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  setMockCapabilities,
} from '../../../mocks/handlers';
import { MOCK_BRANCH_IDS } from '../../../mocks/salesSeed';
const TEST_PRODUCT_ID = '11111111-4444-4111-8111-000000000001';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { ProductCategory } from '../../../types/api';
import {
  DEFAULT_CREATE_PRODUCT_FORM_VALUES,
  type CreateProductFormValues,
} from '../schemas/productSchema';
import { BranchStockSummaryPill } from './BranchStockSummaryPill';
import { CategoryFormModal } from './CategoryFormModal';
import { CreateProductModal } from './CreateProductModal';
import { ProductBarcodeField } from './ProductBarcodeField';
import { ProductSubUnitCodesSection } from './ProductSubUnitCodesSection';
import { useProductBarcodeField } from '../hooks/useProductBarcodeField';

const server = setupServer(...handlers);

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterAll(() => server.close());

beforeEach(async () => {
  server.resetHandlers();
  resetMockAuth();
  resetMockCapabilities();
  toast.dismiss();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
  useAuthStore.setState({ activeNode: 'cloud' });
  await useAuthStore.getState().login({
    organization_code: 'MEDCARE',
    username: ADMIN_MOCK_USER.username,
    password: 'password123',
  });
});

afterEach(() => {
  server.resetHandlers();
  toast.dismiss();
  cleanup();
  vi.restoreAllMocks();
});

describe('Catalog Error Handling Regressions (CAT-03, CAT-04, CAT-06, CAT-12)', () => {
  it('auto-opens ProductSubUnitCodesSection <details> when a server uom_code error is set (CAT-03)', () => {
    function Harness() {
      const { register } = useForm<CreateProductFormValues>({
        defaultValues: DEFAULT_CREATE_PRODUCT_FORM_VALUES,
      });
      return (
        <ProductSubUnitCodesSection
          disabled={false}
          hasStrip
          hasTablet={false}
          register={register}
          errors={{
            strip_uom: {
              uom_code: {
                type: 'server',
                message: 'Duplicate UOM code STRIP.',
              },
            },
          }}
        />
      );
    }

    const { container } = render(<Harness />);
    const details = container.querySelector('details');
    expect(details?.open).toBe(true);
    expect(screen.getByText('Duplicate UOM code STRIP.')).toBeDefined();
  });

  it('surfaces 422 validation details and 5xx supportRef in ProductBarcodeField (CAT-04)', async () => {
    const user = userEvent.setup();

    function BarcodeHarness() {
      const barcodeField = useProductBarcodeField({
        mode: 'create',
        setBarcodeValue: vi.fn(),
      });
      return (
        <ProductBarcodeField
          name="barcode"
          value="BAD-CODE"
          disabled={false}
          barcodeField={barcodeField}
          onChange={vi.fn()}
          onBlur={vi.fn()}
        />
      );
    }

    server.use(
      http.get('*/api/v1/products/resolve-barcode', () =>
        HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'Validation failed.',
              details: [
                {
                  field: 'code',
                  issue: 'Barcode code cannot exceed 300 characters.',
                },
              ],
              trace_id: 'tr-bc-422',
            },
          },
          { status: 422 }
        )
      )
    );

    const { unmount } = renderWithProviders(<BarcodeHarness />);
    await user.click(screen.getByRole('button', { name: 'Look up' }));

    expect(await screen.findByText('Invalid barcode')).toBeDefined();
    expect(
      screen.getByText(/Barcode code cannot exceed 300 characters\./)
    ).toBeDefined();

    unmount();

    server.use(
      http.get('*/api/v1/products/resolve-barcode', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Lookup backend unavailable.',
              details: [],
              trace_id:
                '00-abcdef12000000000000000000000000-1122334455667788-01',
            },
          },
          { status: 500 }
        )
      )
    );

    renderWithProviders(<BarcodeHarness />);
    await user.click(screen.getByRole('button', { name: 'Look up' }));

    expect(await screen.findByText('Could not verify barcode')).toBeDefined();
    expect(screen.getByText('abcdef12')).toBeDefined();
  });

  it('shows info toast instead of false success when server retains cleared category description (CAT-06)', async () => {
    const user = userEvent.setup();
    const infoSpy = vi.spyOn(toast, 'info');
    const successSpy = vi.spyOn(toast, 'success');

    const category: ProductCategory = {
      category_id: '11111111-3333-4111-8111-000000000001',
      organization_id: '11111111-1111-4111-8111-111111111101',
      parent_category_id: null,
      code: 'CAT-ANA',
      name: 'Analgesics',
      description: 'Original description',
      is_active: true,
      created_at: '2026-11-25T10:00:00+00:00',
      updated_at: '2026-11-25T10:00:00+00:00',
    };

    server.use(
      http.patch(`*/api/v1/product-categories/${category.category_id}`, () =>
        HttpResponse.json(
          {
            ...category,
            description: 'Original description',
          },
          { status: 200 }
        )
      )
    );

    renderWithProviders(
      <CategoryFormModal
        open
        category={category}
        categories={[category]}
        onClose={vi.fn()}
      />
    );

    const descInput = screen.getByLabelText('Description (optional)');
    await user.clear(descInput);
    await user.click(screen.getByRole('button', { name: 'Save changes' }));

    await waitFor(() => {
      expect(infoSpy).toHaveBeenCalledWith(
        expect.stringContaining('server kept existing values for: description')
      );
    });
    expect(successSpy).not.toHaveBeenCalled();
  });

  it('renders supportRef on 5xx and hides Retry on 403 in CreateProductModal and BranchStockSummaryPill (CAT-12)', async () => {
    const { unmount } = renderWithProviders(
      <CreateProductModal
        open
        categories={[]}
        isCategoriesError
        categoriesError={{
          title: 'Access denied',
          message: 'You do not have permission to view categories.',
          isRetryable: false,
        }}
        onRetryCategories={vi.fn()}
        onClose={vi.fn()}
      />
    );

    expect(screen.getByText('Access denied')).toBeDefined();
    expect(
      screen.getByText('You do not have permission to view categories.')
    ).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();

    unmount();

    server.use(
      http.get('*/api/v1/inventory/summary', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Summary database unavailable.',
              details: [],
              trace_id:
                '00-99887766000000000000000000000000-1122334455667788-01',
            },
          },
          { status: 500 }
        )
      )
    );

    const { unmount: unmountPill } = renderWithProviders(
      <BranchStockSummaryPill
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        productId={TEST_PRODUCT_ID}
        baseUomCode="TAB"
        enabled
      />
    );

    expect(await screen.findByText(/Ref: 99887766/)).toBeDefined();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined();

    unmountPill();

    server.use(
      http.get('*/api/v1/inventory/summary', () =>
        HttpResponse.json(
          {
            error: {
              code: 'FORBIDDEN_BRANCH',
              message: 'Forbidden branch.',
              details: [],
              trace_id: 'tr-sum-403',
            },
          },
          { status: 403 }
        )
      )
    );

    renderWithProviders(
      <BranchStockSummaryPill
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        productId={TEST_PRODUCT_ID}
        baseUomCode="TAB"
        enabled
      />
    );

    expect(
      await screen.findByText('Branch stock restricted for your account')
    ).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
  });
});

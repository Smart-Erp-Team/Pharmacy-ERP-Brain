import { useMemo, useState } from 'react';
import type { ForecastDataPoint } from '../../../components/ai/ForecastChart';
import type { SelectOption } from '../../../components/ui/Select';
import { useAuth } from '../../../hooks/useAuth';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { isBrainClientError } from '../../../lib/api/brainClient';
import { formatBrainError } from '../../../lib/api/brainErrorFormatting';
import { useProductsPageLookupQuery } from '../../../lib/api/catalogLookup';
import {
  useBrainAccess,
  useBrainForecastQuery,
} from '../../../lib/api/useBrain';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import {
  formatLocalTimestamp,
  getBrainForecastConfidenceLabel,
} from '../../../lib/formatters/brainLabels';
import type { Branch, Product } from '../../../types/api';

function toBranchOption(branch: Branch): SelectOption {
  const base = formatBranchLabel(branch);
  return {
    value: branch.branch_id,
    label: branch.is_active ? base : `${base} (Inactive)`,
  };
}

export function useAiForecastExplorer(
  branches: readonly Branch[],
  initialBranchId?: string
) {
  const { activeBranchId } = useAuth();
  const access = useBrainAccess();
  const [branchSelection, setBranchSelection] = useState(initialBranchId ?? '');
  const [searchTerm, setSearchTerm] = useState('');
  const [selectedProduct, setSelectedProduct] = useState<Product | null>(null);

  const debouncedSearch = useDebouncedValue(
    searchTerm.trim(),
    DEFAULT_DEBOUNCE_DELAY_MS
  );

  const branchOptions: readonly SelectOption[] = useMemo(
    () => branches.map(toBranchOption),
    [branches]
  );

  const effectiveBranchId = useMemo(() => {
    if (
      branchSelection &&
      branches.some((branch) => branch.branch_id === branchSelection)
    ) {
      return branchSelection;
    }
    if (
      activeBranchId &&
      branches.some((branch) => branch.branch_id === activeBranchId)
    ) {
      return activeBranchId;
    }
    return (
      branches.find((branch) => branch.is_active)?.branch_id ??
      branches[0]?.branch_id ??
      ''
    );
  }, [activeBranchId, branchSelection, branches]);

  const productsQuery = useProductsPageLookupQuery(
    {
      page: 1,
      page_size: 20,
      include_inactive: false,
      search: debouncedSearch || undefined,
    },
    { enabled: access.isOnline }
  );

  const products = useMemo(
    () => productsQuery.data?.items ?? [],
    [productsQuery.data?.items]
  );

  const activeProduct = useMemo(() => {
    if (selectedProduct) {
      const refreshed = products.find(
        (item) => item.product_id === selectedProduct.product_id
      );
      return refreshed ?? selectedProduct;
    }
    return products[0] ?? null;
  }, [products, selectedProduct]);

  const forecastQuery = useBrainForecastQuery(
    activeProduct?.product_id,
    effectiveBranchId
  );
  const forecast = forecastQuery.data;
  const isNotFound =
    forecastQuery.isError &&
    isBrainClientError(forecastQuery.error) &&
    (forecastQuery.error.code === 'NOT_FOUND' ||
      forecastQuery.error.status === 404);
  const errorFeedback =
    forecastQuery.isError && !isNotFound
      ? formatBrainError(forecastQuery.error, { context: 'forecast' })
      : null;

  const chartData: readonly ForecastDataPoint[] | null = isNotFound
    ? []
    : forecast
      ? forecast.points.map((point) => ({
          date: point.target_date,
          predicted: point.predicted_demand,
          lowerBound: point.confidence_low,
          upperBound: point.confidence_high,
        }))
      : null;

  const periodLabel = forecast
    ? `Next ${forecast.horizon_days} ${forecast.horizon_days === 1 ? 'day' : 'days'}`
    : undefined;
  const confidenceLabel = forecast
    ? getBrainForecastConfidenceLabel(forecast.forecast_confidence)
    : undefined;
  const description = activeProduct
    ? forecast
      ? `Expected daily demand for ${activeProduct.name} (${activeProduct.base_uom_code}) · Updated ${formatLocalTimestamp(forecast.generated_at)}`
      : `Expected daily demand for ${activeProduct.name} (${activeProduct.base_uom_code}).`
    : 'Pick a medicine and branch to view its expected daily demand.';
  const unavailableReason = !access.isOnline
    ? 'You are currently offline. Reconnect to Central Office to load demand forecasts.'
    : errorFeedback
      ? errorFeedback.supportRef
        ? `${errorFeedback.message} (Support ref: ${errorFeedback.supportRef})`
        : errorFeedback.message
      : undefined;

  return {
    isOnline: access.isOnline,
    branchOptions,
    branchId: effectiveBranchId,
    setBranchId: setBranchSelection,
    searchTerm,
    setSearchTerm,
    products,
    productsQuery,
    activeProduct,
    selectProduct: setSelectedProduct,
    forecastQuery,
    forecast,
    errorFeedback,
    chartData,
    periodLabel,
    confidenceLabel,
    description,
    unavailableReason,
  };
}

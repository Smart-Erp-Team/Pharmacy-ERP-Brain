import { useState } from 'react';
import type { ForecastDataPoint } from '../../../components/ai/ForecastChart';
import type { SelectOption } from '../../../components/ui/Select';
import { useAuth } from '../../../hooks/useAuth';
import { isBrainClientError } from '../../../lib/api/brainClient';
import { formatBrainError } from '../../../lib/api/brainErrorFormatting';
import {
  useBrainAccess,
  useBrainForecastQuery,
} from '../../../lib/api/useBrain';
import {
  formatLocalTimestamp,
  getBrainForecastConfidenceLabel,
} from '../../../lib/formatters/brainLabels';
import type { Product } from '../../../types/api';
import { useAllBranchesQuery, type Branch } from '../../branches';

const optVal = (option: SelectOption | undefined) =>
  typeof option === 'string' ? option : (option?.value ?? '');

function toBranchOption(branch: Branch): SelectOption {
  const base = `${branch.branch_code} — ${branch.name}`;
  return {
    value: branch.branch_id,
    label: branch.is_active ? base : `${base} (Inactive)`,
  };
}

export function useProductForecastTab(
  product: Product,
  initialBranchId?: string | null
) {
  const { activeBranchId, canAccessBranch } = useAuth();
  const { canReadInsights, isOnline } = useBrainAccess();
  const branchesQ = useAllBranchesQuery(
    { include_inactive: true },
    { enabled: canReadInsights }
  );

  const options: readonly SelectOption[] = (branchesQ.data ?? [])
    .filter((branch) => canAccessBranch(branch.branch_id))
    .map(toBranchOption);

  const normalizedInitial = initialBranchId?.trim() ?? '';
  const [selection, setSelection] = useState<{
    seed: string;
    branchId: string;
  } | null>(null);
  const preferredId =
    selection?.seed === normalizedInitial
      ? selection.branchId
      : normalizedInitial;

  const branchId = options.some((opt) => optVal(opt) === preferredId)
    ? preferredId
    : activeBranchId && options.some((opt) => optVal(opt) === activeBranchId)
      ? activeBranchId
      : optVal(options[0]);

  const setBranchId = (nextBranchId: string) => {
    setSelection({ seed: normalizedInitial, branchId: nextBranchId });
  };

  const forecastQ = useBrainForecastQuery(product.product_id, branchId);
  const forecast = forecastQ.data;
  const isNotFound =
    forecastQ.isError &&
    isBrainClientError(forecastQ.error) &&
    (forecastQ.error.code === 'NOT_FOUND' || forecastQ.error.status === 404);
  const errorFeedback =
    forecastQ.isError && !isNotFound
      ? formatBrainError(forecastQ.error, { context: 'forecast' })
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
  const description = forecast
    ? `Expected daily demand for ${product.name} (${product.base_uom_code}) · Updated ${formatLocalTimestamp(forecast.generated_at)}`
    : `Expected daily demand for ${product.name} (${product.base_uom_code}).`;
  const unavailableReason = !isOnline
    ? 'You are currently offline. Reconnect to Central Office to load demand forecasts.'
    : errorFeedback
      ? errorFeedback.supportRef
        ? `${errorFeedback.message} (Support ref: ${errorFeedback.supportRef})`
        : errorFeedback.message
      : undefined;

  return {
    branchesQ,
    options,
    branchId,
    setBranchId,
    forecastQ,
    forecast,
    isOnline,
    errorFeedback,
    chartData,
    periodLabel,
    confidenceLabel,
    description,
    unavailableReason,
  };
}

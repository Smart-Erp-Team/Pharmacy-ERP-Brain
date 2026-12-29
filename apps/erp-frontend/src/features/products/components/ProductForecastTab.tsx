import { ForecastChart } from '../../../components/ai/ForecastChart';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Select } from '../../../components/ui/Select';
import { Skeleton } from '../../../components/ui/Skeleton';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import type { Product } from '../../../types/api';
import { useProductForecastTab } from '../hooks/useProductForecastTab';
import { ForecastQualityNotice } from './ForecastQualityNotice';

export interface ProductForecastTabProps {
  readonly product: Product;
  readonly initialBranchId?: string | null;
}

export function ProductForecastTab({
  product,
  initialBranchId,
}: ProductForecastTabProps) {
  const {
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
  } = useProductForecastTab(product, initialBranchId);

  if (branchesQ.isLoading) {
    return (
      <Card>
        <div
          role="status"
          aria-busy="true"
          aria-label="Loading demand forecast branches"
          className="flex flex-col gap-4 p-4"
        >
          <Skeleton className="h-9 w-72" />
          <Skeleton className="h-64 w-full" />
        </div>
      </Card>
    );
  }

  if (branchesQ.isError) {
    return (
      <ErrorAlert
        title="Could not load branches"
        error={queryErrorFeedback(branchesQ.error, {
          fallbackTitle: 'Could not load branches',
          fallbackMessage: 'Unable to load branches for demand forecasting.',
        })}
        isRetrying={branchesQ.isFetching}
        onRetry={() => void branchesQ.refetch()}
      />
    );
  }

  if (options.length === 0) {
    return (
      <Card>
        <div className="p-4">
          <EmptyState
            title="No branches available"
            description="No permitted branches were found to view demand forecasts."
          />
        </div>
      </Card>
    );
  }

  return (
    <div className="flex flex-col gap-4">
      <div className="min-w-[240px] sm:max-w-sm">
        <Select
          label="Branch"
          options={options}
          value={branchId}
          onChange={(event) => setBranchId(event.target.value)}
        />
      </div>
      {forecast && forecast.quality_flags.length > 0 ? (
        <ForecastQualityNotice flags={forecast.quality_flags} />
      ) : null}
      <ForecastChart
        title="Demand Forecast"
        description={description}
        confidenceLabel={confidenceLabel}
        periodLabel={periodLabel}
        unitLabel={product.base_uom_code}
        isLoading={forecastQ.isLoading}
        unavailable={!forecastQ.isLoading && (!isOnline || !!errorFeedback)}
        unavailableReason={unavailableReason}
        unavailableAction={
          errorFeedback?.isRetryable ? (
            <Button
              variant="secondary"
              size="sm"
              isLoading={forecastQ.isFetching}
              onClick={() => void forecastQ.refetch()}
            >
              Try again
            </Button>
          ) : undefined
        }
        emptyTitle="No forecast available yet"
        emptyDescription="There is not enough sales history yet to generate a demand forecast for this medicine at this branch."
        data={chartData}
      />
    </div>
  );
}

import { ArrowUpRight } from 'lucide-react';
import { Link } from 'react-router-dom';
import { ForecastChart } from '../../../components/ai/ForecastChart';
import { ForecastQualityNotice } from '../../../components/ai/ForecastQualityNotice';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { EmptyState } from '../../../components/ui/EmptyState';
import { buildForecastDeepLink } from '../../../lib/formatters/brainLabels';
import type { Branch } from '../../../types/api';
import { useAiForecastExplorer } from '../hooks/useAiForecastExplorer';
import { AiForecastMedicinePicker } from './AiForecastMedicinePicker';

export interface AiDemandForecastExplorerProps {
  readonly branches: readonly Branch[];
  readonly initialBranchId?: string;
  readonly productsPath?: string;
}

/**
 * Interactive Demand Forecast Explorer for the `/ai` hub (lazy-loaded so
 * `vendor-recharts` stays strictly in an async chunk).
 */
export function AiDemandForecastExplorer({
  branches,
  initialBranchId,
  productsPath,
}: AiDemandForecastExplorerProps) {
  const explorer = useAiForecastExplorer(branches, initialBranchId);

  if (explorer.branchOptions.length === 0) {
    return (
      <EmptyState
        title="No branches available"
        description="No permitted branches were found to inspect demand forecasts."
      />
    );
  }

  const productDetailsHref =
    productsPath && explorer.activeProduct && explorer.branchId
      ? buildForecastDeepLink(
          productsPath,
          explorer.activeProduct.product_id,
          explorer.branchId
        )
      : null;

  return (
    <div className="flex flex-col gap-5">
      <AiForecastMedicinePicker
        branchOptions={explorer.branchOptions}
        branchId={explorer.branchId}
        onBranchChange={explorer.setBranchId}
        searchTerm={explorer.searchTerm}
        onSearchChange={explorer.setSearchTerm}
        products={explorer.products}
        selectedProductId={explorer.activeProduct?.product_id ?? null}
        isLoading={explorer.productsQuery.isPending}
        isError={explorer.productsQuery.isError}
        error={explorer.productsQuery.error}
        isFetching={explorer.productsQuery.isFetching}
        onRetry={() => void explorer.productsQuery.refetch()}
        onSelectProduct={explorer.selectProduct}
      />

      {explorer.activeProduct ? (
        <div className="flex flex-col gap-4">
          {explorer.forecast && explorer.forecast.quality_flags.length > 0 ? (
            <ForecastQualityNotice flags={explorer.forecast.quality_flags} />
          ) : null}

          <div className="border-border bg-background/50 flex flex-wrap items-center justify-between gap-2 rounded-md border px-4 py-2.5">
            <span className="text-body-sm text-text-secondary">
              Viewing forecast for{' '}
              <strong className="text-text font-semibold">
                {explorer.activeProduct.name}
              </strong>
            </span>
            {productDetailsHref ? (
              <Link
                to={productDetailsHref}
                className={buttonVariants({ variant: 'ghost', size: 'xs' })}
              >
                Open medicine details
                <ArrowUpRight className="h-3.5 w-3.5" aria-hidden="true" />
              </Link>
            ) : null}
          </div>

          <ForecastChart
            title="Demand Forecast"
            description={explorer.description}
            confidenceLabel={explorer.confidenceLabel}
            periodLabel={explorer.periodLabel}
            unitLabel={explorer.activeProduct.base_uom_code}
            isLoading={explorer.forecastQuery.isLoading}
            unavailable={
              !explorer.forecastQuery.isLoading &&
              (!explorer.isOnline || Boolean(explorer.errorFeedback))
            }
            unavailableReason={explorer.unavailableReason}
            unavailableAction={
              explorer.errorFeedback?.isRetryable ? (
                <Button
                  variant="secondary"
                  size="sm"
                  isLoading={explorer.forecastQuery.isFetching}
                  onClick={() => void explorer.forecastQuery.refetch()}
                >
                  Try again
                </Button>
              ) : undefined
            }
            emptyTitle="No forecast available yet"
            emptyDescription="There is not enough sales history yet to generate a demand forecast for this medicine at this branch."
            data={explorer.chartData}
          />
        </div>
      ) : !explorer.productsQuery.isPending &&
        !explorer.productsQuery.isError ? (
        <EmptyState
          title="Select a medicine"
          description="Choose a medicine above to inspect its expected daily demand."
        />
      ) : null}
    </div>
  );
}

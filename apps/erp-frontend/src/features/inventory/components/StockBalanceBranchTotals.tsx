import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Skeleton } from '../../../components/ui/Skeleton';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { useInventorySummaryQuery } from '../hooks/useInventoryQueries';
import {
  formatUnitCost,
  formatNumericDisplay,
} from '../schemas/inventoryAdjustmentSchema';

export function StockBalanceBranchTotals({
  branchId,
  productId,
  baseUomCode,
}: {
  branchId: string;
  productId: string;
  baseUomCode?: string | null;
}) {
  const summary = useInventorySummaryQuery({
    branch_id: branchId,
    product_id: productId,
  });
  return (
    <section aria-label="Branch totals">
      <h4 className="mb-2 font-semibold">Branch Totals</h4>
      {summary.data && !summary.isError ? (
        <dl className="border-border mb-3 grid grid-cols-1 gap-3 border-b pb-3 sm:grid-cols-3">
          {[
            {
              label: 'Total On-Hand',
              value: formatNumericDisplay(summary.data.total_on_hand_qty_base),
              unit: summary.data.base_uom_code || baseUomCode,
            },
            {
              label: 'Total Available',
              value: formatNumericDisplay(
                summary.data.total_available_qty_base
              ),
              unit: summary.data.base_uom_code || baseUomCode,
              color:
                summary.data.total_available_qty_base > 0
                  ? 'text-success'
                  : 'text-danger',
            },
            {
              label: 'Weighted Avg Cost',
              value: formatUnitCost(
                summary.data.weighted_average_unit_cost_base
              ),
            },
          ].map(({ label, value, unit, color }) => (
            <div key={label}>
              <dt className="text-caption text-text-secondary">{label}</dt>
              <dd
                className={`text-title font-bold tabular-nums ${color ?? 'text-text'}`}
              >
                {value}{' '}
                {unit && (
                  <span className="text-caption text-text-muted">{unit}</span>
                )}
              </dd>
            </div>
          ))}
        </dl>
      ) : summary.isError ? (
        (() => {
          const feedback = queryErrorFeedback(summary.error, {
            fallbackTitle: 'Branch totals unavailable',
            fallbackMessage: 'Branch totals unavailable.',
          });
          return (
            <Alert
              variant="warning"
              title={feedback.title}
              supportRef={feedback.supportRef}
            >
              <div className="flex flex-wrap items-center justify-between gap-2">
                <span>{feedback.message}</span>
                {feedback.isRetryable ? (
                  <Button
                    size="sm"
                    variant="secondary"
                    isLoading={summary.isFetching}
                    onClick={() => void summary.refetch()}
                  >
                    Retry branch totals
                  </Button>
                ) : null}
              </div>
            </Alert>
          );
        })()
      ) : (
        <div role="status" aria-label="Loading branch totals">
          <Skeleton className="mb-3 h-14 w-full" />
        </div>
      )}
    </section>
  );
}

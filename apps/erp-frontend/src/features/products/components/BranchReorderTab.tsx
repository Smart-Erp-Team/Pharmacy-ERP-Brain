import {
  formatApiErrorMessage,
  getServerSupportTraceId,
} from '../../../lib/api/errorFormatting';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Select } from '../../../components/ui/Select';
import { Skeleton } from '../../../components/ui/Skeleton';
import type { Product } from '../../../types/api';
import { useBranchReorderTab } from '../hooks/useReorderRuleForm';
import { BranchStockSummaryPill } from './BranchStockSummaryPill';
import { ReorderRuleForm } from './ReorderRuleForm';

export interface BranchReorderTabProps {
  product: Product;
  canWriteOverride?: boolean;
}

function renderRetryAlert(
  title: string,
  error: unknown,
  fallback: string,
  busy: boolean,
  onRetry: () => void
) {
  return (
    <ErrorAlert
      title={title}
      error={{
        message: formatApiErrorMessage(error, fallback),
        supportRef: getServerSupportTraceId(error),
      }}
      isRetrying={busy}
      onRetry={onRetry}
    />
  );
}

export function BranchReorderTab({
  product,
  canWriteOverride = true,
}: BranchReorderTabProps) {
  const {
    canRead,
    canWrite,
    runtime,
    branchesQ,
    options,
    branchId,
    setSelectedId,
    ruleQ,
  } = useBranchReorderTab(product.product_id, canWriteOverride);

  return (
    <Card>
      <CardHeader
        title="Branch Reorder Settings"
        description="Branch-specific stock thresholds measured in the product base unit."
        action={
          <Badge variant="info">Base unit: {product.base_uom_code}</Badge>
        }
      />
      <div className="flex flex-col gap-4 p-4">
        {!canRead ? (
          <Alert variant="warning" title="Access restricted">
            Reorder configuration requires inventory read permission.
          </Alert>
        ) : branchesQ.isLoading ? (
          <div role="status" aria-busy="true" aria-label="Loading branches">
            <Skeleton className="h-9 w-72" />
          </div>
        ) : branchesQ.isError ? (
          renderRetryAlert(
            'Could not load branches',
            branchesQ.error,
            'Unable to load branches.',
            branchesQ.isFetching,
            () => void branchesQ.refetch()
          )
        ) : options.length === 0 ? (
          <EmptyState
            title="No branches available"
            description="No active permitted branches were found for reorder configuration."
          />
        ) : (
          <>
            <div className="flex flex-wrap items-end justify-between gap-3">
              <div className="min-w-[240px] flex-1 sm:max-w-sm">
                <Select
                  label="Branch"
                  options={options}
                  value={branchId}
                  onChange={(e) => setSelectedId(e.target.value)}
                />
              </div>
              <BranchStockSummaryPill
                branchId={branchId}
                productId={product.product_id}
                baseUomCode={product.base_uom_code}
                enabled={canRead}
              />
            </div>
            {ruleQ.isError ? (
              renderRetryAlert(
                'Could not load reorder rule',
                ruleQ.error,
                'Unable to load reorder rule.',
                ruleQ.isFetching,
                () => void ruleQ.refetch()
              )
            ) : ruleQ.isLoading ? (
              <div
                role="status"
                aria-busy="true"
                aria-label="Loading reorder rule"
              >
                <Skeleton className="h-24 w-full" />
              </div>
            ) : (
              <ReorderRuleForm
                key={`${product.product_id}-${branchId}`}
                branchId={branchId}
                product={product}
                rule={ruleQ.data ?? null}
                canWrite={canWrite}
                runtime={runtime}
              />
            )}
          </>
        )}
      </div>
    </Card>
  );
}

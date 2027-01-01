import { useState } from 'react';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Select } from '../../../components/ui/Select';
import { Skeleton } from '../../../components/ui/Skeleton';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { canApproveBrainProposals } from '../../../lib/auth/permissions';
import type { Product } from '../../../types/api';
import { useBranchReorderTab } from '../hooks/useReorderRuleForm';
import { AiReorderSuggestionBanner } from './AiReorderSuggestionBanner';
import { BranchStockSummaryPill } from './BranchStockSummaryPill';
import { ReorderRuleForm } from './ReorderRuleForm';

export interface BranchReorderTabProps {
  product: Product;
  canWriteOverride?: boolean;
  initialBranchId?: string | null;
}

export function BranchReorderTab({
  product,
  canWriteOverride = true,
  initialBranchId,
}: BranchReorderTabProps) {
  const [ruleFormResetKey, setRuleFormResetKey] = useState(0);
  const {
    canRead,
    canWrite,
    runtime,
    currentUser,
    branchesQ,
    options,
    branchId,
    branchLabel,
    setSelectedId,
    ruleQ,
  } = useBranchReorderTab(
    product.product_id,
    canWriteOverride,
    initialBranchId
  );
  const showAiBanner =
    canApproveBrainProposals(runtime, currentUser) && branchId.length > 0;

  return (
    <Card>
      <CardHeader
        title="Reorder Levels"
        description="Branch-specific stock thresholds measured in the product base unit."
        action={
          <Badge variant="info" className="font-mono">
            Base unit: {product.base_uom_code}
          </Badge>
        }
      />
      <div className="flex flex-col gap-5 p-5">
        {!canRead ? (
          <Alert variant="warning" title="Access restricted">
            Reorder configuration requires inventory read permission.
          </Alert>
        ) : branchesQ.isLoading ? (
          <div role="status" aria-busy="true" aria-label="Loading branches">
            <Skeleton className="h-9 w-72" />
          </div>
        ) : branchesQ.isError ? (
          <ErrorAlert
            title="Could not load branches"
            error={queryErrorFeedback(branchesQ.error, {
              fallbackTitle: 'Could not load branches',
              fallbackMessage: 'Unable to load branches.',
            })}
            isRetrying={branchesQ.isFetching}
            onRetry={() => void branchesQ.refetch()}
          />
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
              <ErrorAlert
                title="Could not load reorder rule"
                error={queryErrorFeedback(ruleQ.error, {
                  fallbackTitle: 'Could not load reorder rule',
                  fallbackMessage: 'Unable to load reorder rule.',
                })}
                isRetrying={ruleQ.isFetching}
                onRetry={() => void ruleQ.refetch()}
              />
            ) : ruleQ.isLoading ? (
              <div
                role="status"
                aria-busy="true"
                aria-label="Loading reorder rule"
              >
                <Skeleton className="h-24 w-full" />
              </div>
            ) : (
              <>
                {showAiBanner ? (
                  <AiReorderSuggestionBanner
                    product={product}
                    branchId={branchId}
                    branchLabel={branchLabel}
                    currentRule={ruleQ.data ?? null}
                    onApproved={() => setRuleFormResetKey((prev) => prev + 1)}
                  />
                ) : null}
                <ReorderRuleForm
                  key={`${product.product_id}-${branchId}-${ruleFormResetKey}`}
                  branchId={branchId}
                  product={product}
                  rule={ruleQ.data ?? null}
                  canWrite={canWrite}
                  runtime={runtime}
                />
              </>
            )}
          </>
        )}
      </div>
    </Card>
  );
}

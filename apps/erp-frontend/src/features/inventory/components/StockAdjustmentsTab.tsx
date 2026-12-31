import { History } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Skeleton } from '../../../components/ui/Skeleton';
import type { InventoryTxn } from '../../../types/api';
import { useAdjustmentForm } from '../hooks/useAdjustmentForm';
import { AdjustmentFormFooter } from './AdjustmentFormFooter';
import { AdjustmentFormHeader } from './AdjustmentFormHeader';
import { AdjustmentLinesSection } from './AdjustmentLinesSection';
import { CloudAdjustmentsBanner } from './CloudAdjustmentsBanner';

export interface StockAdjustmentsTabProps {
  branchId: string;
  initialReversalTxn?: InventoryTxn | null;
  onClearReversal?: () => void;
  onViewHistory?: () => void;
}

export function StockAdjustmentsTab(props: StockAdjustmentsTabProps) {
  const form = useAdjustmentForm(props);
  if (form.canAccessTab && form.runtime !== 'BranchLocal') {
    return <CloudAdjustmentsBanner />;
  }
  if (!form.canAccessTab || !props.branchId.trim()) {
    return (
      <Card>
        <CardHeader title="Adjust Stock" />
        {!form.canAccessTab ? (
          <div className="p-5">
            <Alert variant="warning" title="Access restricted">
              Adjusting stock is available to Admin and Pharmacist roles only.
            </Alert>
          </div>
        ) : (
          <EmptyState
            title="Select a branch"
            description="Choose an active branch to update stock quantities."
          />
        )}
      </Card>
    );
  }
  return (
    <div className="flex flex-col gap-4">
      {form.readOnlyNotice ? (
        <Alert variant="info" title={form.readOnlyNotice.title}>
          {form.readOnlyNotice.body}
        </Alert>
      ) : null}
      <Card>
        <CardHeader
          title="Adjust Stock"
          description="Add opening or new stock, fix a shelf count difference, or write off damaged or expired items."
          action={
            props.onViewHistory ? (
              <Button
                type="button"
                variant="ghost"
                size="sm"
                leadingIcon={<History className="h-4 w-4" aria-hidden="true" />}
                onClick={props.onViewHistory}
              >
                View Stock History
              </Button>
            ) : undefined
          }
        />
        <div className="p-5">
          {form.hasLookupsError ? (
            <Alert
              variant="danger"
              supportRef={form.lookupSupportRef}
              title={
                form.lookupsErrorFeedback?.title ??
                'Could not load shelf locations'
              }
            >
              <div className="flex flex-wrap items-center justify-between gap-3">
                <span>{form.lookupsErrorMessage}</span>
                {form.lookupsErrorFeedback?.isRetryable !== false ? (
                  <Button
                    variant="secondary"
                    size="sm"
                    isLoading={form.isRetryingLookups}
                    onClick={form.retryLookups}
                  >
                    Retry
                  </Button>
                ) : null}
                {form.backToAdjustments ? (
                  <Button
                    variant="secondary"
                    size="sm"
                    onClick={form.backToAdjustments}
                  >
                    Back to adjustments
                  </Button>
                ) : null}
              </div>
            </Alert>
          ) : form.isLoadingLookups ? (
            <div
              role="status"
              aria-busy="true"
              aria-label="Loading adjustment options"
              className="flex flex-col gap-3"
            >
              <Skeleton className="h-10 w-full" />
              <Skeleton className="h-28 w-full" />
            </div>
          ) : (
            <form
              onSubmit={form.onSubmit}
              className="flex flex-col gap-5"
              noValidate
            >
              <ErrorAlert
                title="Could not save stock update"
                error={form.submitError}
              />
              <AdjustmentFormHeader {...form.headerProps} />
              {form.transactionType !== 'REVERSAL' ? (
                <AdjustmentLinesSection form={form} />
              ) : null}
              {form.canWriteAdjustments ? (
                <AdjustmentFormFooter
                  transactionType={form.transactionType}
                  isDirty={form.isDirty}
                  reversesTxnId={form.reversesTxnId}
                  isSubmittingForm={form.isSubmittingForm}
                  isResolvingBarcode={form.isResolvingBarcode}
                  onReset={form.resetForm}
                />
              ) : null}
            </form>
          )}
        </div>
      </Card>
    </div>
  );
}

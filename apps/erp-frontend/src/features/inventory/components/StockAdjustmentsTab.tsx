import { History, Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Skeleton } from '../../../components/ui/Skeleton';
import type { InventoryTxn } from '../../../types/api';
import { useAdjustmentForm } from '../hooks/useAdjustmentForm';
import { AdjustmentBarcodeScanBar } from './AdjustmentBarcodeScanBar';
import { AdjustmentFormHeader } from './AdjustmentFormHeader';
import { AdjustmentLineRow } from './AdjustmentLineRow';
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
          <div className="p-4">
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
        <div className="p-4">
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
                    isLoading={form.isRetryingLookups}
                    onClick={form.retryLookups}
                  >
                    Retry
                  </Button>
                ) : null}
                {form.backToAdjustments ? (
                  <Button variant="secondary" onClick={form.backToAdjustments}>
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
              className="flex flex-col gap-4"
              noValidate
            >
              <ErrorAlert
                title="Could not save stock update"
                error={form.submitError}
              />
              <AdjustmentFormHeader {...form.headerProps} />
              {form.transactionType !== 'REVERSAL' ? (
                <>
                  {form.showScanBar ? (
                    <AdjustmentBarcodeScanBar {...form.scanBarProps} />
                  ) : null}
                  <div className="flex items-center justify-between gap-2">
                    <h3 className="text-card-title text-text">Items</h3>
                    <Button
                      variant="secondary"
                      disabled={form.isFormDisabled}
                      leadingIcon={
                        <Plus className="h-4 w-4" aria-hidden="true" />
                      }
                      onClick={form.handleAddLine}
                    >
                      Add line
                    </Button>
                  </div>
                  {form.linesError ? (
                    <Alert variant="danger">{form.linesError}</Alert>
                  ) : null}
                  <div className="flex flex-col gap-3">
                    {form.fields.map((field, index) => (
                      <AdjustmentLineRow
                        key={field.id}
                        index={index}
                        lineErrors={form.errors.lines?.[index]}
                        {...form.lineRowBaseProps}
                      />
                    ))}
                  </div>
                </>
              ) : null}
              {form.canWriteAdjustments ? (
                <div className="border-border flex flex-wrap items-center justify-between gap-2 border-t pt-4">
                  {form.isDirty ? (
                    <span className="text-body-sm text-warning font-medium">
                      Unsaved changes — switching tabs or branches will discard
                      this entry.
                    </span>
                  ) : (
                    <span />
                  )}
                  <div className="flex items-center gap-2">
                    <Button
                      variant="secondary"
                      disabled={
                        form.isSubmittingForm ||
                        (!form.isDirty && !form.reversesTxnId)
                      }
                      onClick={form.resetForm}
                    >
                      Reset
                    </Button>
                    <Button
                      type="submit"
                      disabled={
                        form.isSubmittingForm || form.isResolvingBarcode
                      }
                      isLoading={form.isSubmittingForm}
                    >
                      {form.transactionType === 'REVERSAL'
                        ? 'Confirm Undo'
                        : 'Save Stock Update'}
                    </Button>
                  </div>
                </div>
              ) : null}
            </form>
          )}
        </div>
      </Card>
    </div>
  );
}

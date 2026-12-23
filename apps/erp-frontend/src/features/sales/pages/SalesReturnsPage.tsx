import { useSalesAccess } from '../hooks/useSalesBranches';
import { useState } from 'react';
import { Plus } from 'lucide-react';
import { useSearchParams } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { PageHeading } from '../../../components/ui/PageHeading';
import { canCreateSalesReturn } from '../../../lib/auth/permissions';
import { CreateSalesReturnSection } from '../components/returns/CreateSalesReturnSection';
import { SalesReturnsHistoryCard } from '../components/returns/SalesReturnsHistoryCard';

export interface SalesReturnsPageProps {
  returnsPath: string;
  buildReturnDetailPath: (id: string) => string;
  invoicesPath: string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesReturnsPage({
  buildReturnDetailPath,
  invoicesPath,
  buildInvoiceDetailPath,
}: SalesReturnsPageProps) {
  const {
    runtime,
    scopes,
    writeBranchId: effectiveBranchId,
    canRead,
  } = useSalesAccess();
  const [searchParams, setSearchParams] = useSearchParams();
  const [manualCreateOpen, setManualCreateOpen] = useState(false);

  const canCreate = canCreateSalesReturn(runtime, scopes);
  const urlInvoiceId = searchParams.get('invoiceId')?.trim() ?? '';
  const isCreateOpen = canCreate && (Boolean(urlInvoiceId) || manualCreateOpen);

  const clearInvoiceId = () => {
    setSearchParams(
      (prev) => {
        if (!prev.has('invoiceId')) return prev;
        const next = new URLSearchParams(prev);
        next.delete('invoiceId');
        return next;
      },
      { replace: true }
    );
  };

  const handleSelectInvoice = (invoiceId: string) => {
    const nextParams = new URLSearchParams(searchParams);
    nextParams.set('invoiceId', invoiceId);
    setSearchParams(nextParams, { replace: true });
    setManualCreateOpen(true);
  };

  const handleClearInvoice = () => {
    if (urlInvoiceId) {
      clearInvoiceId();
    }
    setManualCreateOpen(true);
  };

  const handleCloseCreate = () => {
    setManualCreateOpen(false);
    if (urlInvoiceId) {
      clearInvoiceId();
    }
  };

  if (!canRead) {
    return (
      <div className="flex flex-col gap-6">
        <PageHeading
          eyebrow="Sales & POS"
          title="Sales Returns"
          description="Process branch returns and review posted stock movements and cash refunds."
        />
        <Alert variant="warning" title="Access restricted">
          Viewing sales returns requires the sales:read permission scope.
        </Alert>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Sales & POS"
        title="Sales Returns"
        description="Process branch sales returns by product unit, assign stock dispositions, and settle or inspect cash refunds."
        actions={
          canCreate && !isCreateOpen ? (
            <Button
              variant="primary"
              leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
              onClick={() => setManualCreateOpen(true)}
            >
              New sales return
            </Button>
          ) : undefined
        }
      />

      {!canCreate ? (
        <Alert variant="info" title="Read-only mode">
          {runtime === 'Cloud'
            ? 'Creating sales returns is only available on a BranchLocal terminal. Cloud mode displays synchronized return history.'
            : 'Your account has read-only access to sales returns. Posting returns requires the return:write permission scope.'}
        </Alert>
      ) : null}

      {isCreateOpen ? (
        <CreateSalesReturnSection
          selectedInvoiceId={urlInvoiceId}
          activeBranchId={effectiveBranchId}
          invoicesPath={invoicesPath}
          buildReturnDetailPath={buildReturnDetailPath}
          buildInvoiceDetailPath={buildInvoiceDetailPath}
          onSelectInvoice={handleSelectInvoice}
          onClearInvoice={handleClearInvoice}
          onClose={handleCloseCreate}
        />
      ) : null}

      <SalesReturnsHistoryCard
        key={effectiveBranchId}
        buildReturnDetailPath={buildReturnDetailPath}
        buildInvoiceDetailPath={buildInvoiceDetailPath}
      />
    </div>
  );
}

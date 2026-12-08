import { useState } from 'react';
import { Plus } from 'lucide-react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { PageHeading } from '../../../components/ui/PageHeading';
import { useAuth } from '../../../hooks/useAuth';
import {
  canCreateSalesReturn,
  canReadSales,
} from '../../../lib/auth/permissions';
import { CreateSalesReturnSection } from '../components/returns/CreateSalesReturnSection';
import { SalesReturnsHistoryCard } from '../components/returns/SalesReturnsHistoryCard';

export interface SalesReturnsPageProps {
  returnsPath: string;
  buildReturnDetailPath: (id: string) => string;
  invoicesPath: string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesReturnsPage({
  returnsPath,
  buildReturnDetailPath,
  invoicesPath,
  buildInvoiceDetailPath,
}: SalesReturnsPageProps) {
  const { runtime, scopes, branchScope, activeBranchId, branchIds } = useAuth();
  const navigate = useNavigate();
  const [searchParams, setSearchParams] = useSearchParams();
  const [manualCreateOpen, setManualCreateOpen] = useState(false);

  const canRead = canReadSales(scopes);
  const canCreate = canCreateSalesReturn(runtime, scopes);
  const urlInvoiceId = searchParams.get('invoiceId')?.trim() ?? '';
  const isCreateOpen = canCreate && (Boolean(urlInvoiceId) || manualCreateOpen);
  const effectiveBranchId = activeBranchId ?? branchIds[0] ?? '';
  const showBranchFilter = branchScope === 'ALL';

  const handleSelectInvoice = (invoiceId: string) => {
    const nextParams = new URLSearchParams(searchParams);
    nextParams.set('invoiceId', invoiceId);
    setSearchParams(nextParams, { replace: true });
    setManualCreateOpen(true);
  };

  const handleClearInvoice = () => {
    if (urlInvoiceId) {
      navigate(returnsPath, { replace: true });
    }
    setManualCreateOpen(true);
  };

  const handleCloseCreate = () => {
    setManualCreateOpen(false);
    if (urlInvoiceId) {
      navigate(returnsPath, { replace: true });
    }
  };

  if (!canRead) {
    return (
      <div className="flex flex-col gap-6">
        <PageHeading
          eyebrow="Operations · Sales"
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
        eyebrow="Operations · Sales"
        title="Sales Returns"
        description="Process branch sales returns by product unit, assign stock dispositions, and settle or inspect cash refunds."
        status={
          runtime ? (
            <Badge variant={runtime === 'BranchLocal' ? 'success' : 'info'}>
              {runtime}
            </Badge>
          ) : undefined
        }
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
        showBranchFilter={showBranchFilter}
        effectiveBranchId={effectiveBranchId}
        buildReturnDetailPath={buildReturnDetailPath}
        buildInvoiceDetailPath={buildInvoiceDetailPath}
      />
    </div>
  );
}

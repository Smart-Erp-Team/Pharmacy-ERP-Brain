import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { useMemo, useState } from 'react';
import { ArrowLeft } from 'lucide-react';
import { Link, useLocation, useParams } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Skeleton } from '../../../components/ui/Skeleton';
import { useAuth } from '../../../hooks/useAuth';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { readDetailReturnContext } from '../../../lib/navigationState';
import { SalesPrintButton } from '../components/SalesPrintButton';
import { ThermalReceiptLayout } from '../components/ThermalReceiptLayout';
import { buildReturnThermalReceiptProps } from '../components/thermalReceiptBuilders';
import { humanizeEnumCode } from '../../../lib/formatters/enumLabels';
import {
  buildBranchLabelsMap,
  formatReturnBranch,
  getReturnStatusBadgeVariant,
} from '../components/returns/returnDisplay';
import {
  useHistoryBranchLabels,
  useSalesBranches,
} from '../hooks/useSalesBranches';
import { SalesReturnHeaderCard } from '../components/returns/SalesReturnHeaderCard';
import { SalesReturnLinesTable } from '../components/returns/SalesReturnLinesTable';
import { SalesReturnRefundsCard } from '../components/returns/SalesReturnRefundsCard';
import { SalesReturnStockMovementsCard } from '../components/returns/SalesReturnStockMovementsCard';
import { SettleRefundModal } from '../components/returns/SettleRefundModal';
import { useSalesInvoiceQuery } from '../hooks/useSalesInvoices';
import { useSalesReturnQuery } from '../hooks/useSalesReturns';
import { describeSalesReturnQueryError } from '../schemas/salesReturnErrorMapper';
import {
  buildSettleTargetFromDetail,
  canShowSettleRefundAction,
} from '../schemas/settleRefundSchema';

export interface SalesReturnDetailPageProps {
  returnsPath: string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesReturnDetailPage({
  returnsPath,
  buildInvoiceDetailPath,
}: SalesReturnDetailPageProps) {
  const { id } = useParams<{ id: string }>();
  const location = useLocation();
  const returnContext = readDetailReturnContext(location.state);
  const { organizationCode } = useAuth();
  const {
    branches,
    directoryReady,
    access: { runtime, scopes, canAccessBranch, canRead, writeBranchId },
  } = useSalesBranches();
  const [settlingId, setSettlingId] = useState<string | null>(null);
  const normalizedId = id?.trim() ?? '';
  const returnQuery = useSalesReturnQuery(normalizedId, { enabled: canRead });
  const showSkeleton = useDelayedLoading(returnQuery.isPending);
  const data = returnQuery.data;
  const detail =
    canRead && data && canAccessBranch(data.branch_id) ? data : undefined;
  const invoiceQuery = useSalesInvoiceQuery(detail?.invoice_id, {
    enabled: Boolean(detail?.invoice_id),
  });
  const local = runtime === 'BranchLocal';
  const isSameWriteBranch =
    !local || (Boolean(writeBranchId) && detail?.branch_id === writeBranchId);
  const hasRemainingRefundableBalance =
    !invoiceQuery.data ||
    Math.round(
      (invoiceQuery.data.paid_amount - invoiceQuery.data.refunded_amount) * 100
    ) /
      100 >
      0;
  const showSettleRefund =
    local &&
    !!detail &&
    canShowSettleRefundAction(detail.status, detail.refund_status, scopes);
  const canSettleHere =
    local && isSameWriteBranch && hasRemainingRefundableBalance;
  const settleOpen =
    settlingId === normalizedId && canSettleHere && showSettleRefund;
  const settleProps = {
    showSettleRefund,
    isBranchLocal: canSettleHere,
    onSettleRefund: () => {
      if (!canSettleHere) return;
      setSettlingId(normalizedId);
    },
  };

  const activeLabels = useMemo(
    () => buildBranchLabelsMap(branches),
    [branches]
  );
  const branchLabels = useHistoryBranchLabels(
    activeLabels,
    directoryReady,
    detail ? [detail] : undefined
  );
  const currency = invoiceQuery.data?.currency_code ?? 'EGP';
  const documentClass = detail && !returnQuery.isError ? 'sales-document' : '';
  const receiptProps =
    detail && !returnQuery.isError
      ? buildReturnThermalReceiptProps(
          detail,
          currency,
          organizationCode,
          formatReturnBranch(
            branchLabels.get(detail.branch_id),
            detail.branch_id
          )
        )
      : null;
  const backToPath = returnContext?.returnTo ?? returnsPath;
  const backLabel = returnContext?.returnLabel ?? 'Back to returns';
  const returnError =
    returnQuery.isError || !detail
      ? describeSalesReturnQueryError(returnQuery.error, {
          fallbackTitle: 'Could not load sales return',
          fallbackMessage: 'Unable to load sales return details.',
          resourceLabel: 'sales return records',
          notFoundTitle: 'Sales return not found',
        })
      : null;
  const currentReturnPath = normalizedId
    ? `${returnsPath}/${encodeURIComponent(normalizedId)}`
    : undefined;
  return (
    <div className={`flex flex-col gap-6 ${documentClass}`}>
      <div className="flex flex-col gap-6 print:hidden">
        <PageHeading
          eyebrow="Sales & POS"
          title={detail ? detail.return_no : 'Sales Return Detail'}
          copyLabel={detail ? 'return number' : undefined}
          description={
            canRead && normalizedId
              ? 'Posted return lines in base units, inventory ledger movements, and cash refund records.'
              : undefined
          }
          status={
            detail ? (
              <Badge variant={getReturnStatusBadgeVariant(detail.status)} dot>
                {humanizeEnumCode(detail.status)}
              </Badge>
            ) : undefined
          }
          actions={
            <div className="no-print flex flex-wrap items-center gap-2">
              {detail ? <SalesPrintButton documentName="Return" /> : null}
              <Link
                to={backToPath}
                className={buttonVariants({
                  variant: 'secondary',
                  className: 'no-print',
                })}
              >
                <ArrowLeft className="h-4 w-4" aria-hidden="true" />
                {backLabel}
              </Link>
            </div>
          }
        />
        {!canRead || (returnQuery.data && !detail) ? (
          <Alert variant="warning" title="Access restricted">
            You do not have permission to view this sales return.
          </Alert>
        ) : !normalizedId ? (
          <Alert variant="danger" title="Missing sales return ID">
            No sales return identifier was provided in the route.
          </Alert>
        ) : returnQuery.isPending ? (
          showSkeleton ? (
            <div
              role="status"
              aria-busy="true"
              aria-label="Loading sales return detail"
              className="flex flex-col gap-4"
            >
              <Skeleton className="h-32 w-full" />
              <Skeleton className="h-40 w-full" />
              <Skeleton className="h-32 w-full" />
            </div>
          ) : (
            <div aria-busy="true" className="min-h-[320px]" />
          )
        ) : returnQuery.isError || !detail ? (
          <ErrorAlert
            title={returnError?.title ?? 'Could not load sales return'}
            error={returnError}
            onRetry={
              returnError?.isRetryable
                ? () => void returnQuery.refetch()
                : undefined
            }
          />
        ) : (
          <>
            <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
              <div className="flex min-w-0 flex-col gap-6">
                <SalesReturnLinesTable
                  lines={detail.lines}
                  currencyCode={invoiceQuery.data?.currency_code}
                />
                <SalesReturnRefundsCard
                  refundStatus={detail.refund_status}
                  refunds={detail.refunds}
                  currencyCode={invoiceQuery.data?.currency_code}
                />
                <details className="border-border bg-surface rounded-lg border">
                  <summary className="text-body text-text-secondary cursor-pointer px-4 py-3 font-semibold">
                    Stock movement details
                  </summary>
                  <div className="border-border border-t p-2">
                    <SalesReturnStockMovementsCard
                      movements={detail.stock_movements}
                    />
                  </div>
                </details>
              </div>
              <aside className="xl:sticky xl:top-[84px]">
                <SalesReturnHeaderCard
                  detail={detail}
                  currencyCode={invoiceQuery.data?.currency_code}
                  currentReturnPath={currentReturnPath}
                  buildInvoiceDetailPath={buildInvoiceDetailPath}
                  {...settleProps}
                />
              </aside>
            </div>
            {settleOpen && (
              <SettleRefundModal
                open
                target={buildSettleTargetFromDetail(
                  detail,
                  invoiceQuery.data?.currency_code
                )}
                onClose={() => setSettlingId(null)}
              />
            )}
          </>
        )}
      </div>
      {receiptProps ? <ThermalReceiptLayout {...receiptProps} /> : null}
    </div>
  );
}

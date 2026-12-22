import { useMemo } from 'react';
import { SalesPrintButton } from '../SalesPrintButton';
import {
  useHistoryBranchLabels,
  useSalesBranches,
} from '../../hooks/useSalesBranches';
import { Link } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { Card, CardHeader } from '../../../../components/ui/Card';
import type { NormalizedSalesReturnDetail } from '../../../../types/api';
import { SETTLE_REFUND_CLOUD_TOOLTIP } from '../../schemas/settleRefundSchema';
import {
  buildBranchLabelsMap,
  formatReturnInvoiceLabel,
  formatReturnBranch,
  formatCurrencyAmount,
  formatDateTime,
  getRefundStatusBadgeVariant,
  getReturnStatusBadgeVariant,
} from './returnDisplay';

export interface SalesReturnHeaderCardProps {
  detail: NormalizedSalesReturnDetail;
  currencyCode?: string;
  buildInvoiceDetailPath: (id: string) => string;
  showSettleRefund?: boolean;
  isBranchLocal?: boolean;
  onSettleRefund?: () => void;
}

export function SalesReturnHeaderCard({
  detail,
  currencyCode,
  buildInvoiceDetailPath,
  showSettleRefund = false,
  isBranchLocal = false,
  onSettleRefund,
}: SalesReturnHeaderCardProps) {
  const { branches, directoryReady } = useSalesBranches();
  const activeLabels = useMemo(
    () => buildBranchLabelsMap(branches),
    [branches]
  );
  const labels = useHistoryBranchLabels(activeLabels, directoryReady, [detail]);
  const invoiceLabel = formatReturnInvoiceLabel(detail);
  const receiverDisplay =
    detail.received_by_employee_name?.trim() ||
    `Employee ${detail.received_by_employee_id.slice(0, 8)}`;
  const approverDisplay =
    detail.approved_by_employee_name?.trim() ||
    (detail.approved_by_employee_id
      ? `Employee ${detail.approved_by_employee_id.slice(0, 8)}`
      : 'Not specified');

  return (
    <Card>
      <CardHeader
        title="Return summary"
        description={`Return ${detail.return_no} linked to original invoice ${invoiceLabel}.`}
        action={
          <div className="flex flex-wrap items-center gap-2">
            <Badge variant={getReturnStatusBadgeVariant(detail.status)} dot>
              {detail.status}
            </Badge>
            <Badge variant={getRefundStatusBadgeVariant(detail.refund_status)}>
              {detail.refund_status}
            </Badge>
            <SalesPrintButton documentName="Return" />
            {showSettleRefund ? (
              <span
                className="inline-flex"
                title={isBranchLocal ? undefined : SETTLE_REFUND_CLOUD_TOOLTIP}
              >
                <Button
                  variant="primary"
                  disabled={!isBranchLocal}
                  aria-description={
                    isBranchLocal ? undefined : SETTLE_REFUND_CLOUD_TOOLTIP
                  }
                  onClick={onSettleRefund}
                >
                  Settle Cash Refund
                </Button>
              </span>
            ) : null}
          </div>
        }
      />
      <dl className="flex flex-col gap-3 p-4 text-sm">
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Original Invoice</dt>
          <dd className="font-semibold">
            <Link
              title={detail.invoice_id}
              to={buildInvoiceDetailPath(detail.invoice_id)}
              className="text-primary hover:underline"
            >
              {invoiceLabel}
            </Link>
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Reason Code</dt>
          <dd className="text-text text-right font-semibold">
            {detail.reason_code}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Received At</dt>
          <dd className="text-text text-right tabular-nums">
            {formatDateTime(detail.received_at)}
          </dd>
        </div>
        <div className="border-border flex items-center justify-between gap-3 border-t pt-3">
          <dt className="text-text font-semibold">Total Refund Amount</dt>
          <dd className="text-title text-text font-bold tabular-nums">
            {formatCurrencyAmount(detail.refund_amount, currencyCode ?? 'EGP')}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Received By</dt>
          <dd className="text-text text-right">{receiverDisplay}</dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Approved By</dt>
          <dd className="text-text text-right">{approverDisplay}</dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Branch</dt>
          <dd className="text-body-sm text-text-secondary text-right font-sans">
            {formatReturnBranch(labels.get(detail.branch_id), detail.branch_id)}
          </dd>
        </div>
      </dl>
    </Card>
  );
}

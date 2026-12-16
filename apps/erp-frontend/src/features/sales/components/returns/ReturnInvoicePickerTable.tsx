import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import type { NormalizedSalesInvoiceSummary } from '../../../../types/api';
import { ReturnInvoicePickerRow } from './ReturnInvoicePickerRow';

export interface ReturnInvoicePickerTableProps {
  invoices: readonly NormalizedSalesInvoiceSummary[];
  isUpdating: boolean;
  fromDate: string;
  disabled: boolean;
  buildInvoiceDetailPath: (id: string) => string;
  onSelectInvoice: (invoiceId: string) => void;
}

export function ReturnInvoicePickerTable({
  invoices,
  isUpdating,
  fromDate,
  disabled,
  buildInvoiceDetailPath,
  onSelectInvoice,
}: ReturnInvoicePickerTableProps) {
  return (
    <UpdatingSurface isUpdating={isUpdating}>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>Invoice No</TableHead>
            <TableHead>Issued At</TableHead>
            <TableHead>Payment Status</TableHead>
            <TableHead numeric>Grand Total</TableHead>
            <TableHead numeric>Refunded</TableHead>
            <TableHead numeric>Action</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {invoices.map((invoice) => (
            <ReturnInvoicePickerRow
              key={invoice.invoice_id}
              invoice={invoice}
              fromDate={fromDate}
              disabled={disabled}
              buildInvoiceDetailPath={buildInvoiceDetailPath}
              onSelectInvoice={onSelectInvoice}
            />
          ))}
        </TableBody>
      </Table>
    </UpdatingSurface>
  );
}

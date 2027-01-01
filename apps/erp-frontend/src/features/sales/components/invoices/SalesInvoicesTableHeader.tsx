import {
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import {
  INVOICE_BASE_COLUMNS,
  INVOICE_COLUMNS_WITH_ACTIONS,
} from './salesInvoiceColumns';

export function buildSalesInvoicesTableHeader(showActions: boolean) {
  const cols = showActions
    ? INVOICE_COLUMNS_WITH_ACTIONS
    : INVOICE_BASE_COLUMNS;
  return (
    <TableHeader>
      <TableRow>
        {cols.map((col) => (
          <TableHead
            alignRight={col.label === 'Actions'}
            key={col.label}
            numeric={col.numeric}
          >
            {col.label}
          </TableHead>
        ))}
      </TableRow>
    </TableHeader>
  );
}

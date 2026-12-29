import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import { NUMERIC_LINE_HEADERS } from '../hooks/useLedgerHistoryState';

export interface LedgerTxnLineRowModel {
  readonly id: string;
  readonly product: string;
  readonly location: string;
  readonly batch: string;
  readonly entered: string;
  readonly conversion: string;
  readonly delta: string;
  readonly deltaValue: number;
  readonly cost: string;
}

export interface LedgerTxnLinesTableProps {
  readonly rows: readonly LedgerTxnLineRowModel[];
}

export function LedgerTxnLinesTable({ rows }: LedgerTxnLinesTableProps) {
  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead>Product</TableHead>
          <TableHead>Location</TableHead>
          <TableHead>Batch</TableHead>
          {NUMERIC_LINE_HEADERS.map((h) => (
            <TableHead key={h} numeric>
              {h}
            </TableHead>
          ))}
        </TableRow>
      </TableHeader>
      <TableBody>
        {rows.map((row) => (
          <TableRow key={row.id}>
            <TableCell className="max-w-[220px] truncate" title={row.product}>
              {row.product}
            </TableCell>
            <TableCell className="max-w-[180px] truncate" title={row.location}>
              {row.location}
            </TableCell>
            <TableCell className="font-mono">{row.batch}</TableCell>
            <TableCell numeric className="tabular-nums">
              {row.entered}
            </TableCell>
            <TableCell numeric className="tabular-nums">
              {row.conversion}
            </TableCell>
            <TableCell
              numeric
              className={`font-semibold tabular-nums ${
                row.deltaValue > 0
                  ? 'text-success'
                  : row.deltaValue < 0
                    ? 'text-danger'
                    : 'text-text'
              }`}
            >
              {row.delta}
            </TableCell>
            <TableCell numeric className="tabular-nums">
              {row.cost}
            </TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}

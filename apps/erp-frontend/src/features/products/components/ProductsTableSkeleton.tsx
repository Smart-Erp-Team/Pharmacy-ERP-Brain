import { Skeleton } from '../../../components/ui/Skeleton';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';

interface ProductsTableColumn {
  readonly label: string;
  readonly numeric: boolean;
  readonly alignRight?: boolean;
  readonly skeleton: string;
}

const PRODUCTS_TABLE_COLUMNS: readonly ProductsTableColumn[] = [
  { label: 'Product', numeric: false, skeleton: 'h-4 w-40' },
  { label: 'SKU / Barcode', numeric: false, skeleton: 'h-4 w-28' },
  { label: 'Category', numeric: false, skeleton: 'h-4 w-24' },
  { label: 'Tax', numeric: true, skeleton: 'ml-auto h-4 w-12' },
  { label: 'Base Unit', numeric: false, skeleton: 'h-4 w-16' },
  { label: 'Sale Price', numeric: true, skeleton: 'ml-auto h-4 w-20' },
  { label: 'Status', numeric: false, skeleton: 'h-5 w-20' },
  {
    label: 'Actions',
    numeric: false,
    alignRight: true,
    skeleton: 'ml-auto h-8 w-28',
  },
];

function getVisibleColumns(
  canWriteCatalog: boolean
): readonly ProductsTableColumn[] {
  return canWriteCatalog
    ? PRODUCTS_TABLE_COLUMNS
    : PRODUCTS_TABLE_COLUMNS.filter((c) => c.label !== 'Actions');
}

export function ProductsTableHeaderRow({
  canWriteCatalog,
}: {
  readonly canWriteCatalog: boolean;
}) {
  const columns = getVisibleColumns(canWriteCatalog);
  return (
    <TableHeader>
      <TableRow>
        {columns.map((c) => (
          <TableHead
            key={c.label}
            numeric={c.numeric}
            alignRight={c.alignRight}
          >
            {c.label}
          </TableHead>
        ))}
      </TableRow>
    </TableHeader>
  );
}

export function ProductsTableSkeleton({
  canWriteCatalog,
}: {
  readonly canWriteCatalog: boolean;
}) {
  const columns = getVisibleColumns(canWriteCatalog);
  return (
    <div role="status" aria-busy="true" aria-label="Loading products">
      <Table>
        <ProductsTableHeaderRow canWriteCatalog={canWriteCatalog} />
        <TableBody>
          {[0, 1, 2, 3].map((row) => (
            <TableRow key={row}>
              {columns.map((c) => (
                <TableCell key={c.label} numeric={c.numeric}>
                  <Skeleton className={c.skeleton} />
                </TableCell>
              ))}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </div>
  );
}

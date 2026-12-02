import type {
  FieldArrayWithId,
  FieldErrors,
  UseFormRegister,
} from 'react-hook-form';
import { EmptyState } from '../../../../components/ui/EmptyState';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import type {
  SalesOrderLineFormValues,
  SalesOrderLinesFormValues,
} from '../../schemas/salesOrderSchema';
import { PosCartLineRow } from './PosCartLineRow';

export interface PosCartLinesTableProps {
  fields: readonly FieldArrayWithId<SalesOrderLinesFormValues, 'lines', 'id'>[];
  watchedLines: readonly SalesOrderLineFormValues[];
  errors: FieldErrors<SalesOrderLinesFormValues>;
  externalLineErrors?: ReadonlyMap<number, string>;
  register: UseFormRegister<SalesOrderLinesFormValues>;
  currencyCode?: string;
  emptyTitle: string;
  emptyDescription: string;
  minLines?: number;
  onQuantityChange?: (line: SalesOrderLineFormValues, rawValue: string) => void;
  onRemoveLine: (index: number, line: SalesOrderLineFormValues) => void;
}

export function PosCartLinesTable({
  fields,
  watchedLines,
  errors,
  externalLineErrors,
  register,
  currencyCode = 'EGP',
  emptyTitle,
  emptyDescription,
  minLines = 0,
  onQuantityChange,
  onRemoveLine,
}: PosCartLinesTableProps) {
  if (fields.length === 0) {
    return <EmptyState title={emptyTitle} description={emptyDescription} />;
  }

  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead>Product</TableHead>
          <TableHead>Unit</TableHead>
          <TableHead numeric>Unit Price</TableHead>
          <TableHead numeric>Quantity</TableHead>
          <TableHead numeric>Est. Line Subtotal</TableHead>
          <TableHead numeric>Remove</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {fields.map((field, index) => {
          const currentLine = watchedLines[index] ?? field;
          return (
            <PosCartLineRow
              key={field.id}
              index={index}
              line={currentLine}
              currencyCode={currencyCode}
              register={register}
              qtyError={errors.lines?.[index]?.entered_qty}
              uomError={errors.lines?.[index]?.product_uom_id}
              productError={errors.lines?.[index]?.product_id}
              externalShortageError={externalLineErrors?.get(index)}
              disableRemove={fields.length <= minLines}
              onQuantityChange={
                onQuantityChange
                  ? (rawValue) => onQuantityChange(currentLine, rawValue)
                  : undefined
              }
              onRemove={() => onRemoveLine(index, currentLine)}
            />
          );
        })}
      </TableBody>
    </Table>
  );
}

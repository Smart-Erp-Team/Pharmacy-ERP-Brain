import { Trash2 } from 'lucide-react';
import type { FieldError, UseFormRegister } from 'react-hook-form';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { Input } from '../../../../components/ui/Input';
import { TableCell, TableRow } from '../../../../components/ui/Table';
import {
  formatCurrencyAmount,
  parsePositiveNumber,
  type SalesOrderLineFormValues,
  type SalesOrderLinesFormValues,
} from '../../schemas/salesOrderSchema';

export interface PosCartLineRowProps {
  index: number;
  line: SalesOrderLineFormValues;
  currencyCode?: string;
  register: UseFormRegister<SalesOrderLinesFormValues>;
  qtyError?: FieldError;
  uomError?: FieldError;
  productError?: FieldError;
  externalShortageError?: string;
  disableRemove?: boolean;
  onQuantityChange?: (rawValue: string) => void;
  onRemove: () => void;
}

export function PosCartLineRow({
  index,
  line,
  currencyCode,
  register,
  qtyError,
  uomError,
  productError,
  externalShortageError,
  disableRemove = false,
  onQuantityChange,
  onRemove,
}: PosCartLineRowProps) {
  const qtyRegistration = register(`lines.${index}.entered_qty`, {
    onChange: (event) => {
      if (onQuantityChange) {
        const target = event.target as HTMLInputElement;
        onQuantityChange(target.value);
      }
    },
  });

  const parsedQty = parsePositiveNumber(line.entered_qty);
  const unitPrice = line.unit_price_preview ?? null;
  const linePreview =
    parsedQty !== null && unitPrice !== null
      ? Math.round((parsedQty * unitPrice + Number.EPSILON) * 100) / 100
      : null;

  const lineName = line.product_name || 'Product unavailable';

  return (
    <TableRow>
      <TableCell>
        <div className="flex flex-col gap-0.5">
          <span
            title={lineName}
            className="text-text block max-w-[240px] truncate font-semibold"
          >
            {lineName}
          </span>
          {line.product_sku ? (
            <span className="text-caption text-text-muted">
              SKU: {line.product_sku}
            </span>
          ) : null}
          {productError?.message ? (
            <span role="alert" className="text-caption text-danger font-medium">
              {productError.message}
            </span>
          ) : null}
          {externalShortageError ? (
            <div data-testid={`order-line-shortage-${index}`} className="mt-1">
              <Alert variant="danger" role="alert" className="py-1.5">
                <span className="text-caption text-danger font-medium">
                  {externalShortageError}
                </span>
              </Alert>
            </div>
          ) : null}
        </div>
      </TableCell>
      <TableCell>
        <div className="flex flex-col gap-0.5">
          <span>{line.uom_code ?? 'Unit'}</span>
          {uomError?.message ? (
            <span role="alert" className="text-caption text-danger font-medium">
              {uomError.message}
            </span>
          ) : null}
        </div>
      </TableCell>
      <TableCell numeric>
        {formatCurrencyAmount(unitPrice, currencyCode, 'unit')}
      </TableCell>
      <TableCell numeric>
        <div className="ml-auto w-28">
          <Input
            aria-label={`Quantity for ${lineName}`}
            type="number"
            inputMode="decimal"
            step="any"
            min="0.0001"
            error={qtyError?.message}
            className={`text-right tabular-nums ${externalShortageError && !qtyError ? 'border-danger' : ''}`.trim()}
            {...qtyRegistration}
          />
        </div>
      </TableCell>
      <TableCell numeric className="font-semibold">
        {formatCurrencyAmount(linePreview, currencyCode)}
      </TableCell>
      <TableCell numeric>
        <Button
          variant="ghost"
          size="icon"
          disabled={disableRemove}
          aria-label={`Remove ${lineName}`}
          title={`Remove ${lineName}`}
          onClick={onRemove}
        >
          <Trash2 className="text-danger h-4 w-4" aria-hidden="true" />
        </Button>
      </TableCell>
    </TableRow>
  );
}

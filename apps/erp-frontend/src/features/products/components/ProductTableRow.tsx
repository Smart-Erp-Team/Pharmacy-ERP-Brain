import { Pencil, PowerOff, RotateCcw } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { TableCell, TableRow } from '../../../components/ui/Table';
import type { Product } from '../../../types/api';
import {
  formatProductUnitPrice,
  taxRateDtoToPercentString,
} from '../schemas/productSchema';

export interface ProductTableRowProps {
  product: Product;
  categoryName: string;
  canWriteCatalog: boolean;
  isToggling: boolean;
  onView: (product: Product) => void;
  onEdit: (product: Product) => void;
  onToggleActive: (product: Product, nextActive: boolean) => void;
}

export function ProductTableRow(props: ProductTableRowProps) {
  const { product, categoryName, canWriteCatalog, isToggling } = props;
  const subtitle = [product.generic_name, product.brand_name]
    .filter((value): value is string => Boolean(value && value.trim()))
    .join(' · ');
  const barcodeText = product.barcode?.trim() ?? '';
  const baseUom =
    product.uoms.find((uom) => uom.is_base && uom.is_active) ??
    product.uoms.find((uom) => uom.is_base) ??
    product.uoms.find((uom) => uom.uom_code === product.base_uom_code);
  const basePrice = formatProductUnitPrice(baseUom?.sale_unit_price);
  const taxPercent = `${taxRateDtoToPercentString(product.tax_rate)}%`;
  const isUnavailableCategory = categoryName === 'Category unavailable';

  return (
    <TableRow>
      <TableCell className="max-w-[240px]">
        <div className="flex min-w-0 flex-col gap-0.5">
          <button
            type="button"
            title={product.name}
            onClick={() => props.onView(product)}
            className="text-primary focus-visible:ring-primary/40 max-w-full cursor-pointer truncate rounded-sm text-left font-semibold hover:underline focus-visible:ring-2 focus-visible:outline-none"
          >
            {product.name}
          </button>
          {subtitle ? (
            <span
              title={subtitle}
              className="text-body-sm text-text-muted truncate"
            >
              {subtitle}
            </span>
          ) : null}
        </div>
      </TableCell>
      <TableCell>
        <div className="flex flex-col gap-0.5">
          <span className="text-text font-mono font-semibold">
            {product.sku}
          </span>
          <span
            className={
              barcodeText
                ? 'text-body-sm text-text-muted font-mono'
                : 'text-body-sm text-text-muted italic'
            }
          >
            {barcodeText || 'Unavailable'}
          </span>
        </div>
      </TableCell>
      <TableCell
        title={categoryName}
        className={`max-w-[160px] truncate ${
          isUnavailableCategory
            ? 'text-text-muted italic'
            : 'text-text-secondary'
        }`}
      >
        {categoryName}
      </TableCell>
      <TableCell numeric className="text-text font-sans tabular-nums">
        {taxPercent}
      </TableCell>
      <TableCell>
        <div className="flex flex-col gap-0.5">
          <span className="text-text font-mono font-semibold">
            {product.base_uom_code}
          </span>
          {baseUom?.display_name ? (
            <span className="text-body-sm text-text-muted">
              {baseUom.display_name}
            </span>
          ) : null}
        </div>
      </TableCell>
      <TableCell numeric className="font-sans tabular-nums">
        {basePrice ? (
          <span className="text-text font-medium">{basePrice}</span>
        ) : (
          <span className="text-text-muted italic">Unavailable</span>
        )}
      </TableCell>
      <TableCell>
        <Badge variant={product.is_active ? 'success' : 'neutral'} dot>
          {product.is_active ? 'Active' : 'Inactive'}
        </Badge>
      </TableCell>
      {canWriteCatalog ? (
        <TableCell>
          <div className="flex items-center justify-end gap-1 whitespace-nowrap">
            <Button
              variant="ghost"
              size="xs"
              leadingIcon={
                <Pencil className="h-3.5 w-3.5" aria-hidden="true" />
              }
              onClick={() => props.onEdit(product)}
            >
              Edit
            </Button>
            <Button
              variant="ghost"
              size="xs"
              disabled={isToggling}
              className={
                product.is_active
                  ? 'text-danger! hover:bg-danger-soft! hover:text-danger!'
                  : 'text-primary! hover:bg-primary-soft! hover:text-primary!'
              }
              leadingIcon={
                product.is_active ? (
                  <PowerOff className="h-3.5 w-3.5" aria-hidden="true" />
                ) : (
                  <RotateCcw className="h-3.5 w-3.5" aria-hidden="true" />
                )
              }
              onClick={() => props.onToggleActive(product, !product.is_active)}
            >
              {product.is_active ? 'Deactivate' : 'Restore'}
            </Button>
          </div>
        </TableCell>
      ) : null}
    </TableRow>
  );
}

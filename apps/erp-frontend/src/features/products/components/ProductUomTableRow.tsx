import { formatConversionFactorDisplay } from '../schemas/catalogDecimalUtils';
import { formatProductUnitPrice } from '../schemas/productSchema';
import { Pencil } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { TableCell, TableRow } from '../../../components/ui/Table';
import { Toggle } from '../../../components/ui/Toggle';
import type { ProductUom } from '../../../types/api';

export interface ProductUomTableRowProps {
  uom: ProductUom;
  canWrite: boolean;
  isToggling: boolean;
  onToggleActive: (uom: ProductUom, next: boolean) => void;
  onEdit: (uom: ProductUom) => void;
}

export function ProductUomTableRow({
  uom,
  canWrite,
  isToggling,
  onToggleActive,
  onEdit,
}: ProductUomTableRowProps) {
  const price = formatProductUnitPrice(uom.sale_unit_price);

  return (
    <TableRow>
      <TableCell className="text-text font-mono font-semibold">
        {uom.uom_code}
      </TableCell>
      <TableCell className="font-medium">{uom.display_name}</TableCell>
      <TableCell>
        {uom.is_base ? (
          <Badge variant="info">Base unit</Badge>
        ) : (
          <span className="text-text-muted">—</span>
        )}
      </TableCell>
      <TableCell numeric className="font-sans tabular-nums">
        {formatConversionFactorDisplay(uom.conversion_to_base)}
      </TableCell>
      <TableCell>
        <div className="flex flex-wrap items-center gap-1.5">
          {uom.is_sellable && <Badge variant="info">Sellable</Badge>}
          {uom.is_purchasable && <Badge variant="neutral">Purchasable</Badge>}
          {!uom.is_sellable && !uom.is_purchasable && (
            <Badge variant="neutral">Not sellable or purchasable</Badge>
          )}
        </div>
      </TableCell>
      <TableCell numeric className="font-sans tabular-nums">
        {price ?? (
          <span className="text-text-muted font-sans italic">Unavailable</span>
        )}
      </TableCell>
      <TableCell>
        <div className="flex items-center gap-3">
          <Badge variant={uom.is_active ? 'success' : 'neutral'} dot>
            {uom.is_active ? 'Active' : 'Inactive'}
          </Badge>
          <Toggle
            hideLabel
            size="sm"
            label={`Toggle status for ${uom.uom_code}`}
            checked={uom.is_active}
            disabled={uom.is_base || !canWrite || isToggling}
            onChange={(next) => onToggleActive(uom, next)}
          />
        </div>
      </TableCell>
      {canWrite && (
        <TableCell>
          <div className="flex items-center justify-end gap-1 whitespace-nowrap">
            <Button
              variant="ghost"
              size="xs"
              leadingIcon={
                <Pencil className="h-3.5 w-3.5" aria-hidden="true" />
              }
              onClick={() => onEdit(uom)}
            >
              Edit
            </Button>
          </div>
        </TableCell>
      )}
    </TableRow>
  );
}

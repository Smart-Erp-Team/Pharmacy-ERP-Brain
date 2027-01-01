import { Pencil } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { TableCell, TableRow } from '../../../components/ui/Table';
import { Toggle } from '../../../components/ui/Toggle';
import { getLocationTypeLabel } from '../../../lib/formatters/enumLabels';
import type { InventoryLocation } from '../../../types/api';
import { LOCATION_TYPE_BADGE_VARIANT } from '../hooks/useInventoryBranchSelector';

export interface LocationTableRowProps {
  location: InventoryLocation;
  canWrite: boolean;
  isToggling: boolean;
  onEdit: (location: InventoryLocation) => void;
  onToggleActive: (location: InventoryLocation, nextActive: boolean) => void;
}

export function LocationTableRow({
  location,
  canWrite,
  isToggling,
  onEdit,
  onToggleActive,
}: LocationTableRowProps) {
  return (
    <TableRow>
      <TableCell className="font-mono font-semibold">
        {location.location_code}
      </TableCell>
      <TableCell className="font-medium">{location.name}</TableCell>
      <TableCell>
        <Badge variant={LOCATION_TYPE_BADGE_VARIANT[location.location_type]}>
          {getLocationTypeLabel(location.location_type)}
        </Badge>
      </TableCell>
      <TableCell>
        <Badge variant={location.is_sellable ? 'info' : 'neutral'}>
          {location.is_sellable ? 'Sellable' : 'Non-sellable'}
        </Badge>
      </TableCell>
      <TableCell>
        <div className="flex items-center gap-3">
          <Badge variant={location.is_active ? 'success' : 'neutral'} dot>
            {location.is_active ? 'Active' : 'Inactive'}
          </Badge>
          {canWrite && (
            <Toggle
              hideLabel
              size="sm"
              label={`Toggle ${location.location_code} active`}
              checked={location.is_active}
              onChange={(checked) => onToggleActive(location, checked)}
              disabled={isToggling}
            />
          )}
        </div>
      </TableCell>
      {canWrite ? (
        <TableCell>
          <div className="flex items-center justify-end gap-1 whitespace-nowrap">
            <Button
              variant="ghost"
              size="xs"
              leadingIcon={
                <Pencil className="h-3.5 w-3.5" aria-hidden="true" />
              }
              onClick={() => onEdit(location)}
              disabled={isToggling}
            >
              Edit
            </Button>
          </div>
        </TableCell>
      ) : null}
    </TableRow>
  );
}

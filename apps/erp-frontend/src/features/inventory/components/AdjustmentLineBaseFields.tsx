import { Controller, type Control, type FieldErrors } from 'react-hook-form';
import { Select, type SelectOption } from '../../../components/ui/Select';
import type { Product } from '../../../features/products';
import type {
  InventoryAdjustmentFormValues,
  InventoryAdjustmentLineFormValues,
} from '../schemas/inventoryAdjustmentSchema';
import { AdjustmentProductPicker } from './AdjustmentProductPicker';

export interface AdjustmentLineBaseFieldsProps {
  readonly index: number;
  readonly productId: string;
  readonly selectedProduct: Product | undefined;
  readonly uomOptions: readonly SelectOption[];
  readonly locationOptions: readonly SelectOption[];
  readonly disabled: boolean;
  readonly control: Control<InventoryAdjustmentFormValues>;
  readonly lineErrors?: FieldErrors<InventoryAdjustmentLineFormValues>;
  readonly onProductChange: (product: Product | null) => void;
}

export function AdjustmentLineBaseFields({
  index,
  productId,
  selectedProduct,
  uomOptions,
  locationOptions,
  disabled,
  control,
  lineErrors,
  onProductChange,
}: AdjustmentLineBaseFieldsProps) {
  return (
    <div className="grid grid-cols-1 gap-3 md:grid-cols-2 lg:grid-cols-3">
      <AdjustmentProductPicker
        selectedProduct={selectedProduct}
        disabled={disabled}
        error={lineErrors?.product_id?.message}
        onSelectProduct={onProductChange}
      />
      <Controller
        name={`lines.${index}.product_uom_id`}
        control={control}
        render={({ field }) => (
          <Select
            required
            label="Unit"
            name={field.name}
            options={uomOptions}
            value={field.value}
            onBlur={field.onBlur}
            onChange={(event) => field.onChange(event.target.value)}
            disabled={disabled || !productId}
            error={lineErrors?.product_uom_id?.message}
          />
        )}
      />
      <Controller
        name={`lines.${index}.location_id`}
        control={control}
        render={({ field }) => (
          <Select
            required
            label="Shelf / Location"
            name={field.name}
            options={locationOptions}
            value={field.value}
            onBlur={field.onBlur}
            onChange={(event) => field.onChange(event.target.value)}
            disabled={disabled}
            error={lineErrors?.location_id?.message}
          />
        )}
      />
    </div>
  );
}

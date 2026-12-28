import { useState } from 'react';
import { ChevronDown } from 'lucide-react';
import {
  useWatch,
  type Control,
  type FieldErrors,
  type UseFormRegister,
} from 'react-hook-form';
import type { CreateProductFormValues } from '../schemas/productSchema';
import { formatUnitHierarchyPreview } from '../schemas/productUnitMath';
import { ProductSubUnitCodesSection } from './ProductSubUnitCodesSection';
import { ProductSubUnitOptionBlock } from './ProductSubUnitOptionBlock';

export interface ProductSubUnitsDrawerProps {
  disabled: boolean;
  register: UseFormRegister<CreateProductFormValues>;
  control: Control<CreateProductFormValues>;
  errors: FieldErrors<CreateProductFormValues>;
  onHasStripToggle: (next: boolean) => void;
  onHasTabletToggle: (next: boolean) => void;
  onSellableChange: (uomKey: 'strip_uom' | 'tablet_uom', next: boolean) => void;
}

export function ProductSubUnitsDrawer({
  disabled,
  register,
  control,
  errors,
  onHasStripToggle,
  onHasTabletToggle,
  onSellableChange,
}: ProductSubUnitsDrawerProps) {
  const [userExpanded, setUserExpanded] = useState(false);
  const mainName = useWatch({ control, name: 'main_uom.display_name' });
  const hasStrip = useWatch({ control, name: 'has_strip' });
  const stripsPerMain = useWatch({ control, name: 'strips_per_main' });
  const stripName = useWatch({ control, name: 'strip_uom.display_name' });
  const stripSellable = useWatch({ control, name: 'strip_uom.is_sellable' });
  const hasTablet = useWatch({ control, name: 'has_tablet' });
  const tabletsPerParent = useWatch({ control, name: 'tablets_per_parent' });
  const tabletName = useWatch({ control, name: 'tablet_uom.display_name' });
  const tabletSellable = useWatch({ control, name: 'tablet_uom.is_sellable' });

  const hasErrors = Boolean(
    errors.has_strip ||
    errors.strips_per_main ||
    errors.strip_uom ||
    errors.has_tablet ||
    errors.tablets_per_parent ||
    errors.tablet_uom
  );
  const isOpen = userExpanded || hasStrip || hasTablet || hasErrors;
  const mainLabel = mainName.trim() || 'Box';
  const stripLabel = stripName.trim() || 'Strip';
  const preview = formatUnitHierarchyPreview({
    mainName: mainLabel,
    hasStrip,
    stripsPerMain,
    stripName: stripLabel,
    hasTablet,
    tabletsPerParent,
    tabletName,
  });

  return (
    <div className="border-border bg-background/40 rounded-md border">
      <button
        type="button"
        aria-expanded={isOpen}
        onClick={() => setUserExpanded((prev) => !prev)}
        className="text-text hover:bg-background/70 focus-visible:ring-primary/40 flex w-full cursor-pointer items-center justify-between gap-2 rounded-md px-4 py-3 text-left font-semibold focus-visible:ring-2 focus-visible:outline-none"
      >
        <span className="text-card-title">Sell in Smaller Units?</span>
        <span className="text-body-sm text-text-muted flex items-center gap-1.5 font-normal">
          {hasStrip || hasTablet ? preview : 'Strip / Tablet'}
          <ChevronDown
            className={`h-4 w-4 transition-transform ${isOpen ? 'rotate-180' : ''}`}
            aria-hidden="true"
          />
        </span>
      </button>
      {isOpen ? (
        <div className="border-border flex flex-col gap-4 border-t px-4 py-3">
          <ProductSubUnitOptionBlock
            checkboxLabel="Also sell by Strip"
            checked={hasStrip}
            disabled={disabled}
            onToggleChecked={onHasStripToggle}
            countLabel={`Strips in 1 ${mainLabel}`}
            countPlaceholder="2"
            countError={errors.strips_per_main?.message}
            countRegistration={register('strips_per_main')}
            priceLabel="Strip Price (EGP)"
            priceError={errors.strip_uom?.sale_unit_price?.message}
            priceRegistration={register('strip_uom.sale_unit_price')}
            sellableLabel="Sold at POS (Strip)"
            sellableError={errors.strip_uom?.is_sellable?.message}
            isSellable={stripSellable}
            onToggleSellable={(next) => onSellableChange('strip_uom', next)}
          />
          <ProductSubUnitOptionBlock
            checkboxLabel="Also sell by Tablet / Piece"
            checked={hasTablet}
            disabled={disabled}
            onToggleChecked={onHasTabletToggle}
            countLabel={`Tablets in 1 ${hasStrip ? stripLabel : mainLabel}`}
            countPlaceholder="10"
            countError={errors.tablets_per_parent?.message}
            countRegistration={register('tablets_per_parent')}
            priceLabel="Tablet Price (EGP)"
            priceError={errors.tablet_uom?.sale_unit_price?.message}
            priceRegistration={register('tablet_uom.sale_unit_price')}
            sellableLabel="Sold at POS (Tablet)"
            sellableError={errors.tablet_uom?.is_sellable?.message}
            isSellable={tabletSellable}
            onToggleSellable={(next) => onSellableChange('tablet_uom', next)}
          />
          {hasStrip || hasTablet ? (
            <>
              <p className="bg-primary-soft text-primary rounded-sm px-3 py-2 text-center font-medium">
                {preview}
              </p>
              <ProductSubUnitCodesSection
                disabled={disabled}
                hasStrip={hasStrip}
                hasTablet={hasTablet}
                register={register}
                errors={errors}
              />
            </>
          ) : null}
        </div>
      ) : null}
    </div>
  );
}

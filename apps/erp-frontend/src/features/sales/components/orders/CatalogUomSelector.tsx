import { useState, type FormEvent } from 'react';
import { Plus } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { Input } from '../../../../components/ui/Input';
import { Select } from '../../../../components/ui/Select';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import { useProductUomsQuery, type Product } from '../../../products';
import {
  filterSellableProductUoms,
  formatCurrencyAmount,
  parsePositiveNumber,
  type PickedCatalogLineInput,
} from '../../schemas/salesOrderSchema';

export interface CatalogUomSelectorProps {
  product: Product;
  currencyCode?: string;
  onAddLine: (line: PickedCatalogLineInput) => void;
  onCancelSelection: () => void;
}

export function CatalogUomSelector({
  product,
  currencyCode,
  onAddLine,
  onCancelSelection,
}: CatalogUomSelectorProps) {
  const uomsQuery = useProductUomsQuery(product.product_id, {
    include_inactive: false,
  });
  const showSkeleton = useDelayedLoading(uomsQuery.isPending);
  const sellableUoms = filterSellableProductUoms(uomsQuery.data ?? []);
  const [selectedUomId, setSelectedUomId] = useState<string>('');
  const [quantityInput, setQuantityInput] = useState<string>('1');
  const [qtyError, setQtyError] = useState<string | null>(null);

  const effectiveUomId = sellableUoms.some(
    (u) => u.product_uom_id === selectedUomId
  )
    ? selectedUomId
    : (sellableUoms[0]?.product_uom_id ?? '');

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const qty = parsePositiveNumber(quantityInput);
    if (qty === null) {
      setQtyError('Quantity must be a valid number greater than 0');
      return;
    }
    const chosen = sellableUoms.find(
      (uom) => uom.product_uom_id === effectiveUomId
    );
    if (!chosen) return;
    setQtyError(null);
    onAddLine({
      productId: product.product_id,
      productUomId: chosen.product_uom_id,
      productName: product.name,
      sku: product.sku,
      uomCode: chosen.uom_code,
      quantity: qty,
      unitPrice: chosen.sale_unit_price,
      taxRate: product.tax_rate,
    });
    setQuantityInput('1');
  };

  if (uomsQuery.isPending) {
    return showSkeleton ? (
      <div role="status" aria-busy="true" aria-label="Loading product units">
        <Skeleton className="h-9 w-full" />
      </div>
    ) : (
      <div aria-busy="true" className="min-h-14" />
    );
  }

  if (uomsQuery.isError) {
    return (
      <Alert variant="danger" title="Unable to load product units">
        <div className="flex items-center gap-2">
          <span>Could not retrieve sellable units for {product.name}.</span>
          <Button variant="secondary" onClick={() => void uomsQuery.refetch()}>
            Retry
          </Button>
        </div>
      </Alert>
    );
  }

  if (sellableUoms.length === 0) {
    return (
      <Alert variant="warning" title="No sellable units available">
        {product.name} has no active sellable unit with a configured sale price.
      </Alert>
    );
  }

  const uomOptions = sellableUoms.map((uom) => ({
    value: uom.product_uom_id,
    label: `${uom.display_name} (${uom.uom_code}) — ${formatCurrencyAmount(uom.sale_unit_price, currencyCode, 'unit')}`,
  }));

  return (
    <form
      onSubmit={handleSubmit}
      className="bg-background border-border flex flex-wrap items-end gap-3 rounded-md border p-3"
    >
      <div className="min-w-[220px] flex-1">
        <Select
          label={`Sellable unit for ${product.name}`}
          value={effectiveUomId}
          options={uomOptions}
          onChange={(event) => setSelectedUomId(event.target.value)}
        />
      </div>
      <div className="w-28">
        <Input
          label="Quantity"
          type="number"
          step="any"
          min="0.0001"
          value={quantityInput}
          error={qtyError ?? undefined}
          onChange={(event) => {
            setQuantityInput(event.target.value);
            if (qtyError) setQtyError(null);
          }}
        />
      </div>
      <Button
        type="submit"
        leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
      >
        Add line
      </Button>
      <Button variant="ghost" onClick={onCancelSelection}>
        Cancel
      </Button>
    </form>
  );
}

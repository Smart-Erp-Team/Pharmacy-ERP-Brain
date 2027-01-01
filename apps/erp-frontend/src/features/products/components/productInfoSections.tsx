import type { ReactNode } from 'react';
import { Badge } from '../../../components/ui/Badge';
import {
  formatLocalTimestamp,
  formatUtcTimestamp,
} from '../../../lib/dateUtils';
import type { Product, ProductCategory } from '../../../types/api';
import {
  formatProductUnitPrice,
  taxRateDtoToPercentString,
} from '../schemas/productSchema';

export interface ProductInfoSection {
  readonly title: string;
  readonly items: readonly {
    readonly label: string;
    readonly value: ReactNode;
  }[];
}

function renderOptionalValue(
  value: string | null | undefined,
  variant: 'plain' | 'mono' | 'numeric' = 'plain',
  title?: string
): ReactNode {
  const trimmed = value?.trim() ?? '';
  if (!trimmed) {
    return <span className="text-text-muted italic">Unavailable</span>;
  }
  const className =
    variant === 'mono'
      ? 'text-text font-mono break-all'
      : variant === 'numeric'
        ? 'text-text font-sans tabular-nums'
        : 'text-text';
  return (
    <span className={className} title={title}>
      {trimmed}
    </span>
  );
}

export function buildProductInfoSections(
  product: Product,
  categories: readonly ProductCategory[],
  isCategoriesLoading: boolean
): readonly ProductInfoSection[] {
  const category = categories.find(
    (c) => c.category_id === product.category_id
  );
  const baseUom =
    product.uoms.find((u) => u.is_base && u.is_active) ??
    product.uoms.find((u) => u.is_base) ??
    product.uoms.find((u) => u.uom_code === product.base_uom_code);
  const basePrice = formatProductUnitPrice(baseUom?.sale_unit_price);
  const taxPercent = taxRateDtoToPercentString(product.tax_rate);
  const createdAt = formatLocalTimestamp(product.created_at, '');
  const createdAtUtc = formatUtcTimestamp(product.created_at, '') || undefined;
  const updatedAt = formatLocalTimestamp(product.updated_at, '');
  const updatedAtUtc = formatUtcTimestamp(product.updated_at, '') || undefined;

  return [
    {
      title: 'Catalog Identity',
      items: [
        {
          label: 'SKU',
          value: (
            <span className="text-text font-mono tabular-nums">
              {product.sku}
            </span>
          ),
        },
        {
          label: 'Barcode',
          value: renderOptionalValue(product.barcode, 'mono'),
        },
        {
          label: 'Category',
          value: category ? (
            <span className="text-text">{category.name}</span>
          ) : (
            <span className="text-text-muted italic">
              {isCategoriesLoading
                ? 'Loading category...'
                : 'Category unavailable'}
            </span>
          ),
        },
        {
          label: 'Generic name',
          value: renderOptionalValue(product.generic_name),
        },
        {
          label: 'Brand name',
          value: renderOptionalValue(product.brand_name),
        },
      ],
    },
    {
      title: 'Pricing & Tax',
      items: [
        {
          label: 'Base unit',
          value: (
            <span className="text-text font-mono">{product.base_uom_code}</span>
          ),
        },
        {
          label: 'Base price',
          value: renderOptionalValue(basePrice, 'numeric'),
        },
        {
          label: 'Tax rate',
          value: <span className="text-text tabular-nums">{taxPercent}%</span>,
        },
      ],
    },
    {
      title: 'Inventory Policy & Audit',
      items: [
        {
          label: 'Lot tracking',
          value: (
            <Badge variant={product.lot_tracking_required ? 'info' : 'neutral'}>
              {product.lot_tracking_required ? 'Required' : 'Not required'}
            </Badge>
          ),
        },
        {
          label: 'Expiry alert days',
          value: (
            <span className="text-text tabular-nums">
              {product.expiry_alert_days} days
            </span>
          ),
        },
        {
          label: 'Created at',
          value: renderOptionalValue(createdAt, 'numeric', createdAtUtc),
        },
        {
          label: 'Updated at',
          value: renderOptionalValue(updatedAt, 'numeric', updatedAtUtc),
        },
      ],
    },
  ];
}

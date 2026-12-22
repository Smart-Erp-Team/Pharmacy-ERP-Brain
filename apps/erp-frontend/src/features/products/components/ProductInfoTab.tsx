import { formatUtcTimestamp } from '../../../lib/dateUtils';
import { Badge } from '../../../components/ui/Badge';
import { Card, CardHeader } from '../../../components/ui/Card';
import type { Product, ProductCategory } from '../../../types/api';
import {
  formatProductUnitPrice,
  taxRateDtoToPercentString,
} from '../schemas/productSchema';

export interface ProductInfoTabProps {
  product: Product;
  categories: readonly ProductCategory[];
  isCategoriesLoading?: boolean;
}

function formatTimestamp(value: string | undefined): string | null {
  const formatted = formatUtcTimestamp(value, '');
  return formatted || null;
}

function renderOptionalText(
  value: string | null | undefined,
  variant: 'plain' | 'mono' | 'numeric' = 'plain'
) {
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
  return <span className={className}>{trimmed}</span>;
}

export function ProductInfoTab({
  product,
  categories,
  isCategoriesLoading = false,
}: ProductInfoTabProps) {
  const category = categories.find(
    (item) => item.category_id === product.category_id
  );
  const baseUom =
    product.uoms.find((u) => u.is_base && u.is_active) ??
    product.uoms.find((u) => u.is_base) ??
    product.uoms.find((u) => u.uom_code === product.base_uom_code);
  const basePrice = formatProductUnitPrice(baseUom?.sale_unit_price);
  const taxPercent = taxRateDtoToPercentString(product.tax_rate);
  const createdAt = formatTimestamp(product.created_at);
  const updatedAt = formatTimestamp(product.updated_at);

  const sections = [
    {
      title: 'Catalog Identity',
      items: [
        {
          label: 'SKU',
          value: <span className="text-text font-mono">{product.sku}</span>,
        },
        {
          label: 'Barcode',
          value: renderOptionalText(product.barcode, 'mono'),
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
          value: renderOptionalText(product.generic_name),
        },
        { label: 'Brand name', value: renderOptionalText(product.brand_name) },
      ],
    },
    {
      title: 'Pricing & Tax',
      items: [
        {
          label: 'Base UOM',
          value: (
            <span className="text-text font-mono">{product.base_uom_code}</span>
          ),
        },
        {
          label: 'Base price',
          value: renderOptionalText(basePrice, 'numeric'),
        },
        {
          label: 'Tax rate',
          value: (
            <span className="text-text inline-flex items-baseline gap-1.5 font-sans tabular-nums">
              <span>{taxPercent}%</span>
              <span className="text-body-sm text-text-muted">
                ({product.tax_rate})
              </span>
            </span>
          ),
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
            <span className="text-text font-sans tabular-nums">
              {product.expiry_alert_days} days
            </span>
          ),
        },
        {
          label: 'Created at',
          value: renderOptionalText(createdAt, 'numeric'),
        },
        {
          label: 'Updated at',
          value: renderOptionalText(updatedAt, 'numeric'),
        },
      ],
    },
  ];

  return (
    <Card>
      <CardHeader
        title="Product Information"
        description="Authoritative catalog attributes, tax configuration, and tracking policy."
      />
      <div className="divide-border flex flex-col divide-y">
        {sections.map((section) => (
          <section key={section.title} className="p-4">
            <h3 className="text-caption text-text-secondary mb-3 font-semibold tracking-wide uppercase">
              {section.title}
            </h3>
            <dl className="grid grid-cols-1 gap-4 md:grid-cols-3">
              {section.items.map((item) => (
                <div key={item.label} className="flex flex-col gap-1">
                  <dt className="text-caption text-text-muted font-semibold tracking-wide uppercase">
                    {item.label}
                  </dt>
                  <dd className="text-body font-medium">{item.value}</dd>
                </div>
              ))}
            </dl>
          </section>
        ))}
      </div>
    </Card>
  );
}

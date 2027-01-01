import { Card, CardHeader } from '../../../components/ui/Card';
import type { Product, ProductCategory } from '../../../types/api';
import { buildProductInfoSections } from './productInfoSections';

export interface ProductInfoTabProps {
  product: Product;
  categories: readonly ProductCategory[];
  isCategoriesLoading?: boolean;
}

export function ProductInfoTab({
  product,
  categories,
  isCategoriesLoading = false,
}: ProductInfoTabProps) {
  const sections = buildProductInfoSections(
    product,
    categories,
    isCategoriesLoading
  );

  return (
    <Card>
      <CardHeader
        title="Product Information"
        description="Medicine details, tax rate, and batch tracking settings."
      />
      <div className="divide-border flex flex-col divide-y">
        {sections.map((section) => (
          <section key={section.title} className="p-5">
            <h3 className="text-micro text-text-muted mb-3.5 font-semibold tracking-wider uppercase">
              {section.title}
            </h3>
            <dl className="grid grid-cols-1 gap-x-6 gap-y-4 md:grid-cols-3">
              {section.items.map((item) => (
                <div key={item.label} className="flex flex-col gap-1">
                  <dt className="text-caption text-text-secondary font-medium">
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

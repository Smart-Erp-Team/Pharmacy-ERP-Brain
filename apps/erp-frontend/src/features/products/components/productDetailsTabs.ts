export type ProductDetailsTabSlug = 'info' | 'uoms' | 'reorder' | 'forecast';

export const PRODUCT_DETAILS_TABS = {
  INFO: 'Product Information',
  UOMS: 'Units & Pricing',
  REORDER: 'Reorder Levels',
  FORECAST: 'Demand Forecast',
} as const;

const SLUG_TO_LABEL: Readonly<Record<ProductDetailsTabSlug, string>> = {
  info: PRODUCT_DETAILS_TABS.INFO,
  uoms: PRODUCT_DETAILS_TABS.UOMS,
  reorder: PRODUCT_DETAILS_TABS.REORDER,
  forecast: PRODUCT_DETAILS_TABS.FORECAST,
};

export function resolveProductDetailsTabLabel(
  slug: ProductDetailsTabSlug | null | undefined
): string {
  return slug ? SLUG_TO_LABEL[slug] : PRODUCT_DETAILS_TABS.INFO;
}

export function buildProductDetailsTabs(options: {
  readonly canReadReorder: boolean;
  readonly canReadForecast: boolean;
}): string[] {
  return [
    PRODUCT_DETAILS_TABS.INFO,
    PRODUCT_DETAILS_TABS.UOMS,
    ...(options.canReadReorder ? [PRODUCT_DETAILS_TABS.REORDER] : []),
    ...(options.canReadForecast ? [PRODUCT_DETAILS_TABS.FORECAST] : []),
  ];
}

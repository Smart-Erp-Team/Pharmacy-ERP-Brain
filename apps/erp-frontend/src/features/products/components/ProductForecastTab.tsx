import { ForecastChart } from '../../../components/ai/ForecastChart';
import type { Product } from '../../../types/api';

export interface ProductForecastTabProps {
  product: Product;
}

export function ProductForecastTab({ product }: ProductForecastTabProps) {
  return (
    <ForecastChart
      title="AI Demand Forecast"
      description={`Demand telemetry and seasonal indicators for ${product.name} (${product.base_uom_code}).`}
      unitLabel={product.base_uom_code}
      unavailable
      unavailableReason="Awaiting Brain telemetry — forecast series and seasonal indicators (flu/Ramadan) remain Unavailable until connected."
      data={null}
    />
  );
}

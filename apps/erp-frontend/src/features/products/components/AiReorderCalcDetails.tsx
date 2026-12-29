import { useState } from 'react';
import { ChevronDown, ChevronUp } from 'lucide-react';
import type { BrainReorderRuleCalculation } from '../../../lib/api/brainSchemas';
import { formatNumericDisplay } from '../../../lib/formatCurrencyAmount';
import { formatReorderBaseDisplay } from '../../../lib/formatters/reorderUnitMath';
import type { Product } from '../../../types/api';

export interface AiReorderCalcDetailsProps {
  readonly calculation: BrainReorderRuleCalculation;
  readonly product: Product;
}

export function AiReorderCalcDetails({
  calculation,
  product,
}: AiReorderCalcDetailsProps) {
  const [expanded, setExpanded] = useState(false);

  return (
    <div>
      <button
        type="button"
        aria-expanded={expanded}
        onClick={() => setExpanded((prev) => !prev)}
        className="text-body-sm text-ai inline-flex items-center gap-1 font-medium hover:underline"
      >
        How was this calculated?
        {expanded ? (
          <ChevronUp className="h-3.5 w-3.5" aria-hidden="true" />
        ) : (
          <ChevronDown className="h-3.5 w-3.5" aria-hidden="true" />
        )}
      </button>
      {expanded ? (
        <dl className="text-body-sm text-text-secondary border-ai/20 mt-2 grid grid-cols-1 gap-x-4 gap-y-1 border-t pt-2 sm:grid-cols-2">
          <div>
            Expected sales:{' '}
            <strong className="text-text tabular-nums">
              {formatNumericDisplay(calculation.demand_per_day, {
                maxDecimals: 1,
              })}{' '}
              {product.base_uom_code}/day
            </strong>
          </div>
          <div>
            Supplier lead time:{' '}
            <strong className="text-text tabular-nums">
              {calculation.lead_time_days}{' '}
              {calculation.lead_time_days === 1 ? 'day' : 'days'}
            </strong>
          </div>
          <div>
            Safety buffer:{' '}
            <strong className="text-text tabular-nums">
              {formatReorderBaseDisplay(calculation.safety_stock, product)}
            </strong>
          </div>
          <div>
            Order cycle:{' '}
            <strong className="text-text tabular-nums">
              {calculation.order_cycle_days}{' '}
              {calculation.order_cycle_days === 1 ? 'day' : 'days'}
            </strong>
          </div>
        </dl>
      ) : null}
    </div>
  );
}

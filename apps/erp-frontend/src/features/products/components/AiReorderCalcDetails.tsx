import { useState } from 'react';
import { ChevronDown, ChevronUp } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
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
      <Button
        type="button"
        variant="ghost"
        size="xs"
        aria-expanded={expanded}
        onClick={() => setExpanded((prev) => !prev)}
        className="text-ai! hover:bg-ai-soft! hover:text-ai! -ml-2 font-medium"
      >
        How was this calculated?
        {expanded ? (
          <ChevronUp className="h-3.5 w-3.5" aria-hidden="true" />
        ) : (
          <ChevronDown className="h-3.5 w-3.5" aria-hidden="true" />
        )}
      </Button>
      {expanded ? (
        <dl className="text-body-sm text-text-secondary border-ai/20 mt-2 grid grid-cols-1 gap-x-4 gap-y-1 border-t pt-2 sm:grid-cols-2">
          <div>
            <dt className="inline">Expected sales: </dt>
            <dd className="text-text inline font-semibold tabular-nums">
              {formatNumericDisplay(calculation.demand_per_day, {
                maxDecimals: 1,
              })}{' '}
              {product.base_uom_code}/day
            </dd>
          </div>
          <div>
            <dt className="inline">Supplier lead time: </dt>
            <dd className="text-text inline font-semibold tabular-nums">
              {calculation.lead_time_days}{' '}
              {calculation.lead_time_days === 1 ? 'day' : 'days'}
            </dd>
          </div>
          <div>
            <dt className="inline">Safety buffer: </dt>
            <dd className="text-text inline font-semibold tabular-nums">
              {formatReorderBaseDisplay(calculation.safety_stock, product)}
            </dd>
          </div>
          <div>
            <dt className="inline">Order cycle: </dt>
            <dd className="text-text inline font-semibold tabular-nums">
              {calculation.order_cycle_days}{' '}
              {calculation.order_cycle_days === 1 ? 'day' : 'days'}
            </dd>
          </div>
        </dl>
      ) : null}
    </div>
  );
}

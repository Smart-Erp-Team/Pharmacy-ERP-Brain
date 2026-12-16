import { formatTaxRatePercent } from '../invoices/invoiceFormatters';
import { Alert } from '../../../../components/ui/Alert';
import {
  formatCurrencyAmount,
  type RepricingSummary,
} from '../../schemas/salesOrderSchema';

export interface OrderRepricingAlertProps {
  repricing: RepricingSummary;
}

export function OrderRepricingAlert({ repricing }: OrderRepricingAlertProps) {
  if (!repricing.hasChanges) {
    return null;
  }

  const { currencyCode, previousGrandTotal, updatedGrandTotal, lineDeltas } =
    repricing;

  return (
    <Alert
      variant="warning"
      title="Server repricing detected — review updated totals before checkout"
    >
      <div className="flex flex-col gap-1.5">
        <p>
          Grand total updated from{' '}
          <strong className="text-text">
            {formatCurrencyAmount(previousGrandTotal, currencyCode)}
          </strong>{' '}
          to{' '}
          <strong className="text-text">
            {formatCurrencyAmount(updatedGrandTotal, currencyCode)}
          </strong>
          .
        </p>
        {lineDeltas.length > 0 ? (
          <ul className="list-disc pl-4">
            {lineDeltas.map((delta) => (
              <li key={delta.key}>
                <span className="text-text font-semibold">
                  {delta.productName} ({delta.uomCode})
                </span>
                {delta.previousUnitPrice !== null && (
                  <span>
                    {' '}
                    — Unit price changed from{' '}
                    {formatCurrencyAmount(
                      delta.previousUnitPrice,
                      currencyCode,
                      'unit'
                    )}{' '}
                    to{' '}
                    {formatCurrencyAmount(
                      delta.updatedUnitPrice,
                      currencyCode,
                      'unit'
                    )}
                    .
                  </span>
                )}
                {delta.previousTaxRate !== null && (
                  <span>
                    {' '}
                    — Tax rate changed from{' '}
                    {formatTaxRatePercent(delta.previousTaxRate)} to{' '}
                    {formatTaxRatePercent(delta.updatedTaxRate)}.
                  </span>
                )}{' '}
                (line total:{' '}
                {formatCurrencyAmount(delta.updatedLineTotal, currencyCode)}).
              </li>
            ))}
          </ul>
        ) : null}
      </div>
    </Alert>
  );
}

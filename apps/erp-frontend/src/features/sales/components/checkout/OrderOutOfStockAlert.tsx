import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import type { SalesOrderLine } from '../../../../types/api';
import { buildCheckoutShortageEntries } from '../../schemas/checkoutErrorMapper';

export const ORDER_LINES_EDITOR_ANCHOR_ID = 'order-lines-editor';
const JUMP_TO_LINES_THRESHOLD = 4;

export interface OrderOutOfStockAlertProps {
  bannerMessage: string;
  lineShortages: ReadonlyMap<number, string>;
  orderLines: readonly SalesOrderLine[];
}

export function OrderOutOfStockAlert({
  bannerMessage,
  lineShortages,
  orderLines,
}: OrderOutOfStockAlertProps) {
  const entries = buildCheckoutShortageEntries(lineShortages, orderLines);
  const showJumpLink =
    entries.length > 0 && orderLines.length >= JUMP_TO_LINES_THRESHOLD;

  const handleJumpToLines = () => {
    const target = document.getElementById(ORDER_LINES_EDITOR_ANCHOR_ID);
    target?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  };

  return (
    <Alert variant="danger" title="Insufficient sellable stock">
      <div className="flex flex-col gap-2">
        <p>
          {bannerMessage} Adjust the highlighted line quantities below and save
          line changes before retrying checkout.
        </p>
        {entries.length > 0 ? (
          <ul className="list-disc space-y-1 pl-5">
            {entries.map((entry) => (
              <li key={entry.index}>
                <span className="font-semibold">{entry.label}:</span>{' '}
                {entry.detail}
              </li>
            ))}
          </ul>
        ) : null}
        {showJumpLink ? (
          <div>
            <Button
              type="button"
              variant="secondary"
              size="xs"
              onClick={handleJumpToLines}
            >
              Jump to lines
            </Button>
          </div>
        ) : null}
      </div>
    </Alert>
  );
}

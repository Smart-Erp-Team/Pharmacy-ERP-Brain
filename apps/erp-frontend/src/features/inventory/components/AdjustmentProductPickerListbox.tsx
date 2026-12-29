import { Button } from '../../../components/ui/Button';
import {
  formatShortSupportRef,
  queryErrorFeedback,
} from '../../../lib/api/errorFormatting';
import type { Product } from '../../products';

export interface AdjustmentProductPickerListboxProps {
  readonly listboxId: string;
  readonly items: readonly Product[];
  readonly isLoading: boolean;
  readonly isError: boolean;
  readonly error: unknown;
  readonly isFetching: boolean;
  readonly highlightedIndex: number;
  readonly onHighlight: (index: number) => void;
  readonly onSelect: (product: Product) => void;
  readonly onRetry: () => void;
}

export function AdjustmentProductPickerListbox({
  listboxId,
  items,
  isLoading,
  isError,
  error,
  isFetching,
  highlightedIndex,
  onHighlight,
  onSelect,
  onRetry,
}: AdjustmentProductPickerListboxProps) {
  return (
    <div
      id={listboxId}
      role="listbox"
      aria-label="Matching medicines"
      className="border-border bg-surface absolute top-full right-0 left-0 z-20 mt-1 max-h-60 overflow-y-auto rounded-md border p-1 shadow-md"
    >
      {isLoading || isFetching ? (
        <div className="text-body-sm text-text-muted px-3 py-2">
          Searching medicines...
        </div>
      ) : isError ? (
        (() => {
          const feedback = queryErrorFeedback(error, {
            fallbackTitle: 'Could not load medicines',
            fallbackMessage: 'Could not load medicines.',
          });
          return (
            <div className="flex flex-col gap-1 px-3 py-2">
              <div className="flex items-center justify-between gap-2">
                <span className="text-body-sm text-danger">
                  {feedback.message}
                </span>
                {feedback.isRetryable ? (
                  <Button
                    type="button"
                    variant="secondary"
                    size="xs"
                    isLoading={isFetching}
                    onClick={onRetry}
                  >
                    Retry
                  </Button>
                ) : null}
              </div>
              {feedback.supportRef ? (
                <span className="text-caption text-text-muted">
                  Support ref:{' '}
                  <code>{formatShortSupportRef(feedback.supportRef)}</code>
                </span>
              ) : null}
            </div>
          );
        })()
      ) : items.length === 0 ? (
        <div className="text-body-sm text-text-muted px-3 py-2">
          No matching medicines found.
        </div>
      ) : (
        items.map((product, idx) => (
          <button
            key={product.product_id}
            type="button"
            role="option"
            aria-selected={idx === highlightedIndex}
            onMouseEnter={() => onHighlight(idx)}
            onClick={() => onSelect(product)}
            className={`text-body focus-visible:ring-primary/40 flex w-full cursor-pointer items-center justify-between gap-2 rounded-sm px-2.5 py-2 text-left transition-colors focus-visible:ring-2 focus-visible:outline-none ${
              idx === highlightedIndex
                ? 'bg-primary-soft text-text'
                : 'text-text hover:bg-background'
            }`}
          >
            <span className="truncate font-medium">{product.name}</span>
            <span className="text-caption text-text-muted shrink-0 font-mono">
              {product.sku}
            </span>
          </button>
        ))
      )}
    </div>
  );
}

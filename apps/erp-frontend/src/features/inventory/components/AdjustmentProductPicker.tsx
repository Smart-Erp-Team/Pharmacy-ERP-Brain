import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react';
import { Search, X } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import {
  formatShortSupportRef,
  queryErrorFeedback,
} from '../../../lib/api/errorFormatting';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { useProductsQuery, type Product } from '../../products';

export interface AdjustmentProductPickerProps {
  readonly selectedProduct: Product | undefined;
  readonly disabled: boolean;
  readonly error?: string;
  readonly onSelectProduct: (product: Product | null) => void;
}

/**
 * Per-line searchable medicine picker backed by debounced `useProductsQuery`.
 * Shows inline loading/error states so searching on line 2 never wipes line 1.
 */
export function AdjustmentProductPicker({
  selectedProduct,
  disabled,
  error,
  onSelectProduct,
}: AdjustmentProductPickerProps) {
  const inputId = useId();
  const listboxId = `${inputId}-listbox`;
  const containerRef = useRef<HTMLDivElement | null>(null);
  const [search, setSearch] = useState('');
  const [isOpen, setIsOpen] = useState(false);
  const [highlightedIndex, setHighlightedIndex] = useState(0);
  const debouncedSearch = useDebouncedValue(search, DEFAULT_DEBOUNCE_DELAY_MS);

  const productsQuery = useProductsQuery(
    {
      search: debouncedSearch.trim() || undefined,
      include_inactive: false,
      page: 1,
      page_size: 25,
    },
    { enabled: !disabled && isOpen }
  );

  const items = productsQuery.data?.items ?? [];

  useEffect(() => {
    if (!isOpen) {
      return;
    }
    const handleOutsideClick = (event: MouseEvent) => {
      if (
        containerRef.current &&
        event.target instanceof Node &&
        !containerRef.current.contains(event.target)
      ) {
        setIsOpen(false);
      }
    };
    document.addEventListener('mousedown', handleOutsideClick);
    return () => document.removeEventListener('mousedown', handleOutsideClick);
  }, [isOpen]);

  const selectItem = (product: Product) => {
    onSelectProduct(product);
    setSearch('');
    setIsOpen(false);
    setHighlightedIndex(0);
  };

  const handleKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === 'Escape') {
      setIsOpen(false);
      return;
    }
    if (!isOpen || items.length === 0) {
      if (event.key === 'ArrowDown') {
        setIsOpen(true);
      }
      return;
    }
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      setHighlightedIndex((prev) => (prev + 1) % items.length);
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      setHighlightedIndex((prev) => (prev - 1 + items.length) % items.length);
    } else if (event.key === 'Enter') {
      const candidate = items[highlightedIndex];
      if (candidate) {
        event.preventDefault();
        selectItem(candidate);
      }
    }
  };

  if (selectedProduct && !isOpen) {
    return (
      <div className="flex flex-col gap-1.5">
        <span className="text-body text-text font-semibold">Medicine</span>
        <div
          className={`bg-surface flex min-h-9 items-center justify-between gap-2 rounded-sm border px-3 py-1.5 ${error ? 'border-danger' : 'border-border-strong'}`}
        >
          <div className="min-w-0 truncate">
            <span className="text-body text-text font-medium">
              {selectedProduct.name}
            </span>{' '}
            <span className="text-caption text-text-muted font-mono">
              ({selectedProduct.sku})
            </span>
          </div>
          {!disabled ? (
            <Button
              type="button"
              variant="ghost"
              size="xs"
              aria-label="Clear medicine"
              onClick={() => {
                onSelectProduct(null);
                setIsOpen(true);
              }}
            >
              <X className="h-3.5 w-3.5" aria-hidden="true" />
            </Button>
          ) : null}
        </div>
        {error ? (
          <p role="alert" className="text-body-sm text-danger font-medium">
            {error}
          </p>
        ) : null}
      </div>
    );
  }

  return (
    <div ref={containerRef} className="relative flex flex-col gap-1.5">
      <Input
        id={inputId}
        role="combobox"
        aria-expanded={isOpen}
        aria-controls={listboxId}
        aria-autocomplete="list"
        label="Medicine"
        placeholder="Search name, code, or barcode..."
        leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
        value={search}
        disabled={disabled}
        error={error}
        autoComplete="off"
        onFocus={() => setIsOpen(true)}
        onChange={(event) => {
          setSearch(event.target.value);
          setHighlightedIndex(0);
          setIsOpen(true);
        }}
        onKeyDown={handleKeyDown}
      />

      {isOpen && !disabled ? (
        <div
          id={listboxId}
          role="listbox"
          aria-label="Matching medicines"
          className="border-border bg-surface absolute top-full right-0 left-0 z-20 mt-1 max-h-60 overflow-y-auto rounded-md border p-1 shadow-md"
        >
          {productsQuery.isLoading || productsQuery.isFetching ? (
            <div className="text-body-sm text-text-muted px-3 py-2">
              Searching medicines...
            </div>
          ) : productsQuery.isError ? (
            (() => {
              const feedback = queryErrorFeedback(productsQuery.error, {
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
                        isLoading={productsQuery.isFetching}
                        onClick={() => void productsQuery.refetch()}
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
                onMouseEnter={() => setHighlightedIndex(idx)}
                onClick={() => selectItem(product)}
                className={`text-body flex w-full cursor-pointer items-center justify-between gap-2 rounded-sm px-2.5 py-2 text-left transition-colors ${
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
      ) : null}
    </div>
  );
}

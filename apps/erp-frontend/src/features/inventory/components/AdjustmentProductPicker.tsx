import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react';
import { Search } from 'lucide-react';
import { Input } from '../../../components/ui/Input';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import { useProductsQuery, type Product } from '../../products';
import { AdjustmentProductPickerListbox } from './AdjustmentProductPickerListbox';
import { AdjustmentSelectedMedicine } from './AdjustmentSelectedMedicine';

export interface AdjustmentProductPickerProps {
  readonly selectedProduct: Product | undefined;
  readonly disabled: boolean;
  readonly error?: string;
  readonly onSelectProduct: (product: Product | null) => void;
}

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
    if (!isOpen) return;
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
      if (event.key === 'ArrowDown') setIsOpen(true);
      return;
    }
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      setHighlightedIndex((prev) => (prev + 1) % items.length);
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      setHighlightedIndex((prev) => (prev - 1 + items.length) % items.length);
    } else if (event.key === 'Enter' && items[highlightedIndex]) {
      event.preventDefault();
      selectItem(items[highlightedIndex]);
    }
  };

  if (selectedProduct && !isOpen) {
    return (
      <AdjustmentSelectedMedicine
        product={selectedProduct}
        disabled={disabled}
        error={error}
        onClear={() => {
          onSelectProduct(null);
          setIsOpen(true);
        }}
      />
    );
  }

  return (
    <div ref={containerRef} className="relative flex flex-col gap-1.5">
      <Input
        required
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
        <AdjustmentProductPickerListbox
          listboxId={listboxId}
          items={items}
          isLoading={productsQuery.isLoading}
          isError={productsQuery.isError}
          error={productsQuery.error}
          isFetching={productsQuery.isFetching}
          highlightedIndex={highlightedIndex}
          onHighlight={setHighlightedIndex}
          onSelect={selectItem}
          onRetry={() => void productsQuery.refetch()}
        />
      ) : null}
    </div>
  );
}

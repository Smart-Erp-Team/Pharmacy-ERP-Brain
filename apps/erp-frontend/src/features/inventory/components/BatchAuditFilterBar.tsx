import type { ClipboardEvent } from 'react';
import { Search } from 'lucide-react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import { TableToolbar } from '../../../components/ui/TableToolbar';
import {
  extractBarcodeSearchTerm,
  parseGs1Barcode,
} from '../../../lib/barcode/gs1Parser';
import type { BatchQualityStatus } from '../../../types/api';
import { BATCH_QUALITY_FILTER_OPTIONS } from '../hooks/useBatchAuditState';

export interface BatchAuditFilterBarProps {
  search: string;
  onSearchChange: (value: string) => void;
  status: BatchQualityStatus | '';
  onStatusChange: (value: string) => void;
  expiringBefore: string;
  onExpiringBeforeChange: (value: string) => void;
  hasFilters: boolean;
  onClearFilters: () => void;
}

export function BatchAuditFilterBar({
  search,
  onSearchChange,
  status,
  onStatusChange,
  expiringBefore,
  onExpiringBeforeChange,
  hasFilters,
  onClearFilters,
}: BatchAuditFilterBarProps) {
  const handleSearchPaste = (event: ClipboardEvent<HTMLInputElement>) => {
    const pasted = event.clipboardData.getData('text');
    const parsed = parseGs1Barcode(pasted);
    if (!parsed.isGs1 && parsed.gtin14 === null) {
      return;
    }
    const extracted = extractBarcodeSearchTerm(pasted);
    if (extracted && extracted !== pasted.trim()) {
      event.preventDefault();
      onSearchChange(extracted);
    }
  };

  return (
    <TableToolbar
      className="rounded-none"
      search={
        <Input
          clearable
          data-primary-search="true"
          data-barcode-input="true"
          onClear={() => onSearchChange('')}
          aria-label="Search batches"
          placeholder="Search batch number, product name, or barcode..."
          leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
          value={search}
          onChange={(event) => onSearchChange(event.target.value)}
          onPaste={handleSearchPaste}
        />
      }
      filters={
        <>
          <div className="w-44 shrink-0">
            <Select
              aria-label="Batch quality"
              options={BATCH_QUALITY_FILTER_OPTIONS}
              value={status}
              onChange={(event) => onStatusChange(event.target.value)}
            />
          </div>
          <div className="flex items-center gap-1.5">
            <span className="text-caption text-text-muted shrink-0 font-medium">
              Expiring before
            </span>
            <div className="w-40">
              <Input
                type="date"
                aria-label="Expiring before"
                value={expiringBefore}
                onChange={(event) => onExpiringBeforeChange(event.target.value)}
              />
            </div>
          </div>
          {hasFilters ? <ClearFiltersButton onClick={onClearFilters} /> : null}
        </>
      }
    />
  );
}

import { useCallback, type RefObject } from 'react';
import {
  formatApiErrorMessage,
  getServerSupportTraceId,
} from '../../../lib/api/errorFormatting';
import { toast } from '../../../lib/toast';
import { useBarcodeScanner } from '../../../hooks/useBarcodeScanner';
import type { Product } from '../../../types/api';
import { useResolveBarcodeLookup } from '../../products';
import type { PosScanMetadata } from './usePosStagingQueue';

const GS1_PREFIX = /^\](?:d2|c1|e0|q3)/i;

export function hasGs1PrefixOrControl(value: string): boolean {
  return GS1_PREFIX.test(value) || value.includes('\u001D');
}

export function normalizeScanCode(value: string): string {
  return value
    .trim()
    .replace(GS1_PREFIX, (prefix) =>
      prefix.toLowerCase() === ']d2' ? ']d2' : prefix.toUpperCase()
    );
}

export function isBarcodeLikeQuery(value: string): boolean {
  const trimmed = value.trim();
  if (!trimmed) {
    return false;
  }
  return (
    GS1_PREFIX.test(trimmed) ||
    trimmed.startsWith('(01)') ||
    trimmed.includes('\u001D') ||
    /^\d{8,}$/.test(trimmed)
  );
}

export interface UsePosBarcodeLookupOptions {
  readonly activeBranchId: string | null;
  readonly searchInputRef: RefObject<HTMLInputElement | null>;
  readonly enabled?: boolean;
  readonly enqueueProduct: (
    product: Product,
    scanMetadata?: PosScanMetadata | null
  ) => boolean | 'pending' | void;
  readonly onResetSearch: () => void;
}

export function usePosBarcodeLookup({
  activeBranchId,
  searchInputRef,
  enabled = true,
  enqueueProduct,
  onResetSearch,
}: UsePosBarcodeLookupOptions) {
  const { resolve, isResolving } = useResolveBarcodeLookup();

  const resolveCode = useCallback(
    async (rawCode: string) => {
      const code = normalizeScanCode(rawCode);
      const input = searchInputRef.current;
      if (!code || !input || input.matches(':disabled')) {
        return;
      }
      onResetSearch();
      try {
        const resolved = await resolve({
          code,
          branch_id: activeBranchId ?? undefined,
        });
        if (input !== searchInputRef.current) return;
        if (!resolved.product || !resolved.product.is_active) {
          toast.warning('No active product matched scanned barcode');
          searchInputRef.current?.focus();
          return;
        }
        const result = enqueueProduct(resolved.product, {
          format: resolved.format,
          batchNumber:
            resolved.matched_batch?.batch_number ?? resolved.batch_number,
          // Warn on either an expired physical pack or an earlier recorded expiry.
          expiresOn:
            [resolved.expires_on, resolved.matched_batch?.expires_on]
              .filter((date): date is string => Boolean(date))
              .sort()[0] ?? null,
        });
        if (result !== false && result !== 'pending') {
          toast.success(`Added ${resolved.product.name}`);
        }
        searchInputRef.current?.focus();
      } catch (error: unknown) {
        if (input !== searchInputRef.current) return;
        toast.error(
          formatApiErrorMessage(error, 'Unable to resolve scanned barcode.'),
          { supportRef: getServerSupportTraceId(error) }
        );
        searchInputRef.current?.focus();
      }
    },
    [activeBranchId, enqueueProduct, onResetSearch, resolve, searchInputRef]
  );

  useBarcodeScanner({
    enabled,
    allowInInputRef: searchInputRef,
    onScan: (code) => {
      const input = searchInputRef.current;
      // Speed alone cannot distinguish a typed name from a scan in this field.
      if (
        input &&
        input === document.activeElement &&
        !isBarcodeLikeQuery(code)
      ) {
        input.form?.requestSubmit();
        return;
      }
      void resolveCode(code);
    },
  });

  return {
    resolveCode,
    isResolving,
  };
}

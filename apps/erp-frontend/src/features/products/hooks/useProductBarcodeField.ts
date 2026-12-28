import { useCallback, useRef, useState } from 'react';
import { ApiClientError } from '../../../lib/api/client';
import {
  formatFriendlyApiErrorMessage,
  getApiErrorTitle,
  getServerSupportTraceId,
  isTechnicalProtocolField,
} from '../../../lib/api/errorFormatting';
import { parseGs1Barcode } from '../../../lib/barcode/gs1Parser';
import { useResolveBarcodeLookup } from './useCatalogQueries';

export interface ProductBarcodeFeedback {
  readonly variant: 'warning' | 'info' | 'success' | 'danger';
  readonly title: string;
  readonly message: string;
  readonly supportRef?: string;
}

export interface UseProductBarcodeFieldOptions {
  readonly mode: 'create' | 'edit';
  readonly currentProductId?: string;
  readonly setBarcodeValue: (value: string) => void;
  readonly onLotTrackingDetected?: () => boolean;
}

function buildParsedDetails(parts: {
  readonly ean13: string | null;
  readonly gtin14: string | null;
  readonly batchNumber: string | null;
  readonly expiresOn: string | null;
}): string {
  const segments: string[] = [];
  if (parts.ean13) {
    segments.push(`barcode ${parts.ean13}`);
  } else if (parts.gtin14) {
    segments.push(`barcode ${parts.gtin14}`);
  }
  if (parts.batchNumber) {
    segments.push(`batch ${parts.batchNumber}`);
  }
  if (parts.expiresOn) {
    segments.push(`expires ${parts.expiresOn}`);
  }
  return segments.join(', ');
}

export function shouldAutoResolveBarcode(rawInput: string): boolean {
  const trimmed = rawInput.trim();
  if (!trimmed) {
    return false;
  }
  const parsed = parseGs1Barcode(trimmed);
  return parsed.isGs1 || /^\d{13,14}$/.test(trimmed);
}

export function useProductBarcodeField({
  mode,
  currentProductId,
  setBarcodeValue,
  onLotTrackingDetected,
}: UseProductBarcodeFieldOptions) {
  const { resolve, isResolving } = useResolveBarcodeLookup();
  const [feedback, setFeedback] = useState<ProductBarcodeFeedback | null>(null);
  const requestSeqRef = useRef(0);

  const clearFeedback = useCallback(() => {
    setFeedback(null);
  }, []);

  const resolveCode = useCallback(
    async (rawInput: string) => {
      const trimmed = rawInput.trim();
      if (!trimmed) {
        setFeedback(null);
        return;
      }

      const seq = requestSeqRef.current + 1;
      requestSeqRef.current = seq;
      setFeedback(null);

      try {
        const resolved = await resolve({ code: trimmed });
        if (requestSeqRef.current !== seq) {
          return;
        }

        const nextBarcode = resolved.ean13 ?? resolved.gtin14 ?? trimmed;
        setBarcodeValue(nextBarcode);

        const hasBatchOrExpiry = Boolean(
          resolved.batch_number || resolved.expires_on
        );
        const lotTurnedOn =
          mode === 'create' && hasBatchOrExpiry
            ? Boolean(onLotTrackingDetected?.())
            : false;

        if (resolved.product !== null) {
          if (resolved.product.product_id === currentProductId) {
            setFeedback({
              variant: 'info',
              title: 'Matches this medicine',
              message: `This barcode matches "${resolved.product.name}" (${resolved.product.sku}).`,
            });
            return;
          }
          setFeedback({
            variant: 'warning',
            title: 'Barcode already in use',
            message: `This barcode is already assigned to "${resolved.product.name}" (${resolved.product.sku}).`,
          });
          return;
        }

        const details = buildParsedDetails({
          ean13: resolved.ean13,
          gtin14: resolved.gtin14,
          batchNumber: resolved.batch_number,
          expiresOn: resolved.expires_on,
        });
        if (details) {
          const lotNote = lotTurnedOn
            ? ' Batch & expiry tracking turned on.'
            : '';
          setFeedback({
            variant: 'info',
            title: 'Barcode recognized',
            message: `Found ${details}. Saved barcode set to ${nextBarcode}.${lotNote}`,
          });
        }
      } catch (error) {
        if (requestSeqRef.current !== seq) {
          return;
        }

        const supportRef = getServerSupportTraceId(error);

        if (
          error instanceof ApiClientError &&
          (error.code === 'VALIDATION_ERROR' || error.status === 422)
        ) {
          const nonProtocolIssues = error.details
            .filter((detail) => !isTechnicalProtocolField(detail.field))
            .map((detail) => detail.issue);
          setFeedback({
            variant: 'danger',
            title: 'Invalid barcode',
            message: formatFriendlyApiErrorMessage(
              error,
              'Please check the barcode value and try again.',
              nonProtocolIssues
            ),
          });
          return;
        }

        if (
          error instanceof ApiClientError &&
          (error.code === 'FORBIDDEN' ||
            error.code === 'FORBIDDEN_BRANCH' ||
            error.status === 403)
        ) {
          setFeedback({
            variant: 'danger',
            title: getApiErrorTitle(error, 'Access denied'),
            message: formatFriendlyApiErrorMessage(
              error,
              'You do not have permission to look up barcodes.'
            ),
          });
          return;
        }

        const isOfflineOrServerFailure =
          !(error instanceof ApiClientError) ||
          error.status === undefined ||
          error.status >= 500;
        const parsed = parseGs1Barcode(trimmed);
        const hasStructuredCode =
          parsed.isGs1 || parsed.ean13 !== null || parsed.gtin14 !== null;
        if (!hasStructuredCode) {
          setFeedback({
            variant: 'warning',
            title: 'Could not verify barcode',
            message:
              'Barcode lookup is currently unavailable. You can keep this barcode and continue.',
            supportRef,
          });
          return;
        }

        const nextBarcode = parsed.ean13 ?? parsed.gtin14 ?? trimmed;
        setBarcodeValue(nextBarcode);

        const hasBatchOrExpiry = Boolean(
          parsed.batchNumber || parsed.expiresOn
        );
        const lotTurnedOn =
          mode === 'create' && hasBatchOrExpiry
            ? Boolean(onLotTrackingDetected?.())
            : false;

        const details = buildParsedDetails(parsed);
        const lotNote = lotTurnedOn
          ? ' Batch & expiry tracking turned on.'
          : '';
        setFeedback({
          variant: 'info',
          title: isOfflineOrServerFailure ? 'Read offline' : 'Read locally',
          message: isOfflineOrServerFailure
            ? `Read ${details}. Saved barcode set to ${nextBarcode}.${lotNote} Duplicate check is unavailable while offline.`
            : `Read ${details}. Saved barcode set to ${nextBarcode}.${lotNote} Could not check for duplicates right now.`,
          supportRef,
        });
      }
    },
    [currentProductId, mode, onLotTrackingDetected, resolve, setBarcodeValue]
  );

  return {
    isResolving,
    feedback,
    clearFeedback,
    resolveCode,
  };
}

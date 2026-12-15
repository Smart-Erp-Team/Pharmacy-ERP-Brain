import type { KeyboardEvent, RefObject } from 'react';
import { ScanBarcode, X } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import type { AdjustmentScanFeedback } from '../hooks/useAdjustmentForm';

export interface AdjustmentBarcodeScanBarProps {
  inputRef: RefObject<HTMLInputElement | null>;
  code: string;
  isResolving: boolean;
  disabled: boolean;
  feedback: AdjustmentScanFeedback | null;
  onCodeChange: (nextCode: string) => void;
  onKeyDown: (event: KeyboardEvent<HTMLInputElement>) => void;
  onSubmitCode: () => void;
  onDismissFeedback: () => void;
}

export function AdjustmentBarcodeScanBar({
  inputRef,
  code,
  isResolving,
  disabled,
  feedback,
  onCodeChange,
  onKeyDown,
  onSubmitCode,
  onDismissFeedback,
}: AdjustmentBarcodeScanBarProps) {
  return (
    <div
      role="region"
      aria-label="GS1 barcode scanner"
      className="border-border bg-background/50 flex flex-col gap-3 rounded-md border p-3.5"
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex flex-wrap items-center gap-2">
          <Badge variant={isResolving ? 'info' : 'success'} dot>
            <ScanBarcode className="h-3.5 w-3.5" aria-hidden="true" />
            {isResolving ? 'Resolving barcode...' : 'GS1 Scanner Ready'}
          </Badge>
          <span className="text-body-sm text-text-secondary">
            Scan a GS1 DataMatrix, GTIN-14, or EAN-13 barcode anywhere on this
            tab to auto-fill product, default stock UOM, batch, and expiry.
          </span>
        </div>
      </div>

      <div className="flex flex-col gap-2 sm:flex-row sm:items-end">
        <div className="flex-1">
          <Input
            clearable
            data-primary-search="true"
            onClear={() => onCodeChange('')}
            clearLabel="Clear barcode"
            ref={inputRef}
            label="Barcode / GS1 DataMatrix"
            name="adjustment_barcode_input"
            data-barcode-input="true"
            autoComplete="off"
            placeholder="Scan or paste GS1 DataMatrix, GTIN-14, EAN-13, or SKU..."
            leadingIcon={<ScanBarcode className="h-4 w-4" aria-hidden="true" />}
            value={code}
            onChange={(event) => onCodeChange(event.target.value)}
            onKeyDown={onKeyDown}
            disabled={disabled}
          />
        </div>
        <Button
          type="button"
          variant="secondary"
          disabled={disabled || !code.trim()}
          isLoading={isResolving}
          onClick={onSubmitCode}
        >
          {isResolving ? 'Resolving...' : 'Scan / Resolve'}
        </Button>
      </div>

      {feedback ? (
        <Alert supportRef={feedback.supportRef} variant={feedback.variant}>
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span>{feedback.message}</span>
            <Button
              type="button"
              variant="ghost"
              aria-label="Dismiss scan status"
              className="min-h-7 px-2"
              onClick={onDismissFeedback}
            >
              <X className="h-3.5 w-3.5" aria-hidden="true" />
            </Button>
          </div>
        </Alert>
      ) : null}
    </div>
  );
}

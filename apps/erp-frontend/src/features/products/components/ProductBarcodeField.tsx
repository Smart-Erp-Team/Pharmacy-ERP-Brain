import {
  useId,
  type ChangeEvent,
  type ClipboardEvent,
  type KeyboardEvent,
} from 'react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import {
  shouldAutoResolveBarcode,
  type ProductBarcodeFeedback,
} from '../hooks/useProductBarcodeField';

export interface ProductBarcodeControllerState {
  readonly isResolving: boolean;
  readonly feedback: ProductBarcodeFeedback | null;
  readonly resolveCode: (rawInput: string) => Promise<void>;
  readonly clearFeedback: () => void;
}

export interface ProductBarcodeFieldProps {
  name: string;
  value: string;
  disabled: boolean;
  autoFocus?: boolean;
  error?: string;
  barcodeField: ProductBarcodeControllerState;
  onChange: (value: string) => void;
  onBlur: () => void;
}

export function ProductBarcodeField({
  name,
  value,
  disabled,
  autoFocus = false,
  error,
  barcodeField,
  onChange,
  onBlur,
}: ProductBarcodeFieldProps) {
  const inputId = useId();
  const { isResolving, feedback, resolveCode, clearFeedback } = barcodeField;

  const handleChange = (event: ChangeEvent<HTMLInputElement>) => {
    clearFeedback();
    onChange(event.target.value);
  };

  const handlePaste = (event: ClipboardEvent<HTMLInputElement>) => {
    if (disabled || isResolving) {
      return;
    }
    const pasted = event.clipboardData.getData('text');
    if (!shouldAutoResolveBarcode(pasted)) {
      return;
    }
    event.preventDefault();
    onChange(pasted.trim());
    void resolveCode(pasted);
  };

  const handleKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key !== 'Enter' || disabled || isResolving) {
      return;
    }
    if (!shouldAutoResolveBarcode(value)) {
      return;
    }
    event.preventDefault();
    void resolveCode(value);
  };

  return (
    <div className="flex flex-col gap-1.5 sm:col-span-2">
      <label htmlFor={inputId} className="text-body text-text font-semibold">
        Barcode (optional)
      </label>
      <div className="flex flex-col gap-2 sm:flex-row sm:items-start">
        <div className="flex-1">
          <Input
            id={inputId}
            placeholder="Scan or enter barcode"
            hint="Scan or paste a box barcode to look it up automatically."
            maxLength={256}
            data-autofocus={autoFocus || undefined}
            disabled={disabled}
            error={error}
            name={name}
            value={value}
            onBlur={onBlur}
            onChange={handleChange}
            onPaste={handlePaste}
            onKeyDown={handleKeyDown}
          />
        </div>
        <Button
          type="button"
          variant="secondary"
          disabled={disabled || isResolving || !value.trim()}
          isLoading={isResolving}
          onClick={() => {
            void resolveCode(value);
          }}
        >
          Look up
        </Button>
      </div>
      {feedback ? (
        <Alert
          variant={feedback.variant}
          title={feedback.title}
          supportRef={feedback.supportRef}
        >
          {feedback.message}
        </Alert>
      ) : null}
    </div>
  );
}

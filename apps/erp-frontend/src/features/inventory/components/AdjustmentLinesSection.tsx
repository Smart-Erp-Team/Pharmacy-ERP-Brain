import { Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import type { useAdjustmentForm } from '../hooks/useAdjustmentForm';
import { AdjustmentBarcodeScanBar } from './AdjustmentBarcodeScanBar';
import { AdjustmentLineRow } from './AdjustmentLineRow';

export interface AdjustmentLinesSectionProps {
  readonly form: ReturnType<typeof useAdjustmentForm>;
}

export function AdjustmentLinesSection({ form }: AdjustmentLinesSectionProps) {
  return (
    <>
      {form.showScanBar ? (
        <AdjustmentBarcodeScanBar {...form.scanBarProps} />
      ) : null}
      <div className="border-border flex items-center justify-between gap-2 border-t pt-4">
        <h3 className="text-card-title text-text">Items</h3>
        <Button
          variant="secondary"
          size="sm"
          disabled={form.isFormDisabled}
          leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
          onClick={form.handleAddLine}
        >
          Add line
        </Button>
      </div>
      {form.linesError ? (
        <Alert variant="danger">{form.linesError}</Alert>
      ) : null}
      <div className="flex flex-col gap-3">
        {form.fields.map((field, index) => (
          <AdjustmentLineRow
            key={field.id}
            index={index}
            lineErrors={form.errors.lines?.[index]}
            {...form.lineRowBaseProps}
          />
        ))}
      </div>
    </>
  );
}

import { Plus } from 'lucide-react';
import { useState } from 'react';
import {
  Controller,
  useWatch,
  type Control,
  type FieldErrors,
} from 'react-hook-form';
import { Button } from '../../../components/ui/Button';
import { Textarea } from '../../../components/ui/Textarea';
import type { InventoryAdjustmentFormValues } from '../schemas/inventoryAdjustmentSchema';

export interface AdjustmentNoteFieldProps {
  readonly control: Control<InventoryAdjustmentFormValues>;
  readonly errors: FieldErrors<InventoryAdjustmentFormValues>;
  readonly disabled: boolean;
}

export function AdjustmentNoteField({
  control,
  errors,
  disabled,
}: AdjustmentNoteFieldProps) {
  const [noteOpen, setNoteOpen] = useState(false);
  const noteValue = useWatch({ control, name: 'note' }) ?? '';
  const hasNoteContent = noteValue.trim().length > 0;
  const showNoteField = noteOpen || hasNoteContent || Boolean(errors.note);

  if (!showNoteField) {
    return (
      <div className="flex items-start md:pt-[23px]">
        <Button
          type="button"
          variant="ghost"
          size="md"
          disabled={disabled}
          leadingIcon={<Plus className="h-3.5 w-3.5" aria-hidden="true" />}
          onClick={() => setNoteOpen(true)}
        >
          Add note
        </Button>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-1">
      <Controller
        name="note"
        control={control}
        render={({ field }) => (
          <Textarea
            label="Note (optional)"
            name={field.name}
            placeholder="Add any helpful context..."
            maxLength={500}
            rows={2}
            value={field.value}
            onBlur={field.onBlur}
            onChange={(event) => field.onChange(event.target.value)}
            disabled={disabled}
            error={errors.note?.message}
          />
        )}
      />
      {!hasNoteContent && !errors.note ? (
        <Button
          type="button"
          variant="ghost"
          size="xs"
          disabled={disabled}
          onClick={() => setNoteOpen(false)}
          className="self-end"
        >
          Hide note
        </Button>
      ) : null}
    </div>
  );
}

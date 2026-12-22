import type { UseFormReturn } from 'react-hook-form';
import { Input } from '../../../../components/ui/Input';
import { Select } from '../../../../components/ui/Select';
import {
  CHECKOUT_NOTE_MAX_LENGTH,
  CHECKOUT_NOTE_OPTIONS,
  CHECKOUT_NOTE_OTHER,
  type CashCheckoutFormValues,
} from '../../schemas/checkoutSchema';

export interface CheckoutNoteFieldsProps {
  form: UseFormReturn<CashCheckoutFormValues>;
  noteChoice: string;
  isBusy: boolean;
}

export function CheckoutNoteFields({
  form,
  noteChoice,
  isBusy,
}: CheckoutNoteFieldsProps) {
  const { register, setValue, formState } = form;
  const isCustomNote = noteChoice === CHECKOUT_NOTE_OTHER;

  return (
    <div className="flex flex-col gap-3">
      <Select
        label="Payment Note (optional)"
        aria-label="Payment Note (optional)"
        options={CHECKOUT_NOTE_OPTIONS}
        disabled={isBusy}
        error={formState.errors.note_choice?.message}
        {...register('note_choice', {
          onChange: (event: { target: { value: string } }) => {
            if (event.target.value !== CHECKOUT_NOTE_OTHER) {
              setValue('note', '', { shouldValidate: true, shouldDirty: true });
            }
          },
        })}
      />

      {isCustomNote ? (
        <Input
          label="Custom Payment Note"
          aria-label="Custom Payment Note"
          placeholder="Enter custom cashier remark..."
          maxLength={CHECKOUT_NOTE_MAX_LENGTH}
          disabled={isBusy}
          error={formState.errors.note?.message}
          {...register('note')}
        />
      ) : null}
    </div>
  );
}

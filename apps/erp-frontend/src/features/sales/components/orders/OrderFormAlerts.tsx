import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { type ErrorFeedback } from '../../../../lib/api/errorFormatting';
import { Alert } from '../../../../components/ui/Alert';

export interface OrderFormAlertsProps {
  submitErrorTitle: string;
  submitError: ErrorFeedback | null;
  linesError?: string;
}

export function OrderFormAlerts({
  submitErrorTitle,
  submitError,
  linesError,
}: OrderFormAlertsProps) {
  if (!submitError && !linesError) {
    return null;
  }

  return (
    <div className="flex flex-col gap-2 px-4 pt-4">
      <ErrorAlert title={submitErrorTitle} error={submitError} />
      {linesError ? <Alert variant="danger" title={linesError} /> : null}
    </div>
  );
}

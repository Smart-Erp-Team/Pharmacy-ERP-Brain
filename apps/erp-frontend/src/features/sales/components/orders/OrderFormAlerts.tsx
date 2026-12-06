import { Alert } from '../../../../components/ui/Alert';

export interface OrderFormAlertsProps {
  submitErrorTitle: string;
  submitError: string | null;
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
      {submitError ? (
        <Alert variant="danger" title={submitErrorTitle}>
          {submitError}
        </Alert>
      ) : null}
      {linesError ? <Alert variant="danger" title={linesError} /> : null}
    </div>
  );
}

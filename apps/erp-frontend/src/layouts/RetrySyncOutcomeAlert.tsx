import { Alert } from '../components/ui/Alert';
import { Badge, type BadgeVariant } from '../components/ui/Badge';
import {
  getEnumLabelMeta,
  humanizeEnumCode,
} from '../lib/formatters/enumLabels';
import type { SyncDeliveryOutcome, SyncOperationResultDto } from '../types/api';

function outcomeBadgeVariant(status?: SyncDeliveryOutcome): BadgeVariant {
  switch (status) {
    case 'APPLIED':
    case 'ALREADY_APPLIED':
      return 'success';
    case 'CONFLICT':
      return 'warning';
    case 'PARKED':
      return 'info';
    case 'FAILED':
      return 'danger';
    case 'DISCARDED':
      return 'neutral';
    default:
      return 'neutral';
  }
}

export interface RetrySyncOutcomeAlertProps {
  result: SyncOperationResultDto;
}

export function RetrySyncOutcomeAlert({ result }: RetrySyncOutcomeAlertProps) {
  const statusMeta = getEnumLabelMeta(result.status);
  const alertVariant =
    result.status === 'APPLIED' || result.status === 'ALREADY_APPLIED'
      ? 'success'
      : result.status === 'CONFLICT' || result.status === 'PARKED'
        ? 'warning'
        : 'danger';

  return (
    <Alert variant={alertVariant} title="Retry outcome">
      <div className="flex flex-col gap-1.5">
        <div className="flex flex-wrap items-center gap-2">
          <span title={statusMeta.title}>
            <Badge variant={outcomeBadgeVariant(result.status)}>
              {statusMeta.label}
            </Badge>
          </span>
          {result.branch_sequence !== undefined ? (
            <span className="tabular-nums">Item #{result.branch_sequence}</span>
          ) : null}
          {result.conflict_code ? (
            <span className="text-text-secondary" title={result.conflict_code}>
              {humanizeEnumCode(result.conflict_code)}
            </span>
          ) : null}
        </div>
        {result.message ? <p>{result.message}</p> : null}
        {result.details && result.details.length > 0 ? (
          <ul className="list-disc pl-4">
            {result.details.map((detail, index) => (
              <li key={`${detail.field}-${index}`}>
                {detail.field ? (
                  <>
                    <span className="font-semibold">
                      {humanizeEnumCode(detail.field.replace(/\./g, '_'))}
                    </span>
                    : {detail.issue}
                  </>
                ) : (
                  detail.issue
                )}
              </li>
            ))}
          </ul>
        ) : null}
      </div>
    </Alert>
  );
}

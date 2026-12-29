import { Badge } from '../components/ui/Badge';
import {
  formatCurrencyAmount,
  formatQuantity,
} from '../lib/formatCurrencyAmount';
import { parseExtractedSummaryJson } from './syncAdminSchemas';

export interface SyncReconciliationSummaryBoxProps {
  extractedSummaryJson: string;
}

export function SyncReconciliationSummaryBox({
  extractedSummaryJson,
}: SyncReconciliationSummaryBoxProps) {
  const summary = parseExtractedSummaryJson(extractedSummaryJson);

  return (
    <div className="border-border bg-background/50 flex flex-col gap-1 rounded-sm border p-2.5">
      <span className="text-caption text-text-muted font-semibold uppercase">
        Document summary
      </span>
      {!summary.isAvailable ? (
        <span className="text-caption text-text-muted italic">
          Summary unavailable
        </span>
      ) : summary.isPayloadCorrupt ? (
        <div className="flex flex-col gap-1">
          <Badge variant="danger" className="w-fit">
            Unreadable offline record
          </Badge>
          {summary.parseError ? (
            <span className="text-caption text-text-secondary">
              {summary.parseError}
            </span>
          ) : null}
        </div>
      ) : (
        <div className="text-body-sm text-text flex flex-wrap gap-x-3 gap-y-0.5 tabular-nums">
          {summary.documentNo ? (
            <span className="font-semibold">{summary.documentNo}</span>
          ) : null}
          {summary.lineCount !== null ? (
            <span>
              {summary.lineCount} {summary.lineCount === 1 ? 'item' : 'items'}
            </span>
          ) : null}
          {summary.totalAmount !== null ? (
            <span>{formatCurrencyAmount(summary.totalAmount)}</span>
          ) : null}
          {summary.totalQuantityBase !== null ? (
            <span>Qty {formatQuantity(summary.totalQuantityBase)}</span>
          ) : null}
        </div>
      )}
    </div>
  );
}

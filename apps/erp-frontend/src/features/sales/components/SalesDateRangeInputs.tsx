import { Input } from '../../../components/ui/Input';
import { historyDateFields } from '../../../lib/dateUtils';

export interface SalesDateRangeInputsProps {
  fromDate: string;
  toDate: string;
  onFromDateChange: (value: string) => void;
  onToDateChange: (value: string) => void;
}

/**
 * Compact inline date-range pair for integrated sales TableToolbar filter rows.
 * Preserves exact accessible labels (`From date`, `To date`) without stacked headers.
 */
export function SalesDateRangeInputs({
  fromDate,
  toDate,
  onFromDateChange,
  onToDateChange,
}: SalesDateRangeInputsProps) {
  const dates = historyDateFields(
    fromDate,
    toDate,
    onFromDateChange,
    onToDateChange
  );

  return (
    <div className="flex items-center gap-1.5">
      <div className="w-[140px]">
        <Input
          aria-label="From date"
          title="From date"
          type="date"
          {...dates.from}
        />
      </div>
      <span className="text-caption text-text-muted" aria-hidden="true">
        –
      </span>
      <div className="w-[140px]">
        <Input aria-label="To date" title="To date" type="date" {...dates.to} />
      </div>
    </div>
  );
}

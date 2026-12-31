import { Select, type SelectOption } from '../../../components/ui/Select';

export interface AiBranchSelectProps {
  readonly value: string;
  readonly options: readonly SelectOption[];
  readonly onChange: (branchId: string) => void;
}

/** Shared Branch filter select used inside AI Data Card toolbars. */
export function AiBranchSelect({
  value,
  options,
  onChange,
}: AiBranchSelectProps) {
  return (
    <div className="w-full sm:w-56">
      <Select
        label="Branch"
        value={value}
        options={options}
        onChange={(event) => onChange(event.target.value)}
      />
    </div>
  );
}

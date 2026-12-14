import { Badge } from '../../../../components/ui/Badge';

interface ReturnWindowHintProps {
  issuedAt: string;
  fromDate: string;
}
export function ReturnWindowHint({
  issuedAt,
  fromDate,
}: ReturnWindowHintProps) {
  if (Date.parse(issuedAt) >= Date.parse(fromDate)) return null;
  return (
    <span title="Estimated using Cairo time. The server checks your organization’s return policy.">
      <Badge variant="warning">Outside 14-day return window</Badge>
    </span>
  );
}

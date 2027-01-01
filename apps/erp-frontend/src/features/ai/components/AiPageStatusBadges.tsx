import { Sparkles } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';

export interface AiPageStatusBadgesProps {
  readonly pendingCount: number;
  readonly pendingCountLabel: string;
}

/** Status pills rendered in the `/ai` PageHeading status slot. */
export function AiPageStatusBadges({
  pendingCount,
  pendingCountLabel,
}: AiPageStatusBadgesProps) {
  return (
    <div className="flex flex-wrap items-center gap-2">
      <Badge variant="ai">
        <Sparkles className="h-3 w-3" aria-hidden="true" />
        Central Office AI
      </Badge>
      {pendingCount > 0 ? (
        <Badge variant="warning" dot className="tabular-nums">
          {pendingCountLabel} pending{' '}
          {pendingCount === 1 ? 'approval' : 'approvals'}
        </Badge>
      ) : null}
    </div>
  );
}

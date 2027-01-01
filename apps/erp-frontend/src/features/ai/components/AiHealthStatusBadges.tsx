import { Badge } from '../../../components/ui/Badge';
import type { BrainHealth } from '../../../lib/api/brainSchemas';
import { getBrainHealthStatusMeta } from '../../../lib/formatters/brainLabels';

export interface AiHealthStatusBadgesProps {
  readonly health: BrainHealth;
}

/**
 * Plain-language Brain connectivity, database, and explanation-mode badges.
 */
export function AiHealthStatusBadges({ health }: AiHealthStatusBadgesProps) {
  const healthMeta = getBrainHealthStatusMeta(health.status);
  const dbOk = health.checks.database === 'ok';
  const llmDisabled = health.checks.llm === 'disabled';

  return (
    <div className="flex flex-wrap items-center gap-2">
      <Badge variant={healthMeta.variant} dot>
        AI Service: {healthMeta.label}
      </Badge>
      <Badge variant={dbOk ? 'success' : 'danger'}>
        {dbOk ? 'Database connected' : 'Database unavailable'}
      </Badge>
      <Badge variant="info">
        {llmDisabled
          ? 'Template explanations active'
          : 'AI explanations active'}
      </Badge>
    </div>
  );
}

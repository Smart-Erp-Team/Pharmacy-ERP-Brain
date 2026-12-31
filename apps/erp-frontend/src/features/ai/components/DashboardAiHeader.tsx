import { ArrowRight, Sparkles } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Badge } from '../../../components/ui/Badge';
import { buttonVariants } from '../../../components/ui/buttonStyles';

export interface DashboardAiHeaderProps {
  readonly filteredPendingCount: number;
  readonly pendingCountLabel: string;
  readonly approvalsHref: string | null;
  readonly aiHubHref: string | null;
}

/**
 * Clean, restrained header for the Dashboard Smart Stock Alerts surface:
 * crisp white background, subtle `--color-ai` icon well and AI badge, zero neon gradients.
 */
export function DashboardAiHeader({
  filteredPendingCount,
  pendingCountLabel,
  approvalsHref,
  aiHubHref,
}: DashboardAiHeaderProps) {
  return (
    <header className="border-border bg-surface flex flex-wrap items-center justify-between gap-3 border-b px-5 py-4">
      <div className="flex min-w-0 items-center gap-3">
        <span className="bg-ai-soft text-ai flex h-9 w-9 shrink-0 items-center justify-center rounded-md">
          <Sparkles className="h-4 w-4" strokeWidth={1.75} aria-hidden="true" />
        </span>
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            <h2 className="text-card-title text-text">Smart Stock Alerts</h2>
            <Badge variant="ai">AI Powered</Badge>
          </div>
          <p className="text-body-sm text-text-secondary mt-0.5">
            Monitors daily sales to flag medicines at risk of running out.
          </p>
        </div>
      </div>

      <div className="flex flex-wrap items-center gap-2">
        {filteredPendingCount > 0 && approvalsHref ? (
          <Link
            to={approvalsHref}
            className="focus-visible:ring-primary/30 rounded-full focus-visible:ring-2 focus-visible:outline-none"
          >
            <Badge variant="warning" dot className="tabular-nums">
              Pending Approvals ({pendingCountLabel})
            </Badge>
          </Link>
        ) : null}
        {aiHubHref ? (
          <Link
            to={aiHubHref}
            className={buttonVariants({
              variant: 'secondary',
              size: 'xs',
              className: 'whitespace-nowrap',
            })}
          >
            AI Insights
            <ArrowRight className="h-3.5 w-3.5" aria-hidden="true" />
          </Link>
        ) : null}
      </div>
    </header>
  );
}

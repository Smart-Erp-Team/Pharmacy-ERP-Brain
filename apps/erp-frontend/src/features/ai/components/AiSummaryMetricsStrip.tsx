import { Activity, Building2, CheckCircle2, ShieldCheck } from 'lucide-react';
import { useBrainInsightsQuery } from '../../../lib/api/useBrain';
import type { AiInsightsTabId } from '../hooks/useAiInsightsPage';

export interface AiSummaryMetricsStripProps {
  readonly branchId: string;
  readonly branchNameMap: ReadonlyMap<string, string>;
  readonly branchCount: number;
  readonly pendingCount: number;
  readonly pendingCountLabel: string;
  readonly activeTab: AiInsightsTabId;
  readonly onSelectTab: (tab: AiInsightsTabId) => void;
}

const TILE_BASE =
  'bg-surface flex items-start justify-between gap-3 rounded-lg border px-4 py-3.5 text-left shadow-xs transition-colors duration-150';

/** Restrained clinical summary strip for the `/ai` hub. */
export function AiSummaryMetricsStrip({
  branchId,
  branchNameMap,
  branchCount,
  pendingCount,
  pendingCountLabel,
  activeTab,
  onSelectTab,
}: AiSummaryMetricsStripProps) {
  const insightsQuery = useBrainInsightsQuery({
    branch_id: branchId || undefined,
  });
  const items = insightsQuery.data?.items;
  const totalAlerts = items ? String(items.length) : '—';
  const urgentCount = items
    ? items.filter((item) => item.severity === 'high').length
    : null;
  const scopeLabel = branchId
    ? (branchNameMap.get(branchId) ?? 'Selected branch')
    : 'All Branches';
  const scopeDetail = branchId
    ? 'Filtered branch view'
    : branchCount === 1
      ? '1 branch monitored'
      : `${branchCount} branches monitored`;

  return (
    <section
      aria-label="AI overview metrics"
      className="grid grid-cols-1 gap-3.5 sm:grid-cols-2 xl:grid-cols-4"
    >
      <button
        type="button"
        onClick={() => onSelectTab('alerts')}
        className={`${TILE_BASE} focus-visible:ring-primary/30 cursor-pointer focus-visible:ring-2 focus-visible:outline-none ${activeTab === 'alerts' ? 'border-ai/40' : 'border-border hover:border-border-strong'}`}
      >
        <div className="min-w-0">
          <p className="text-caption text-text-secondary font-medium">
            Active Alerts
          </p>
          <p className="text-metric text-text mt-1 tabular-nums">
            {totalAlerts}
          </p>
          <p className="text-caption text-text-muted mt-0.5 tabular-nums">
            {urgentCount === null
              ? 'Syncing stock signals'
              : urgentCount > 0
                ? `${urgentCount} high priority`
                : 'No urgent stockouts'}
          </p>
        </div>
        <span className="bg-ai-soft text-ai flex h-8 w-8 shrink-0 items-center justify-center rounded-md">
          <Activity className="h-4 w-4" strokeWidth={1.75} aria-hidden="true" />
        </span>
      </button>

      <button
        type="button"
        onClick={() => onSelectTab('approvals')}
        className={`${TILE_BASE} focus-visible:ring-primary/30 cursor-pointer focus-visible:ring-2 focus-visible:outline-none ${activeTab === 'approvals' ? 'border-primary/40' : 'border-border hover:border-border-strong'}`}
      >
        <div className="min-w-0">
          <p className="text-caption text-text-secondary font-medium">
            Pending Approvals
          </p>
          <p className="text-metric text-text mt-1 tabular-nums">
            {pendingCountLabel}
          </p>
          <p className="text-caption text-text-muted mt-0.5">
            {pendingCount > 0 ? 'Awaiting pharmacist review' : 'Queue is clear'}
          </p>
        </div>
        <span
          className={`flex h-8 w-8 shrink-0 items-center justify-center rounded-md ${pendingCount > 0 ? 'bg-warning-soft text-warning' : 'bg-success-soft text-success'}`}
        >
          <CheckCircle2
            className="h-4 w-4"
            strokeWidth={1.75}
            aria-hidden="true"
          />
        </span>
      </button>

      <div className={`${TILE_BASE} border-border`}>
        <div className="min-w-0">
          <p className="text-caption text-text-secondary font-medium">
            Monitored Scope
          </p>
          <p
            className="text-title text-text mt-1.5 truncate font-semibold"
            title={scopeLabel}
          >
            {scopeLabel}
          </p>
          <p className="text-caption text-text-muted mt-1 tabular-nums">
            {scopeDetail}
          </p>
        </div>
        <span className="bg-primary-soft text-primary flex h-8 w-8 shrink-0 items-center justify-center rounded-md">
          <Building2
            className="h-4 w-4"
            strokeWidth={1.75}
            aria-hidden="true"
          />
        </span>
      </div>

      <div className={`${TILE_BASE} border-border`}>
        <div className="min-w-0">
          <p className="text-caption text-text-secondary font-medium">
            Approval Policy
          </p>
          <p className="text-title text-text mt-1.5 font-semibold">
            Human-in-the-Loop
          </p>
          <p className="text-caption text-text-muted mt-1">
            Zero automatic ERP updates
          </p>
        </div>
        <span className="bg-success-soft text-success flex h-8 w-8 shrink-0 items-center justify-center rounded-md">
          <ShieldCheck
            className="h-4 w-4"
            strokeWidth={1.75}
            aria-hidden="true"
          />
        </span>
      </div>
    </section>
  );
}

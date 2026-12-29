import type { NormalizedDashboardOverview } from '../../../types/api';
import { DashboardNeedsAttentionStrip } from './DashboardNeedsAttentionStrip';

export interface DashboardOperationsSectionProps {
  readonly overview: NormalizedDashboardOverview;
  readonly salesOrdersPath: string;
  readonly salesReturnsPath: string;
  readonly canReadSales: boolean;
}

/**
 * Conditional "Needs Attention" strip for held orders and pending refunds.
 * Pending sync status now lives exclusively in the topbar WorkspaceStatusPopover.
 */
export function DashboardOperationsSection({
  overview,
  salesReturnsPath,
  canReadSales,
}: DashboardOperationsSectionProps) {
  return (
    <DashboardNeedsAttentionStrip
      overview={overview}
      salesReturnsPath={salesReturnsPath}
      canReadSales={canReadSales}
    />
  );
}

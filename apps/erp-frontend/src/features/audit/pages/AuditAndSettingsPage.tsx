import { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Select } from '../../../components/ui/Select';
import { Tabs } from '../../../components/ui/Tabs';
import { AiAuditTabPanel } from '../../../features/ai';
import { useAllBranchesQuery } from '../../../features/branches';
import {
  BatchAuditTab,
  LedgerHistoryTab,
  StorageLocationsTab,
} from '../../../features/inventory';
import { useAuth } from '../../../hooks/useAuth';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import {
  canReadBrainInsights,
  canRetrySync,
} from '../../../lib/auth/permissions';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import { SyncAuditTabPanel } from '../components/SyncAuditTabPanel';

type AuditTabId = 'sync' | 'batches' | 'ledger' | 'locations' | 'ai';

const TAB_LABELS: Readonly<Record<AuditTabId, string>> = {
  sync: 'Sync Issues & Reviews',
  batches: 'Batch Expiry & Recall Audit',
  ledger: 'Stock Movement Log',
  locations: 'Shelf Locations',
  ai: 'AI Alerts & Approvals',
};

const LABEL_TO_TAB = new Map<string, AuditTabId>([
  [TAB_LABELS.sync, 'sync'],
  [TAB_LABELS.batches, 'batches'],
  [TAB_LABELS.ledger, 'ledger'],
  [TAB_LABELS.locations, 'locations'],
  [TAB_LABELS.ai, 'ai'],
]);

function isAuditTabId(value: string | null): value is AuditTabId {
  return (
    value === 'sync' ||
    value === 'batches' ||
    value === 'ledger' ||
    value === 'locations' ||
    value === 'ai'
  );
}

export interface AuditAndSettingsPageProps {
  readonly productsPath?: string;
}

/** Cloud-only `Audit & Settings` power room mounting only the active tab panel. */
export function AuditAndSettingsPage({
  productsPath,
}: AuditAndSettingsPageProps = {}) {
  const { currentUser, runtime, hasRole, branchScope, branchIds } = useAuth();
  const [searchParams, setSearchParams] = useSearchParams();
  const canViewSync = canRetrySync(runtime, currentUser);
  const canViewLocations = hasRole('Admin');
  const canViewAi = canReadBrainInsights(runtime, currentUser);

  const availableTabs = useMemo<readonly AuditTabId[]>(() => {
    const list: AuditTabId[] = [];
    if (canViewSync) list.push('sync');
    list.push('batches', 'ledger');
    if (canViewLocations) list.push('locations');
    if (canViewAi) list.push('ai');
    return list;
  }, [canViewAi, canViewLocations, canViewSync]);

  const rawTab = searchParams.get('tab');
  const activeTab: AuditTabId =
    isAuditTabId(rawTab) && availableTabs.includes(rawTab) ? rawTab : 'batches';

  const needsBranches =
    activeTab === 'ledger' || activeTab === 'locations' || activeTab === 'ai';
  const branchesQuery = useAllBranchesQuery(
    { include_inactive: true },
    { enabled: needsBranches }
  );
  const allowedBranches = useMemo(() => {
    const all = branchesQuery.data ?? [];
    if (branchScope === 'ALL') return all;
    const allowed = new Set(branchIds);
    return all.filter((b) => allowed.has(b.branch_id));
  }, [branchIds, branchScope, branchesQuery.data]);

  const [selectedBranchId, setSelectedBranchId] = useState('');
  const effectiveBranchId = allowedBranches.some(
    (b) => b.branch_id === selectedBranchId
  )
    ? selectedBranchId
    : (allowedBranches.find((b) => b.is_active)?.branch_id ??
      allowedBranches[0]?.branch_id ??
      '');

  const branchOptions = useMemo(
    () =>
      allowedBranches.map((branch) => ({
        value: branch.branch_id,
        label: formatBranchLabel(branch),
      })),
    [allowedBranches]
  );

  const branchesError =
    needsBranches && branchesQuery.isError
      ? queryErrorFeedback(branchesQuery.error, {
          fallbackTitle: 'Unable to load branches',
          fallbackMessage: 'Could not load the branch list.',
        })
      : null;

  const handleTabChange = (label: string) => {
    const nextTab = LABEL_TO_TAB.get(label);
    if (!nextTab || !availableTabs.includes(nextTab)) return;
    const next = new URLSearchParams(searchParams);
    next.set('tab', nextTab);
    setSearchParams(next, { replace: true });
  };

  return (
    <div className="flex flex-col gap-5">
      <PageHeading
        eyebrow="Central Office"
        title="Audit & Settings"
        description="Review offline sync issues, expiry and recall batches, stock movement history, branch shelf locations, and AI alerts & approvals."
      />

      <Tabs
        labels={availableTabs.map((id) => TAB_LABELS[id])}
        activeLabel={TAB_LABELS[activeTab]}
        onChange={handleTabChange}
      />

      {activeTab === 'sync' && canViewSync ? <SyncAuditTabPanel /> : null}
      {activeTab === 'batches' ? <BatchAuditTab /> : null}

      {activeTab === 'ledger' ? (
        <div className="flex flex-col gap-4">
          <Alert variant="info" title="View-only stock history">
            To reverse an entry, open Stock History on the Branch Terminal.
          </Alert>
          {branchesError ? (
            <ErrorAlert
              title={branchesError.title}
              error={branchesError}
              isRetrying={branchesQuery.isFetching}
              onRetry={
                branchesError.isRetryable
                  ? () => void branchesQuery.refetch()
                  : undefined
              }
            />
          ) : null}
          {branchOptions.length > 0 ? (
            <div className="w-full max-w-xs">
              <Select
                label="Branch"
                options={branchOptions}
                value={effectiveBranchId}
                onChange={(event) => setSelectedBranchId(event.target.value)}
              />
            </div>
          ) : null}
          <LedgerHistoryTab branchId={effectiveBranchId} />
        </div>
      ) : null}

      {activeTab === 'locations' && canViewLocations ? (
        <div className="flex flex-col gap-4">
          {branchesError ? (
            <ErrorAlert
              title={branchesError.title}
              error={branchesError}
              isRetrying={branchesQuery.isFetching}
              onRetry={
                branchesError.isRetryable
                  ? () => void branchesQuery.refetch()
                  : undefined
              }
            />
          ) : null}
          {branchOptions.length > 0 ? (
            <div className="w-full max-w-xs">
              <Select
                label="Branch"
                options={branchOptions}
                value={effectiveBranchId}
                onChange={(event) => setSelectedBranchId(event.target.value)}
              />
            </div>
          ) : null}
          <StorageLocationsTab
            branchId={effectiveBranchId}
            isBranchesLoading={branchesQuery.isPending}
          />
        </div>
      ) : null}

      {activeTab === 'ai' && canViewAi ? (
        <div className="flex flex-col gap-4">
          {branchesError ? (
            <ErrorAlert
              title={branchesError.title}
              error={branchesError}
              isRetrying={branchesQuery.isFetching}
              onRetry={
                branchesError.isRetryable
                  ? () => void branchesQuery.refetch()
                  : undefined
              }
            />
          ) : null}
          <AiAuditTabPanel
            branches={allowedBranches}
            productsPath={productsPath}
          />
        </div>
      ) : null}
    </div>
  );
}

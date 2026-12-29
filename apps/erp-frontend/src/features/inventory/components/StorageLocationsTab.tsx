import { Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { EmptyState } from '../../../components/ui/EmptyState';
import { Select } from '../../../components/ui/Select';
import { Toggle } from '../../../components/ui/Toggle';
import {
  LOCATION_SELLABLE_OPTIONS,
  parseSellableFilter,
  useStorageLocationsState,
} from '../hooks/useInventoryBranchState';
import { InventoryTabLoadingState } from './InventoryTabLoadingState';
import { LocationFormModal } from './LocationFormModal';
import { StorageLocationsTableSection } from './StorageLocationsTableSection';

export interface StorageLocationsTabProps {
  branchId: string;
  isBranchesLoading?: boolean;
}

export function StorageLocationsTab({
  branchId,
  isBranchesLoading = false,
}: StorageLocationsTabProps) {
  const state = useStorageLocationsState(branchId);
  const missingBranch = !branchId.trim();
  const hasFilters = state.sellableFilter !== 'ALL' || state.includeInactive;
  const clearFilters = () => {
    state.setSellableFilter('ALL');
    state.setIncludeInactive(false);
  };

  if (isBranchesLoading || missingBranch) {
    return (
      <Card>
        <CardHeader title="Storage Locations" />
        {isBranchesLoading ? (
          <div className="p-4">
            <InventoryTabLoadingState showSkeleton label="Loading branches" />
          </div>
        ) : (
          <EmptyState
            title="Select a branch"
            description="Choose an accessible branch to view or manage storage locations."
          />
        )}
      </Card>
    );
  }

  return (
    <Card>
      <CardHeader
        title="Storage Locations"
        description="Manage sellable shelves, quarantine cages, damaged bays, and scrap bins for this branch."
        action={
          state.canWrite ? (
            <Button
              disabled={missingBranch}
              leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
              onClick={state.openCreateModal}
            >
              Add Location
            </Button>
          ) : undefined
        }
      />

      <div className="border-border bg-background/40 flex flex-wrap items-end gap-4 border-b px-5 py-3.5">
        <div className="w-full sm:w-56">
          <Select
            label="Sellable filter"
            options={LOCATION_SELLABLE_OPTIONS}
            value={state.sellableFilter}
            onChange={(e) =>
              state.setSellableFilter(parseSellableFilter(e.target.value))
            }
          />
        </div>
        <div className="pb-1.5">
          <Toggle
            label="Include inactive"
            checked={state.includeInactive}
            onChange={state.setIncludeInactive}
          />
        </div>
        {hasFilters ? <ClearFiltersButton onClick={clearFilters} /> : null}
      </div>

      {state.readOnlyNotice ? (
        <div className="border-border border-b px-4 py-3">
          <Alert variant="info" title={state.readOnlyNotice.title}>
            {state.readOnlyNotice.message}
          </Alert>
        </div>
      ) : null}

      <StorageLocationsTableSection
        state={state}
        hasFilters={hasFilters}
        onClearFilters={clearFilters}
      />

      {state.modal.open ? (
        <LocationFormModal
          key={state.modal.location?.location_id ?? 'new'}
          open
          branchId={branchId}
          location={state.modal.location}
          onClose={state.closeModal}
        />
      ) : null}
    </Card>
  );
}

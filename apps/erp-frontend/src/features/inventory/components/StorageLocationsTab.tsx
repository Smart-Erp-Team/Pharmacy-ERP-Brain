import { Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Pagination } from '../../../components/ui/Pagination';
import { Select } from '../../../components/ui/Select';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import { Toggle } from '../../../components/ui/Toggle';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import {
  LOCATION_SELLABLE_OPTIONS,
  parseSellableFilter,
  useStorageLocationsState,
} from '../hooks/useInventoryBranchState';
import { InventoryTabLoadingState } from './InventoryTabLoadingState';
import { LocationFormModal } from './LocationFormModal';
import { LocationTableRow } from './LocationTableRow';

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
      <div className="flex flex-col gap-4 p-4">
        {state.readOnlyNotice ? (
          <Alert variant="info" title={state.readOnlyNotice.title}>
            {state.readOnlyNotice.message}
          </Alert>
        ) : null}

        <div className="border-border bg-background/40 -mx-4 -mt-4 flex flex-wrap items-end gap-4 border-b px-5 py-3.5">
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
        </div>

        {state.isLoading ? (
          <InventoryTabLoadingState
            showSkeleton={state.showInitialSkeleton}
            label="Loading storage locations"
          />
        ) : state.isError ? (
          <ErrorAlert
            title="Could not load storage locations"
            error={
              state.errorMessage
                ? { message: state.errorMessage, supportRef: state.supportRef }
                : null
            }
            onRetry={state.retry}
          />
        ) : (
          <UpdatingSurface
            isUpdating={state.isUpdating}
            className="flex flex-col gap-4"
          >
            {state.locations.length === 0 ? (
              <EmptyState
                title="No storage locations found"
                description="No locations match your current filter criteria."
              />
            ) : (
              <>
                <Table>
                  <TableHeader>
                    <TableRow>
                      <TableHead>Code</TableHead>
                      <TableHead>Name</TableHead>
                      <TableHead>Type</TableHead>
                      <TableHead>Sellable</TableHead>
                      <TableHead>Status</TableHead>
                      {state.canWrite ? (
                        <TableHead alignRight>Actions</TableHead>
                      ) : null}
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {state.locations.map((location) => (
                      <LocationTableRow
                        key={location.location_id}
                        location={location}
                        canWrite={state.canWrite}
                        isToggling={state.togglingIds.includes(
                          location.location_id
                        )}
                        onEdit={state.openEditModal}
                        onToggleActive={state.handleToggleActive}
                      />
                    ))}
                  </TableBody>
                </Table>
                <Pagination {...state.paginationProps} />
              </>
            )}
          </UpdatingSurface>
        )}
      </div>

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

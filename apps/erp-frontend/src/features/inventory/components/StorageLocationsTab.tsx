import { Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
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
}

export function StorageLocationsTab({ branchId }: StorageLocationsTabProps) {
  const state = useStorageLocationsState(branchId);

  return (
    <Card>
      <CardHeader
        title="Storage Locations"
        description="Manage sellable shelves, quarantine cages, damaged bays, and scrap bins for this branch."
        action={
          state.canWrite ? (
            <Button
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

        <div className="flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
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
          <Toggle
            label="Include inactive"
            checked={state.includeInactive}
            onChange={state.setIncludeInactive}
          />
        </div>

        {state.isLoading ? (
          <InventoryTabLoadingState
            showSkeleton={state.showInitialSkeleton}
            label="Loading storage locations"
          />
        ) : state.isError ? (
          <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <Alert
              variant="danger"
              supportRef={state.supportRef}
              title="Could not load storage locations"
            >
              Unable to load storage locations for this branch.
            </Alert>
            <Button variant="secondary" onClick={state.retry}>
              Retry
            </Button>
          </div>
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

import { Button } from '../../../components/ui/Button';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Pagination } from '../../../components/ui/Pagination';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import { TableCardFooter } from '../../../components/ui/TableCardFooter';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import type { useStorageLocationsState } from '../hooks/useInventoryBranchState';
import { InventoryTabLoadingState } from './InventoryTabLoadingState';
import { LocationTableRow } from './LocationTableRow';

export interface StorageLocationsTableSectionProps {
  readonly state: ReturnType<typeof useStorageLocationsState>;
  readonly hasFilters: boolean;
  readonly onClearFilters: () => void;
}

export function StorageLocationsTableSection({
  state,
  hasFilters,
  onClearFilters,
}: StorageLocationsTableSectionProps) {
  if (state.isLoading) {
    return (
      <InventoryTabLoadingState
        showSkeleton={state.showInitialSkeleton}
        label="Loading storage locations"
        className="p-4"
      />
    );
  }
  if (state.isError) {
    return (
      <div className="p-4">
        <ErrorAlert
          title="Could not load storage locations"
          error={state.errorFeedback}
          isRetrying={state.isRetrying}
          onRetry={state.retry}
        />
      </div>
    );
  }
  return (
    <UpdatingSurface isUpdating={state.isUpdating}>
      {state.locations.length === 0 ? (
        <EmptyState
          title="No storage locations found"
          description={
            hasFilters
              ? 'No locations match your current filter criteria.'
              : 'Add a storage location to organize shelves and quarantine areas for this branch.'
          }
          action={
            hasFilters ? (
              <Button variant="secondary" onClick={onClearFilters}>
                Clear filters
              </Button>
            ) : state.canWrite ? (
              <Button variant="secondary" onClick={state.openCreateModal}>
                Add Location
              </Button>
            ) : undefined
          }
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
                  isToggling={state.togglingIds.includes(location.location_id)}
                  onEdit={state.openEditModal}
                  onToggleActive={state.handleToggleActive}
                />
              ))}
            </TableBody>
          </Table>
          <TableCardFooter>
            <Pagination {...state.paginationProps} />
          </TableCardFooter>
        </>
      )}
    </UpdatingSurface>
  );
}

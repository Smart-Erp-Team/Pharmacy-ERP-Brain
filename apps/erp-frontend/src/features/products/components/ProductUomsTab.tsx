import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Skeleton } from '../../../components/ui/Skeleton';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import type { Product } from '../../../types/api';
import { useProductUomsTab } from '../hooks/useProductUomsTab';
import { ProductUomFormModal } from './ProductUomFormModal';
import { ProductUomTableRow } from './ProductUomTableRow';

export interface ProductUomsTabProps {
  product: Product;
  canWriteOverride?: boolean;
}

export function ProductUomsTab({
  product,
  canWriteOverride = true,
}: ProductUomsTabProps) {
  const {
    runtime,
    canWrite,
    uomsQuery,
    uoms,
    hasBaseUom,
    togglingIds,
    modal,
    openCreateModal,
    openEditModal,
    closeModal,
    toggleActive,
  } = useProductUomsTab(product, canWriteOverride);

  const addBtn = (
    <Button
      variant="primary"
      leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
      onClick={openCreateModal}
    >
      Add unit
    </Button>
  );

  return (
    <Card>
      <CardHeader
        title="Units & Pricing"
        description="Selling units, pack sizes, and POS prices. Deactivate unused units instead of deleting."
        action={canWrite ? addBtn : undefined}
      />
      {!canWrite && (
        <div className="border-border border-b px-5 py-3">
          <Alert variant="info">
            {runtime === 'BranchLocal'
              ? 'Unit changes can only be made from Central Office.'
              : 'Read-only access — unit changes require Admin or Pharmacist inventory write access at Central Office.'}
          </Alert>
        </div>
      )}
      {uomsQuery.isError ? (
        <div className="p-5">
          <ErrorAlert
            title="Could not load units of measure"
            error={queryErrorFeedback(uomsQuery.error, {
              fallbackTitle: 'Could not load units of measure',
              fallbackMessage: 'Unable to load units of measure.',
              notFoundTitle: 'Product not found',
            })}
            isRetrying={uomsQuery.isFetching}
            onRetry={() => void uomsQuery.refetch()}
          />
        </div>
      ) : uomsQuery.isLoading ? (
        <div
          role="status"
          aria-busy="true"
          aria-label="Loading units of measure"
          className="flex flex-col gap-2 p-4"
        >
          {[0, 1, 2].map((r) => (
            <Skeleton key={r} className="h-10 w-full" />
          ))}
        </div>
      ) : uoms.length === 0 ? (
        <EmptyState
          title="No units of measure found"
          description="Add a unit of measure to configure conversions and sale pricing."
          action={
            canWrite ? (
              <Button
                variant="secondary"
                leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
                onClick={openCreateModal}
              >
                Add unit
              </Button>
            ) : undefined
          }
        />
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Unit code</TableHead>
              <TableHead>Display name</TableHead>
              <TableHead>Base unit</TableHead>
              <TableHead numeric>Units inside</TableHead>
              <TableHead>Settings</TableHead>
              <TableHead numeric>Sale unit price</TableHead>
              <TableHead>Status</TableHead>
              {canWrite && <TableHead alignRight>Actions</TableHead>}
            </TableRow>
          </TableHeader>
          <TableBody>
            {uoms.map((uom) => (
              <ProductUomTableRow
                key={uom.product_uom_id}
                uom={uom}
                canWrite={canWrite}
                isToggling={togglingIds.includes(uom.product_uom_id)}
                onToggleActive={(item, next) => void toggleActive(item, next)}
                onEdit={openEditModal}
              />
            ))}
          </TableBody>
        </Table>
      )}
      <ProductUomFormModal
        open={canWrite && modal.open}
        productId={product.product_id}
        uom={modal.uom}
        existingUoms={uoms}
        canWrite={canWrite}
        hasBaseUom={hasBaseUom}
        onClose={closeModal}
      />
    </Card>
  );
}

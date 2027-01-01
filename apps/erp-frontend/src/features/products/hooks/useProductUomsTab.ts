import { getServerSupportTraceId } from '../../../lib/api/errorFormatting';
import { useRef, useState } from 'react';
import { toast } from '../../../lib/toast';
import { useAuth } from '../../../hooks/useAuth';
import type { Product, ProductUom } from '../../../types/api';
import { formatCatalogMutationError } from '../schemas/catalogErrorMapper';
import { usePatchProductUomMutation } from './useCatalogMutations';
import { useProductUomsQuery } from './useCatalogQueries';

export function useProductUomsTab(product: Product, parentCanWrite = true) {
  const { hasAnyRole, can, runtime } = useAuth();
  const canWrite =
    parentCanWrite &&
    hasAnyRole(['Admin', 'Pharmacist']) &&
    can('inventory:write') &&
    runtime === 'Cloud';
  const uomsQuery = useProductUomsQuery(product.product_id, {
    include_inactive: true,
  });
  const patchMutation = usePatchProductUomMutation();
  const [togglingIds, setTogglingIds] = useState<string[]>([]);
  const togglingIdsRef = useRef<Set<string>>(new Set());
  const [modal, setModal] = useState<{
    open: boolean;
    uom: ProductUom | null;
  }>({ open: false, uom: null });
  const uoms = uomsQuery.data ?? [];
  const hasBaseUom = (uomsQuery.isSuccess ? uoms : product.uoms).some(
    (u) => u.is_base && u.is_active
  );

  const toggleActive = async (uom: ProductUom, next: boolean) => {
    const id = uom.product_uom_id;
    if (uom.is_base || !canWrite || togglingIdsRef.current.has(id)) return;
    togglingIdsRef.current.add(id);
    setTogglingIds((p) => (p.includes(id) ? p : [...p, id]));
    try {
      await patchMutation.mutateAsync({
        productId: product.product_id,
        uomId: id,
        payload: { is_active: next },
      });
      toast.success(
        `UOM "${uom.uom_code}" marked ${next ? 'active' : 'inactive'}`
      );
    } catch (err) {
      toast.error(
        formatCatalogMutationError(err, 'Unable to update UOM status.'),
        {
          supportRef: getServerSupportTraceId(err),
        }
      );
    } finally {
      togglingIdsRef.current.delete(id);
      setTogglingIds((p) => p.filter((x) => x !== id));
    }
  };

  return {
    runtime,
    canWrite,
    uomsQuery,
    uoms,
    hasBaseUom,
    togglingIds,
    modal,
    openCreateModal: () => setModal({ open: true, uom: null }),
    openEditModal: (uom: ProductUom) => setModal({ open: true, uom }),
    closeModal: () => setModal({ open: false, uom: null }),
    toggleActive,
  };
}

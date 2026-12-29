import { useMemo, useState } from 'react';
import type {
  BrainActionProposal,
  BrainUpsertReorderRuleRecommendation,
} from '../../../lib/api/brainSchemas';
import { useProductsPageLookupQuery } from '../../../lib/api/catalogLookup';
import { useBrainAccess } from '../../../lib/api/useBrain';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import type { Branch, Product } from '../../../types/api';

export type AiAuditSubView = 'approvals' | 'alerts';

export interface AiAuditModalTarget {
  readonly proposal?: BrainActionProposal | null;
  readonly recommendation?: BrainUpsertReorderRuleRecommendation | null;
  readonly product: Product | null;
  readonly branchLabel: string | null;
}

export function useAiAuditTab(branches: readonly Branch[]) {
  const access = useBrainAccess();
  const [subView, setSubView] = useState<AiAuditSubView>('approvals');
  const [selectedBranchId, setSelectedBranchId] = useState('');
  const [modalTarget, setModalTarget] = useState<AiAuditModalTarget | null>(
    null
  );

  const productsQuery = useProductsPageLookupQuery(
    { page: 1, page_size: 100 },
    { enabled: access.isOnline }
  );

  const productMap = useMemo(() => {
    const map = new Map<string, Product>();
    for (const product of productsQuery.data?.items ?? []) {
      map.set(product.product_id, product);
    }
    return map;
  }, [productsQuery.data?.items]);

  const branchNameMap = useMemo(() => {
    const map = new Map<string, string>();
    for (const branch of branches) {
      map.set(branch.branch_id, formatBranchLabel(branch));
    }
    return map;
  }, [branches]);

  const branchOptions = useMemo(
    () => [
      { value: '', label: 'All branches' },
      ...branches.map((branch) => ({
        value: branch.branch_id,
        label: formatBranchLabel(branch),
      })),
    ],
    [branches]
  );

  const effectiveBranchId =
    selectedBranchId &&
    branches.some((branch) => branch.branch_id === selectedBranchId)
      ? selectedBranchId
      : '';

  return {
    subView,
    setSubView,
    effectiveBranchId,
    setSelectedBranchId,
    branchOptions,
    branchNameMap,
    productMap,
    allowLookupFallback: !productsQuery.isPending,
    modalTarget,
    openProposalModal: (
      proposal: BrainActionProposal,
      product: Product | null,
      branchLabel: string | null
    ) => setModalTarget({ proposal, product, branchLabel }),
    openRecommendationModal: (
      recommendation: BrainUpsertReorderRuleRecommendation,
      product: Product | null,
      branchLabel: string | null
    ) => setModalTarget({ recommendation, product, branchLabel }),
    closeModal: () => setModalTarget(null),
  };
}

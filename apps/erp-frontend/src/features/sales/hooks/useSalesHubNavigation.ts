import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';

export type SalesHubTabKey = 'completed' | 'held' | 'returns';

export const SALES_HUB_TAB_LABELS: Record<SalesHubTabKey, string> = {
  completed: 'Completed Sales',
  held: 'Held & Cancelled',
  returns: 'Returns & Refunds',
};

export const SALES_HUB_TAB_LIST = [
  SALES_HUB_TAB_LABELS.completed,
  SALES_HUB_TAB_LABELS.held,
  SALES_HUB_TAB_LABELS.returns,
] as const;

function parseTabParam(
  raw: string | null,
  fallback: SalesHubTabKey
): SalesHubTabKey {
  if (raw === 'completed' || raw === 'held' || raw === 'returns') {
    return raw;
  }
  return fallback;
}

export function useSalesHubNavigation(
  defaultTab: SalesHubTabKey,
  canCreateReturn: boolean
) {
  const [searchParams, setSearchParams] = useSearchParams();
  const [manualCreateOpen, setManualCreateOpen] = useState(false);

  const urlInvoiceId = searchParams.get('invoiceId')?.trim() ?? '';
  const activeTab = urlInvoiceId
    ? 'returns'
    : parseTabParam(searchParams.get('tab'), defaultTab);
  const isCreateOpen =
    canCreateReturn && (Boolean(urlInvoiceId) || manualCreateOpen);

  const switchTab = (tab: SalesHubTabKey) => {
    setSearchParams(
      (prev) => {
        const next = new URLSearchParams(prev);
        next.set('tab', tab);
        if (tab !== 'returns') next.delete('invoiceId');
        return next;
      },
      { replace: true }
    );
  };

  const openReturnForInvoice = (invoiceId: string) => {
    setSearchParams(
      (prev) => {
        const next = new URLSearchParams(prev);
        next.set('tab', 'returns');
        next.set('invoiceId', invoiceId);
        return next;
      },
      { replace: true }
    );
    setManualCreateOpen(true);
  };

  const clearInvoiceIdPreservingTab = () => {
    setSearchParams(
      (prev) => {
        const next = new URLSearchParams(prev);
        next.delete('invoiceId');
        next.set('tab', 'returns');
        return next;
      },
      { replace: true }
    );
  };

  return {
    activeTab,
    urlInvoiceId,
    isCreateOpen,
    openManualCreate: () => setManualCreateOpen(true),
    switchTab,
    openReturnForInvoice,
    handleClearInvoice: () => {
      if (urlInvoiceId) clearInvoiceIdPreservingTab();
      setManualCreateOpen(true);
    },
    handleCloseCreate: () => {
      setManualCreateOpen(false);
      if (urlInvoiceId) clearInvoiceIdPreservingTab();
    },
  };
}

import { FileText } from 'lucide-react';
import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';

export interface SalesInvoicesTableEmptyStateProps {
  hasActiveFilters: boolean;
  onClearFilters: () => void;
}

export function SalesInvoicesTableEmptyState({
  hasActiveFilters,
  onClearFilters,
}: SalesInvoicesTableEmptyStateProps) {
  return (
    <EmptyState
      icon={<FileText className="h-5 w-5" aria-hidden="true" />}
      title={
        hasActiveFilters
          ? 'No matching sales invoices'
          : 'No sales invoices yet'
      }
      description={
        hasActiveFilters
          ? 'Try clearing or adjusting your invoice search, branch, status, or date filters.'
          : 'Completed POS sales orders will appear here as issued invoices.'
      }
      action={
        hasActiveFilters ? (
          <Button variant="secondary" onClick={onClearFilters}>
            Clear filters
          </Button>
        ) : undefined
      }
    />
  );
}

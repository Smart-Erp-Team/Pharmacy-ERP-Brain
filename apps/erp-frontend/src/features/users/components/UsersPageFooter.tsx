import { Pagination } from '../../../components/ui/Pagination';
import { TableCardFooter } from '../../../components/ui/TableCardFooter';

export interface UsersPageFooterProps {
  readonly isLoaded: boolean;
  readonly hasClientSearch: boolean;
  readonly canQueryUsers: boolean;
  readonly filteredCount: number;
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number | null;
  readonly hasNextPage: boolean;
  readonly isPlaceholderData: boolean;
  readonly onPageChange: (page: number) => void;
}

export function UsersPageFooter({
  isLoaded,
  hasClientSearch,
  canQueryUsers,
  filteredCount,
  page,
  pageSize,
  totalCount,
  hasNextPage,
  isPlaceholderData,
  onPageChange,
}: UsersPageFooterProps) {
  if (!isLoaded) return null;
  if (hasClientSearch) {
    return (
      <TableCardFooter className="text-body-sm text-text-secondary tabular-nums">
        {hasNextPage
          ? `Showing ${filteredCount} matching accounts from the first ${pageSize}. Refine your search or filter by branch.`
          : `Showing ${filteredCount} matching ${filteredCount === 1 ? 'account' : 'accounts'}.`}
      </TableCardFooter>
    );
  }
  const showPagination =
    canQueryUsers && (filteredCount > 0 || page > 1 || hasNextPage);
  if (!showPagination) return null;
  return (
    <TableCardFooter>
      <Pagination
        page={page}
        pageSize={pageSize}
        itemCount={totalCount}
        hasNextPage={hasNextPage}
        isDisabled={isPlaceholderData}
        onPageChange={onPageChange}
      />
    </TableCardFooter>
  );
}

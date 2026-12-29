import { useMemo, useState } from 'react';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import { FolderTree, Plus, Search } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { Input } from '../../../components/ui/Input';
import { Skeleton } from '../../../components/ui/Skeleton';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import type { ProductCategory } from '../../../types/api';
import {
  categoryParents,
  filterCategoryTree,
  type CategoryTreeNode as CategoryTreeNodeModel,
} from '../schemas/categorySchema';
import { CategoryTreeNode } from './CategoryTreeNode';

export interface CategoryTreePanelProps {
  nodes: readonly CategoryTreeNodeModel[];
  selectedCategoryId: string;
  includeInactive: boolean;
  canWriteCatalog: boolean;
  isLoading: boolean;
  errorMessage: string | null;
  errorFeedback?: ErrorFeedback | null;
  isRetrying?: boolean;
  supportRef?: string;
  onRetry: () => void;
  onSelectCategory: (categoryId: string) => void;
  onAddCategory: () => void;
  onEditCategory: (category: ProductCategory) => void;
}

export function CategoryTreePanel({
  nodes,
  selectedCategoryId,
  includeInactive,
  canWriteCatalog,
  isLoading,
  errorMessage,
  errorFeedback,
  isRetrying = false,
  supportRef,
  onRetry,
  onSelectCategory,
  onAddCategory,
  onEditCategory,
}: CategoryTreePanelProps) {
  const [searchQuery, setSearchQuery] = useState('');
  const debouncedSearchQuery = useDebouncedValue(
    searchQuery,
    DEFAULT_DEBOUNCE_DELAY_MS
  );
  const [collapsedIds, setCollapsedIds] = useState<ReadonlySet<string>>(
    new Set()
  );
  const { filteredNodes, matchedAncestors } = useMemo(
    () => filterCategoryTree(nodes, debouncedSearchQuery),
    [nodes, debouncedSearchQuery]
  );
  const { parents, ancestors: selectedAncestors } = useMemo(
    () => categoryParents(filteredNodes, selectedCategoryId),
    [filteredNodes, selectedCategoryId]
  );
  const ancestors = useMemo(
    () => new Set([...selectedAncestors, ...matchedAncestors]),
    [matchedAncestors, selectedAncestors]
  );
  const collapsed = new Set(
    [...collapsedIds].filter((id) => parents.has(id) && !ancestors.has(id))
  );
  const foldable = new Set([...parents].filter((id) => !ancestors.has(id)));
  const hasSearch = debouncedSearchQuery.trim().length > 0;
  function toggle(id: string) {
    const next = new Set(collapsed);
    if (!next.delete(id)) next.add(id);
    setCollapsedIds(next);
  }
  return (
    <Card className="lg:sticky lg:top-[84px] lg:max-h-[calc(100vh-110px)] lg:overflow-y-auto">
      <CardHeader
        title="Categories"
        description="Click a category to filter products, or click again to clear."
        action={
          canWriteCatalog ? (
            <Button
              variant="secondary"
              size="sm"
              leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
              onClick={onAddCategory}
            >
              Add category
            </Button>
          ) : undefined
        }
      />

      {errorFeedback || errorMessage ? (
        <div className="p-4">
          <ErrorAlert
            title="Could not load categories"
            error={
              errorFeedback ??
              (errorMessage ? { message: errorMessage, supportRef } : null)
            }
            isRetrying={isRetrying}
            onRetry={onRetry}
          />
        </div>
      ) : isLoading ? (
        <div
          role="status"
          aria-busy="true"
          aria-label="Loading categories"
          className="flex flex-col gap-2 p-4"
        >
          {[0, 1, 2, 3].map((row) => (
            <Skeleton key={row} className="h-10 w-full" />
          ))}
        </div>
      ) : nodes.length === 0 ? (
        <EmptyState
          icon={<FolderTree className="h-5 w-5" aria-hidden="true" />}
          title={includeInactive ? 'No categories yet' : 'No active categories'}
          description={
            includeInactive
              ? 'Create a category to organize catalog products.'
              : 'Enable inactive items to inspect archived categories, or add a new category.'
          }
          action={
            canWriteCatalog ? (
              <Button variant="secondary" size="sm" onClick={onAddCategory}>
                Add category
              </Button>
            ) : undefined
          }
        />
      ) : (
        <>
          <div className="border-border border-b px-3 py-2.5">
            <Input
              clearable
              label="Search categories"
              placeholder="Filter by name or code..."
              leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
              value={searchQuery}
              onClear={() => setSearchQuery('')}
              onChange={(event) => setSearchQuery(event.target.value)}
            />
          </div>
          {parents.size > 0 && (
            <div className="flex justify-end px-3 pt-2">
              <Button
                variant="ghost"
                size="sm"
                className="text-[11px]"
                disabled={parents.size === ancestors.size}
                onClick={() =>
                  setCollapsedIds(collapsed.size ? new Set() : foldable)
                }
              >
                {collapsed.size ? 'Expand all' : 'Collapse all'}
              </Button>
            </div>
          )}
          {filteredNodes.length === 0 ? (
            <EmptyState
              icon={<FolderTree className="h-5 w-5" aria-hidden="true" />}
              title="No matching categories"
              description={
                hasSearch
                  ? `No categories match "${debouncedSearchQuery.trim()}".`
                  : 'Try adjusting your search.'
              }
              action={
                <Button
                  variant="secondary"
                  size="sm"
                  onClick={() => setSearchQuery('')}
                >
                  Clear search
                </Button>
              }
            />
          ) : (
            <ul
              aria-label="Product categories"
              className="flex flex-col gap-1 p-3"
            >
              {filteredNodes.map((node) => (
                <CategoryTreeNode
                  key={node.category.category_id}
                  node={node}
                  collapsed={collapsed}
                  ancestors={ancestors}
                  onToggle={toggle}
                  selectedCategoryId={selectedCategoryId}
                  canWriteCatalog={canWriteCatalog}
                  onSelectCategory={onSelectCategory}
                  onEditCategory={onEditCategory}
                />
              ))}
            </ul>
          )}
        </>
      )}
    </Card>
  );
}

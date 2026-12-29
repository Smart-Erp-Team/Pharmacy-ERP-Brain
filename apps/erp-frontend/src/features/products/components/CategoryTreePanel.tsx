import { useMemo, useState } from 'react';
import { FolderTree, Plus } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Skeleton } from '../../../components/ui/Skeleton';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../hooks/useDebouncedValue';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import type { ProductCategory } from '../../../types/api';
import {
  categoryParents,
  filterCategoryTree,
  type CategoryTreeNode as CategoryTreeNodeModel,
} from '../schemas/categorySchema';
import { CategoryTreeListSection } from './CategoryTreeListSection';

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

export function CategoryTreePanel(props: CategoryTreePanelProps) {
  const { nodes, selectedCategoryId, includeInactive, canWriteCatalog } = props;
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
  const toggle = (id: string) => {
    const next = new Set(collapsed);
    if (!next.delete(id)) next.add(id);
    setCollapsedIds(next);
  };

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
              onClick={props.onAddCategory}
            >
              Add category
            </Button>
          ) : undefined
        }
      />
      {props.errorFeedback || props.errorMessage ? (
        <div className="p-4">
          <ErrorAlert
            title="Could not load categories"
            error={
              props.errorFeedback ??
              (props.errorMessage
                ? { message: props.errorMessage, supportRef: props.supportRef }
                : null)
            }
            isRetrying={props.isRetrying ?? false}
            onRetry={props.onRetry}
          />
        </div>
      ) : props.isLoading ? (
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
              <Button
                variant="secondary"
                size="sm"
                onClick={props.onAddCategory}
              >
                Add category
              </Button>
            ) : undefined
          }
        />
      ) : (
        <CategoryTreeListSection
          searchQuery={searchQuery}
          debouncedSearchQuery={debouncedSearchQuery}
          filteredNodes={filteredNodes}
          parents={parents}
          ancestors={ancestors}
          collapsed={collapsed}
          foldable={foldable}
          selectedCategoryId={selectedCategoryId}
          canWriteCatalog={canWriteCatalog}
          onSearchChange={setSearchQuery}
          onToggleAll={setCollapsedIds}
          onToggleNode={toggle}
          onSelectCategory={props.onSelectCategory}
          onEditCategory={props.onEditCategory}
        />
      )}
    </Card>
  );
}

import { useState } from 'react';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { FolderTree, Plus } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { Skeleton } from '../../../components/ui/Skeleton';
import type { ProductCategory } from '../../../types/api';
import {
  categoryParents,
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
  supportRef,
  onRetry,
  onSelectCategory,
  onAddCategory,
  onEditCategory,
}: CategoryTreePanelProps) {
  const [collapsedIds, setCollapsedIds] = useState<ReadonlySet<string>>(
    new Set()
  );
  const { parents, ancestors } = categoryParents(nodes, selectedCategoryId);
  const collapsed = new Set(
    [...collapsedIds].filter((id) => parents.has(id) && !ancestors.has(id))
  );
  if (collapsed.size !== collapsedIds.size) setCollapsedIds(collapsed);
  const foldable = new Set([...parents].filter((id) => !ancestors.has(id)));
  function toggle(id: string) {
    const next = new Set(collapsed);
    if (!next.delete(id)) next.add(id);
    setCollapsedIds(next);
  }
  return (
    <Card>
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

      {errorMessage ? (
        <div className="p-4">
          <ErrorAlert
            title="Could not load categories"
            error={{ message: errorMessage, supportRef }}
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
          <ul
            aria-label="Product categories"
            className="flex flex-col gap-1 p-3"
          >
            {nodes.map((node) => (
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
        </>
      )}
    </Card>
  );
}

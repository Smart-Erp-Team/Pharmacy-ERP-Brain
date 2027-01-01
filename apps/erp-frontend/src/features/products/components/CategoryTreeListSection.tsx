import { FolderTree, Search } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { EmptyState } from '../../../components/ui/EmptyState';
import { Input } from '../../../components/ui/Input';
import type { ProductCategory } from '../../../types/api';
import type { CategoryTreeNode as CategoryTreeNodeModel } from '../schemas/categorySchema';
import { CategoryTreeNode } from './CategoryTreeNode';

export interface CategoryTreeListSectionProps {
  readonly searchQuery: string;
  readonly debouncedSearchQuery: string;
  readonly filteredNodes: readonly CategoryTreeNodeModel[];
  readonly parents: ReadonlySet<string>;
  readonly ancestors: ReadonlySet<string>;
  readonly collapsed: ReadonlySet<string>;
  readonly foldable: ReadonlySet<string>;
  readonly selectedCategoryId: string;
  readonly canWriteCatalog: boolean;
  readonly onSearchChange: (value: string) => void;
  readonly onToggleAll: (next: ReadonlySet<string>) => void;
  readonly onToggleNode: (id: string) => void;
  readonly onSelectCategory: (categoryId: string) => void;
  readonly onEditCategory: (category: ProductCategory) => void;
}

export function CategoryTreeListSection({
  searchQuery,
  debouncedSearchQuery,
  filteredNodes,
  parents,
  ancestors,
  collapsed,
  foldable,
  selectedCategoryId,
  canWriteCatalog,
  onSearchChange,
  onToggleAll,
  onToggleNode,
  onSelectCategory,
  onEditCategory,
}: CategoryTreeListSectionProps) {
  const hasSearch = debouncedSearchQuery.trim().length > 0;

  return (
    <>
      <div className="border-border border-b px-3.5 py-3">
        <Input
          clearable
          aria-label="Search categories"
          placeholder="Filter by name or code..."
          leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
          value={searchQuery}
          onClear={() => onSearchChange('')}
          onChange={(event) => onSearchChange(event.target.value)}
        />
      </div>
      {parents.size > 0 && (
        <div className="flex justify-end px-3 pt-2">
          <Button
            variant="ghost"
            size="xs"
            disabled={parents.size === ancestors.size}
            onClick={() => onToggleAll(collapsed.size ? new Set() : foldable)}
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
              onClick={() => onSearchChange('')}
            >
              Clear search
            </Button>
          }
        />
      ) : (
        <ul aria-label="Product categories" className="flex flex-col gap-1 p-3">
          {filteredNodes.map((node) => (
            <CategoryTreeNode
              key={node.category.category_id}
              node={node}
              collapsed={collapsed}
              ancestors={ancestors}
              onToggle={onToggleNode}
              selectedCategoryId={selectedCategoryId}
              canWriteCatalog={canWriteCatalog}
              onSelectCategory={onSelectCategory}
              onEditCategory={onEditCategory}
            />
          ))}
        </ul>
      )}
    </>
  );
}

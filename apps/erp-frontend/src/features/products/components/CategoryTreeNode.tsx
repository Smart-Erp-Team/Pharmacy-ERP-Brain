import {
  Folder,
  FolderOpen,
  ChevronDown,
  ChevronRight,
  Pencil,
} from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import type { ProductCategory } from '../../../types/api';
import type { CategoryTreeNode as CategoryTreeNodeModel } from '../schemas/categorySchema';

export interface CategoryTreeNodeProps {
  node: CategoryTreeNodeModel;
  collapsed: ReadonlySet<string>;
  ancestors: ReadonlySet<string>;
  onToggle: (id: string) => void;
  selectedCategoryId: string;
  canWriteCatalog: boolean;
  onSelectCategory: (categoryId: string) => void;
  onEditCategory: (category: ProductCategory) => void;
}

const DEPTH_INDENT_CLASSES = ['pl-0', 'pl-4', 'pl-8', 'pl-12'];

export function CategoryTreeNode(props: CategoryTreeNodeProps) {
  const {
    node,
    collapsed,
    ancestors,
    onToggle,
    selectedCategoryId,
    canWriteCatalog,
    onSelectCategory,
    onEditCategory,
  } = props;
  const { category, children, depth } = node;
  const id = category.category_id;
  const parent = children.length > 0;
  const pinned = ancestors.has(id);
  const closed = collapsed.has(id);
  const Chevron = closed ? ChevronRight : ChevronDown;
  const Icon = parent && !closed ? FolderOpen : Folder;
  const clampedDepth = Math.max(0, Math.min(depth, 3));
  const indentClass = DEPTH_INDENT_CLASSES[clampedDepth] ?? 'pl-12';
  const isSelected = selectedCategoryId === category.category_id;

  return (
    <li>
      <div className={indentClass} data-depth={clampedDepth}>
        <div
          className={`group flex items-center justify-between gap-2 rounded-md border px-2.5 py-2 transition-colors ${
            isSelected
              ? 'border-primary/30 bg-primary-soft'
              : 'hover:bg-background border-transparent'
          }`}
        >
          {parent ? (
            <button
              type="button"
              aria-expanded={!closed}
              disabled={pinned}
              aria-label={(closed ? 'Expand ' : 'Collapse ') + category.name}
              title={pinned ? 'Selected category stays visible' : undefined}
              className="hover:bg-background grid h-6 w-6 shrink-0 cursor-pointer place-items-center rounded-sm disabled:cursor-default"
              onClick={(e) => {
                e.stopPropagation();
                onToggle(id);
              }}
            >
              <Chevron size={15} aria-hidden="true" />
            </button>
          ) : (
            <span className="w-6 shrink-0" />
          )}
          <button
            type="button"
            aria-pressed={isSelected}
            onClick={() => onSelectCategory(category.category_id)}
            className="focus-visible:ring-primary/40 flex min-w-0 flex-1 items-start gap-2 rounded-sm text-left focus-visible:ring-2 focus-visible:outline-none"
          >
            <Icon
              className={`mt-0.5 h-4 w-4 shrink-0 ${
                isSelected ? 'text-primary' : 'text-text-muted'
              }`}
              aria-hidden="true"
            />
            <span className="flex min-w-0 flex-col gap-0.5">
              <span className="flex flex-wrap items-center gap-1.5">
                <span className="text-body text-text font-semibold [overflow-wrap:anywhere]">
                  {category.name}
                </span>
                {parent && (
                  <span
                    aria-hidden="true"
                    className="bg-background text-text-muted rounded-full px-1.5 py-0.5 text-[10px] font-semibold tabular-nums"
                  >
                    {children.length}
                  </span>
                )}
                <span className="bg-background border-border text-text-secondary rounded border px-1.5 py-0.5 font-mono text-[10px] break-all">
                  {category.code}
                </span>
                {!category.is_active ? (
                  <Badge variant="neutral">Inactive</Badge>
                ) : null}
              </span>
              {category.description ? (
                <span
                  className="text-body-sm text-text-muted line-clamp-1"
                  title={category.description}
                >
                  {category.description}
                </span>
              ) : null}
            </span>
          </button>

          {canWriteCatalog ? (
            <Button
              variant="ghost"
              aria-label={`Edit ${category.name}`}
              onClick={() => onEditCategory(category)}
              size="icon"
              title={`Edit ${category.name}`}
              className="text-text-muted hover:border-border hover:bg-surface hover:text-text h-7! w-7! shrink-0 border border-transparent opacity-60 transition-all group-hover:opacity-100 hover:shadow-xs focus-visible:opacity-100"
            >
              <Pencil className="h-3.5 w-3.5" aria-hidden="true" />
            </Button>
          ) : null}
        </div>
      </div>

      {parent && !closed ? (
        <ul
          className={`border-border/80 mt-1 flex flex-col gap-1 border-l ${depth < 3 ? 'ml-3 pl-2' : ''}`}
        >
          {children.map((child) => (
            <CategoryTreeNode
              {...props}
              key={child.category.category_id}
              node={child}
            />
          ))}
        </ul>
      ) : null}
    </li>
  );
}

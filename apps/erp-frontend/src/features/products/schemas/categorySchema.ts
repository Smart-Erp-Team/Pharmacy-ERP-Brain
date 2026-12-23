import { z } from 'zod';
import type {
  CreateProductCategoryRequest,
  ProductCategory,
  UpdateProductCategoryRequest,
} from '../../../types/api';

export interface CategoryTreeNode {
  category: ProductCategory;
  children: CategoryTreeNode[];
  depth: number;
}

export interface BuildCategoryTreeOptions {
  includeInactive?: boolean;
}

function compareCategories(a: ProductCategory, b: ProductCategory): number {
  const nameDiff = a.name.localeCompare(b.name, undefined, {
    sensitivity: 'base',
  });
  if (nameDiff !== 0) {
    return nameDiff;
  }
  const exactNameDiff = a.name.localeCompare(b.name);
  if (exactNameDiff !== 0) {
    return exactNameDiff;
  }
  const codeDiff = a.code.localeCompare(b.code, undefined, {
    sensitivity: 'base',
  });
  if (codeDiff !== 0) {
    return codeDiff;
  }
  return a.category_id.localeCompare(b.category_id);
}

/**
 * Returns all descendant category IDs of `categoryId`, using a visited set to
 * stay cycle-safe on malformed parent references.
 */
export function getDescendantCategoryIds(
  categoryId: string,
  categories: readonly ProductCategory[]
): Set<string> {
  const normalizedRootId = categoryId.trim();
  const descendants = new Set<string>();
  if (!normalizedRootId) {
    return descendants;
  }

  const childrenByParent = new Map<string, string[]>();
  for (const category of categories) {
    const categoryIdNormalized = category.category_id.trim();
    const parentId = category.parent_category_id?.trim() ?? '';
    if (!categoryIdNormalized || !parentId) {
      continue;
    }
    const existing = childrenByParent.get(parentId);
    if (existing) {
      existing.push(categoryIdNormalized);
    } else {
      childrenByParent.set(parentId, [categoryIdNormalized]);
    }
  }

  const visited = new Set<string>([normalizedRootId]);
  const queue: string[] = [normalizedRootId];

  while (queue.length > 0) {
    const currentId = queue.shift();
    if (!currentId) {
      continue;
    }
    const children = childrenByParent.get(currentId);
    if (!children) {
      continue;
    }
    for (const childId of children) {
      if (visited.has(childId)) {
        continue;
      }
      visited.add(childId);
      descendants.add(childId);
      queue.push(childId);
    }
  }

  return descendants;
}

/**
 * Returns active categories eligible to act as parent for `editingCategoryId`
 * (excluding the category itself and all of its descendants). Preserves
 * `currentParentId` when editing a category already linked to an inactive parent.
 */
export function getEligibleParentCategories(
  editingCategoryId: string | null | undefined,
  categories: readonly ProductCategory[],
  currentParentId?: string | null
): ProductCategory[] {
  const normalizedEditingId = editingCategoryId?.trim() ?? '';
  const normalizedCurrentParent = currentParentId?.trim() ?? '';
  if (!normalizedEditingId) {
    return categories
      .filter((category) => category.is_active)
      .sort(compareCategories);
  }

  const excludedIds = getDescendantCategoryIds(normalizedEditingId, categories);
  excludedIds.add(normalizedEditingId);

  return categories
    .filter(
      (category) =>
        !excludedIds.has(category.category_id) &&
        (category.is_active ||
          (normalizedCurrentParent.length > 0 &&
            category.category_id === normalizedCurrentParent))
    )
    .sort(compareCategories);
}

/**
 * Builds a deterministically sorted category tree. Categories whose parent is
 * missing or filtered out (for example, an inactive parent when
 * `includeInactive` is false) are gracefully promoted to root nodes.
 */
export function buildCategoryTree(
  categories: readonly ProductCategory[],
  options: BuildCategoryTreeOptions = {}
): CategoryTreeNode[] {
  const includeInactive = options.includeInactive ?? false;
  const dedupedById = new Map<string, ProductCategory>();
  for (const category of categories) {
    if (!includeInactive && !category.is_active) {
      continue;
    }
    if (!dedupedById.has(category.category_id)) {
      dedupedById.set(category.category_id, category);
    }
  }
  const visible = Array.from(dedupedById.values()).sort(compareCategories);

  const visibleById = new Map<string, ProductCategory>();
  for (const category of visible) {
    visibleById.set(category.category_id, category);
  }

  const childrenByParent = new Map<string, ProductCategory[]>();
  const roots: ProductCategory[] = [];

  for (const category of visible) {
    const parentId = category.parent_category_id;
    const hasVisibleParent =
      typeof parentId === 'string' &&
      parentId.length > 0 &&
      parentId !== category.category_id &&
      visibleById.has(parentId);

    if (!hasVisibleParent || typeof parentId !== 'string') {
      roots.push(category);
      continue;
    }

    const siblings = childrenByParent.get(parentId);
    if (siblings) {
      siblings.push(category);
    } else {
      childrenByParent.set(parentId, [category]);
    }
  }

  const visited = new Set<string>();

  const buildNode = (
    category: ProductCategory,
    depth: number
  ): CategoryTreeNode => {
    visited.add(category.category_id);
    const childCategories = (childrenByParent.get(category.category_id) ?? [])
      .slice()
      .sort(compareCategories);

    const children: CategoryTreeNode[] = [];
    for (const child of childCategories) {
      if (visited.has(child.category_id)) {
        continue;
      }
      children.push(buildNode(child, depth + 1));
    }

    return {
      category,
      children,
      depth,
    };
  };

  const tree: CategoryTreeNode[] = [];
  for (const root of roots) {
    if (visited.has(root.category_id)) {
      continue;
    }
    tree.push(buildNode(root, 0));
  }

  // Promote any remaining nodes belonging to disconnected cycles so nothing is lost.
  for (const category of visible) {
    if (!visited.has(category.category_id)) {
      tree.push(buildNode(category, 0));
    }
  }

  tree.sort((a, b) => compareCategories(a.category, b.category));

  return tree;
}

const baseCategoryFormSchema = z.object({
  code: z
    .string()
    .trim()
    .min(1, 'Category code is required')
    .max(30, 'Category code must be at most 30 characters'),
  name: z
    .string()
    .trim()
    .min(1, 'Category name is required')
    .max(100, 'Category name must be at most 100 characters'),
  description: z
    .string()
    .trim()
    .max(250, 'Description must be at most 250 characters'),
  parent_category_id: z.string().trim(),
  is_active: z.boolean(),
});

export type CategoryFormValues = z.infer<typeof baseCategoryFormSchema>;

export function createCategoryFormSchema(
  editingCategoryId: string | null | undefined = null,
  categories: readonly ProductCategory[] = []
) {
  const normalizedEditingId = editingCategoryId?.trim() ?? '';

  return baseCategoryFormSchema.superRefine((values, ctx) => {
    if (!normalizedEditingId) {
      return;
    }
    const parentId = values.parent_category_id.trim();
    if (!parentId) {
      return;
    }
    if (parentId === normalizedEditingId) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['parent_category_id'],
        message: 'Category cannot be its own parent',
      });
      return;
    }
    const descendants = getDescendantCategoryIds(
      normalizedEditingId,
      categories
    );
    if (descendants.has(parentId)) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['parent_category_id'],
        message:
          'Cannot place a category inside one of its own sub-categories.',
      });
    }
  });
}

export const categoryFormSchema = createCategoryFormSchema(null, []);

export const DEFAULT_CATEGORY_FORM_VALUES: CategoryFormValues = {
  code: '',
  name: '',
  description: '',
  parent_category_id: '',
  is_active: true,
};

export function categoryDtoToFormValues(
  category: ProductCategory
): CategoryFormValues {
  return {
    code: category.code,
    name: category.name,
    description: category.description ?? '',
    parent_category_id: category.parent_category_id ?? '',
    is_active: category.is_active,
  };
}

function normalizeOptionalString(value: string): string | null {
  const trimmed = value.trim();
  return trimmed.length > 0 ? trimmed : null;
}

/**
 * Maps validated `CategoryFormValues` to Stage 1 `CreateProductCategoryRequest`
 * (omits `is_active` per `contracts/schemas/catalog.json`).
 */
export function toCategoryCreatePayload(
  values: CategoryFormValues
): CreateProductCategoryRequest {
  return {
    parent_category_id: normalizeOptionalString(values.parent_category_id),
    code: values.code.trim(),
    name: values.name.trim(),
    description: normalizeOptionalString(values.description),
  };
}

export const toCreateCategoryPayload = toCategoryCreatePayload;

/**
 * Maps validated `CategoryFormValues` to Stage 1 `UpdateProductCategoryRequest`
 * (omits immutable `code` per `contracts/schemas/catalog.json`, and omits
 * `parent_category_id` when unchanged so editing a category with an inactive
 * parent does not trigger a backend 404).
 */
export function toCategoryPatchPayload(
  values: CategoryFormValues,
  existingCategory?: Pick<ProductCategory, 'parent_category_id'>
): UpdateProductCategoryRequest {
  const nextParentId = normalizeOptionalString(values.parent_category_id);
  const previousParentId = existingCategory
    ? (existingCategory.parent_category_id ?? null)
    : undefined;
  const includeParent =
    existingCategory === undefined || nextParentId !== previousParentId;

  return {
    ...(includeParent ? { parent_category_id: nextParentId } : {}),
    name: values.name.trim(),
    description: normalizeOptionalString(values.description),
    is_active: values.is_active,
  };
}

export const toPatchCategoryPayload = toCategoryPatchPayload;

export function categoryParents(
  nodes: readonly CategoryTreeNode[],
  selectedCategoryId: string
) {
  const parents = new Set<string>();
  const ancestors = new Set<string>();
  function visit(node: CategoryTreeNode): boolean {
    const id = node.category.category_id;
    if (node.children.length) parents.add(id);
    let selected = id === selectedCategoryId;
    for (const child of node.children) {
      if (visit(child)) {
        ancestors.add(id);
        selected = true;
      }
    }
    return selected;
  }
  nodes.forEach(visit);
  return { parents, ancestors };
}

export function filterCategoryTree(
  nodes: readonly CategoryTreeNode[],
  rawQuery: string
): {
  filteredNodes: CategoryTreeNode[];
  matchedAncestors: Set<string>;
} {
  const needle = rawQuery.trim().toLowerCase();
  if (!needle) {
    return {
      filteredNodes: [...nodes],
      matchedAncestors: new Set<string>(),
    };
  }

  const matchedAncestors = new Set<string>();

  function visit(node: CategoryTreeNode): CategoryTreeNode | null {
    const matchesSelf =
      node.category.name.toLowerCase().includes(needle) ||
      node.category.code.toLowerCase().includes(needle);
    const filteredChildren = node.children
      .map(visit)
      .filter((child): child is CategoryTreeNode => child !== null);

    if (filteredChildren.length > 0) {
      matchedAncestors.add(node.category.category_id);
      return {
        ...node,
        children: filteredChildren,
      };
    }

    if (matchesSelf) {
      return {
        ...node,
        children: node.children,
      };
    }

    return null;
  }

  return {
    filteredNodes: nodes
      .map(visit)
      .filter((node): node is CategoryTreeNode => node !== null),
    matchedAncestors,
  };
}

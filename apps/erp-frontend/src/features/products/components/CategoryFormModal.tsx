import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Controller } from 'react-hook-form';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import { Modal } from '../../../components/ui/Modal';
import { Select } from '../../../components/ui/Select';
import { Textarea } from '../../../components/ui/Textarea';
import { Toggle } from '../../../components/ui/Toggle';
import type { ProductCategory } from '../../../types/api';
import { useCategoryForm } from '../hooks/useProductsPageState';

export interface CategoryFormModalProps {
  open: boolean;
  category: ProductCategory | null;
  categories: readonly ProductCategory[];
  onClose: () => void;
}

function CategoryFormModalContent({
  category,
  categories,
  onClose,
}: Omit<CategoryFormModalProps, 'open'>) {
  const form = useCategoryForm({ category, categories, onClose });
  const { isEdit, formId, isPending, errors } = form;

  return (
    <Modal
      open
      closeDisabled={isPending}
      onClose={form.handleClose}
      eyebrow={isEdit ? 'Product categories' : 'New category'}
      title={category ? `Edit ${category.name}` : 'Add category'}
      footer={
        <>
          <Button
            variant="secondary"
            onClick={form.handleClose}
            disabled={isPending}
          >
            Cancel
          </Button>
          <Button
            type="submit"
            form={formId}
            disabled={isPending || (isEdit && !form.isDirty)}
            isLoading={isPending}
          >
            {isEdit ? 'Save changes' : 'Create category'}
          </Button>
        </>
      }
    >
      <form
        id={formId}
        onSubmit={form.handleFormSubmit}
        className="flex flex-col gap-4"
        noValidate
      >
        <ErrorAlert title="Could not save category" error={form.submitError} />
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <Input
            label="Category code"
            placeholder="CAT-ANA"
            maxLength={30}
            required={!isEdit}
            data-autofocus={!isEdit || undefined}
            disabled={isPending || isEdit}
            readOnly={isEdit}
            hint={
              isEdit
                ? 'Category code cannot be changed after creation.'
                : undefined
            }
            error={errors.code?.message}
            {...form.register('code')}
          />
          <Input
            label="Category name"
            placeholder="Analgesics"
            maxLength={100}
            required
            data-autofocus={isEdit || undefined}
            disabled={isPending}
            error={errors.name?.message}
            {...form.register('name')}
          />
        </div>
        <Select
          label="Parent category"
          options={form.parentOptions}
          disabled={isPending}
          error={errors.parent_category_id?.message}
          {...form.register('parent_category_id')}
        />
        <Textarea
          label="Description (optional)"
          placeholder="Brief category notes"
          maxLength={250}
          disabled={isPending}
          error={errors.description?.message}
          {...form.register('description')}
        />
        {isEdit ? (
          <div className="border-border bg-background/40 flex flex-col gap-1.5 rounded-md border p-3.5">
            <Controller
              name="is_active"
              control={form.control}
              render={({ field }) => (
                <Toggle
                  label="Active category"
                  description="Inactive categories stay hidden unless inactive items are included."
                  checked={field.value}
                  onChange={field.onChange}
                  disabled={isPending}
                />
              )}
            />
            {errors.is_active?.message ? (
              <p role="alert" className="text-body-sm text-danger font-medium">
                {errors.is_active.message}
              </p>
            ) : null}
          </div>
        ) : null}
      </form>
    </Modal>
  );
}

export function CategoryFormModal({
  open,
  category,
  categories,
  onClose,
}: CategoryFormModalProps) {
  if (!open) return null;
  return (
    <CategoryFormModalContent
      key={category?.category_id ?? 'new'}
      category={category}
      categories={categories}
      onClose={onClose}
    />
  );
}
